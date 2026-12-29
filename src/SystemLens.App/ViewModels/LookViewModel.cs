using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Theme;
using SystemLens.Core.History;

namespace SystemLens.App.ViewModels;

public enum LookPart { Accent, Background, Text }

public sealed record Swatch(string Name, Color Color)
{
    public Brush Brush { get; } = Frozen(Color);

    public override string ToString() => Name;

    internal static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

public sealed record TextSizeChoice(int Percent)
{
    public override string ToString() => Percent == 100 ? "100%, as usual" : Percent + "%";
}

/// <summary>Edits the Custom look. Every change shows at once in the whole window and is saved shortly after.</summary>
public sealed partial class LookViewModel : ObservableObject
{
    public const string Setting = "look";
    private static readonly TimeSpan SaveAfter = TimeSpan.FromMilliseconds(600);

    private readonly HistoryStore _history;
    private readonly Action _changed;
    private readonly DispatcherTimer _save;
    private bool _isLoading;

    public LookViewModel(HistoryStore history, Action changed)
    {
        (_history, _changed) = (history, changed);
        CustomLook? saved = CustomLook.Read(history.GetSetting(Setting));
        IsNew = saved is null;
        _save = new DispatcherTimer { Interval = SaveAfter };
        _save.Tick += (_, _) => Save();
        history.Closing += Save;
        Current = saved ?? CustomLook.Dark;
        Load();
    }

    /// <summary>Nobody has chosen a colour yet.</summary>
    public bool IsNew { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Warning), nameof(ResetLabel), nameof(CanReset), nameof(CurrentBrush), nameof(TextSize))]
    [NotifyCanExecuteChangedFor(nameof(ResetCommand))]
    public partial CustomLook Current { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Swatches), nameof(CurrentBrush))]
    public partial LookPart Part { get; set; }

    /// <summary>Around the colour wheel, from 0 to 360.</summary>
    [ObservableProperty]
    public partial double Hue { get; set; }

    /// <summary>From grey, which is 0, to the full colour, which is 100.</summary>
    [ObservableProperty]
    public partial double Strength { get; set; }

    [ObservableProperty]
    public partial double Brightness { get; set; }

    [ObservableProperty]
    public partial string Code { get; set; } = "";

    [ObservableProperty]
    public partial string? CodeProblem { get; private set; }

    public IReadOnlyList<Swatch> Swatches => Offered[Part];

    public Brush CurrentBrush => Swatch.Frozen(Chosen);

    public IReadOnlyList<TextSizeChoice> TextSizes { get; } = [.. CustomLook.TextSizes.Select(s => new TextSizeChoice(s))];

    public TextSizeChoice TextSize
    {
        get => TextSizes.First(s => s.Percent == Current.TextSize);
        set
        {
            if (value is not null)
            {
                Use(Current with { TextSize = value.Percent });
            }
        }
    }

    /// <summary>Null when everything can be read well.</summary>
    public string? Warning
    {
        get
        {
            double text = Current.TextContrast;
            string measured = $"The contrast is {Math.Floor(text * 10) / 10:0.0} to 1, and easy reading takes {CustomLook.Readable:0.0}.";
            return text < CustomLook.Lowest ? $"This text cannot be read on this background. SystemLens shows {(CustomLook.Best(Current.Background) == Colors.White ? "white" : "black")} text instead until you change one of the two."
                : text < CustomLook.Visible ? "This text is very hard to read on this background. " + measured
                : text < CustomLook.Readable ? "This text is hard to read on this background. " + measured
                : Current.AccentContrast < CustomLook.Visible ? "The accent is hard to see on this background. Buttons and ticks may be missed."
                : null;
        }
    }

    public string ResetLabel => Current.IsDark ? "Reset to the dark look" : "Reset to the light look";
    public bool CanReset => Current != Current.Origin;

    private Color Chosen => Part switch
    {
        LookPart.Accent => Current.Accent,
        LookPart.Background => Current.Background,
        _ => Current.Text,
    };

    private static readonly Dictionary<LookPart, IReadOnlyList<Swatch>> Offered = new Dictionary<LookPart, IReadOnlyList<Swatch>>
    {
        [LookPart.Accent] = List(("Indigo", "606ACC"), ("Blue", "2F74D0"), ("Teal", "14858A"), ("Green", "2F8A4C"), ("Amber", "B07515"), ("Orange", "C85A1E"), ("Red", "C8403C"), ("Pink", "BE4482"), ("Purple", "8A55CC"), ("Grey", "73737C")),
        [LookPart.Background] = List(("Black", "000000"), ("Near black", "0F0F11"), ("Dark grey", "26262A"), ("Night blue", "0E1726"), ("Dark green", "0F1D18"), ("Dark brown", "211915"), ("White", "FFFFFF"), ("Light grey", "EFEFF2"), ("Cream", "FBF4E4"), ("Pale blue", "EDF3FA")),
        [LookPart.Text] = List(("White", "FFFFFF"), ("Light grey", "E3E4E6"), ("Cream", "EFE3C8"), ("Pale blue", "CFE0F5"), ("Pale green", "CDE8D3"), ("Black", "000000"), ("Near black", "1A1A1D"), ("Dark brown", "3B2A1E"), ("Dark blue", "14294A"), ("Dark green", "16382A")),
    };

    [RelayCommand]
    public void Choose(Swatch swatch) => Put(swatch.Color, slidersToo: true);

    [RelayCommand(CanExecute = nameof(CanReset))]
    public void Reset()
    {
        Use(Current.Origin);
        Load();
    }

    /// <summary>Begins with the look that is on screen, so that nothing jumps when Custom is chosen for the first time.</summary>
    internal void StartFrom(bool dark)
    {
        if (IsNew)
        {
            Use(dark ? CustomLook.Dark : CustomLook.Light);
            Load();
        }
    }

    internal void Save()
    {
        if (_save.IsEnabled)
        {
            _save.Stop();
            _history.SetSetting(Setting, Current.Write());
        }
    }

    partial void OnPartChanged(LookPart value) => Load();

    partial void OnHueChanged(double value) => Slide();

    partial void OnStrengthChanged(double value) => Slide();

    partial void OnBrightnessChanged(double value) => Slide();

    partial void OnCodeChanged(string value)
    {
        if (_isLoading)
        {
            return;
        }

        Color? color = CustomLook.Code(value);
        CodeProblem = color is null ? "Not a colour code yet. It has six digits or letters from A to F, such as #606ACC." : null;
        if (color is { } known)
        {
            Put(known, slidersToo: true, codeToo: false); // The text stays as it is being typed.
        }
    }

    private void Slide()
    {
        if (!_isLoading)
        {
            Put(Hsv.Color(Hue, Strength / 100, Brightness / 100), slidersToo: false);
        }
    }

    private void Put(Color color, bool slidersToo, bool codeToo = true)
    {
        Use(Part switch
        {
            LookPart.Accent => Current with { Accent = color },
            LookPart.Background => Current with { Background = color },
            _ => Current with { Text = color },
        });
        Load(slidersToo, codeToo);
    }

    private void Use(CustomLook look)
    {
        if (look == Current && !IsNew)
        {
            return;
        }

        IsNew = false;
        Current = look;
        _save.Stop();
        _save.Start();
        _changed();
    }

    /// <summary>Shows the chosen colour in the controls without taking that for a change.</summary>
    private void Load(bool slidersToo = true, bool codeToo = true)
    {
        _isLoading = true;
        if (slidersToo)
        {
            (double hue, double strength, double brightness) = Hsv.Of(Chosen);
            Hue = strength > 0 ? Math.Round(hue) : Hue; // Grey has none, so the slider stays where it is.
            Strength = Math.Round(strength * 100);
            Brightness = Math.Round(brightness * 100);
        }

        if (codeToo)
        {
            Code = CustomLook.Code(Chosen);
            CodeProblem = null;
        }

        _isLoading = false;
    }

    private static IReadOnlyList<Swatch> List(params (string Name, string Code)[] colours) => [.. colours.Select(c => new Swatch(c.Name, CustomLook.Code(c.Code)!.Value))];
}
