using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using SystemLens.App.Demo;
using SystemLens.App.Services;
using SystemLens.App.Theme;
using SystemLens.App.ViewModels;
using SystemLens.Core.History;

namespace SystemLens.App.Tests;

public class LookTests
{
    private static readonly string[] Backs = ["Window", "Surface", "Raised", "Note", "Hover", "AccentSoft"];

    private static ResourceDictionary Own(string name) => new() { Source = new Uri($"/SystemLens;component/Theme/{name}.xaml", UriKind.Relative) };

    private static Color Of(ResourceDictionary theme, string key) => ((SolidColorBrush)theme[key]).Color;

    private static Color Now(string key) => ((SolidColorBrush)Application.Current.FindResource(key)).Color;

    private static Color C(string code) => CustomLook.Code(code)!.Value;

    /// <summary>Light on dark and dark on light of every hue, and the hardest one in the middle.</summary>
    private static IEnumerable<CustomLook> Many()
    {
        var random = new Random(6);
        Color Any(double from, double to) => Hsv.Color(random.Next(360), random.NextDouble(), from + (random.NextDouble() * (to - from)));
        for (int i = 0; i < 400; i++)
        {
            yield return i % 2 == 0 ? new CustomLook(Any(0, 1), Any(0, 0.4), Any(0.6, 1), 100) : new CustomLook(Any(0, 1), Any(0.6, 1), Any(0, 0.4), 100);
        }
    }

    [Fact]
    public Task Everything_can_be_read_whenever_the_chosen_text_can() => Ui.Run(() =>
    {
        int read = 0;
        foreach (CustomLook look in Many())
        {
            ResourceDictionary theme = Own(look.IsDark ? "Dark" : "Light");
            look.Shown.PutInto(theme);
            void Reaches(string key, string back, double needed) =>
                Assert.True(CustomLook.Contrast(Of(theme, key), Of(theme, back)) >= needed - 0.05, $"{key} on {back} is {CustomLook.Contrast(Of(theme, key), Of(theme, back)):0.00} for {look.Write()}");
            Reaches("OnAccent", "Accent", CustomLook.Readable);
            Reaches("OnAttention", "Attention", CustomLook.Readable);
            Reaches("Ink", "Surface", CustomLook.Lowest);
            if (look.TextContrast >= CustomLook.Readable)
            {
                read++;
                foreach (string back in Backs)
                {
                    Assert.All(new[] { "Ink", "InkMuted", "AccentInk", "Attention", "Opportunity" }, key => Reaches(key, back, CustomLook.Readable));
                    Reaches("InkFaint", back, back is "Hover" or "AccentSoft" ? CustomLook.Visible : CustomLook.Readable);
                }

                Assert.All(new[] { "ControlLine", "Measure" }, key => Reaches(key, "Surface", CustomLook.Visible));
            }
        }

        Assert.InRange(read, 100, 400);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public Task Custom_starts_out_nearly_like_the_look_it_came_from(string name) => Ui.Run(() =>
    {
        ResourceDictionary own = Own(name);
        ResourceDictionary custom = Own(name);
        (name == "Dark" ? CustomLook.Dark : CustomLook.Light).PutInto(custom);
        Assert.All(own.Keys.Cast<string>().Where(k => own[k] is SolidColorBrush && k is not ("AccentInk" or "OnAttention")), key => // Those two are worked out for any colour.
        {
            (Color a, Color b) = (Of(own, key), Of(custom, key));
            Assert.True(Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B))) <= 24, $"{key}: {a} became {b}");
        });
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("#606ACC #0F0F11 #E3E4E6 125", true)]
    [InlineData("#606ACC #0F0F11 #E3E4E6 400", false)]
    [InlineData("#606ACC #0F0F11 #E3E4E6", false)]
    [InlineData("red #0F0F11 #E3E4E6 100", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void What_was_saved_is_read_back_or_left_alone(string? saved, bool isRead) => Assert.Equal(isRead ? saved : null, CustomLook.Read(saved)?.Write());

    [Theory]
    [InlineData("#abc", "#AABBCC")]
    [InlineData(" 606acc ", "#606ACC")]
    [InlineData("#60 6A", null)]
    [InlineData("-06ACC", null)]
    [InlineData("#1234567", null)]
    public void A_colour_code_is_understood_as_people_write_it(string typed, string? code) => Assert.Equal(code, CustomLook.Code(typed) is { } color ? CustomLook.Code(color) : null);

    [Fact]
    public void Sliders_and_colours_agree()
    {
        for (int value = 0; value < 0x1000000; value += 4099)
        {
            Color color = Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
            (double hue, double strength, double brightness) = Hsv.Of(color);
            Assert.Equal(color, Hsv.Color(hue, strength, brightness));
        }
    }

    [Fact]
    public Task A_look_shows_at_once_warns_is_kept_and_goes_back() => Ui.WithDemo(async (shell, services) =>
    {
        var app = (App)Application.Current;
        app.ApplyTheme(ThemeChoice.Dark, null);
        try
        {
            async Task Shown() => await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            SettingsViewModel settings = shell.Settings;
            LookViewModel look = settings.Look;
            settings.Theme = ThemeChoice.Dark;
            settings.Theme = ThemeChoice.Custom;
            Assert.Equal(CustomLook.Dark, look.Current); // It begins with what was on screen.
            Assert.False(look.CanReset);
            Assert.Null(look.Warning);

            look.Part = LookPart.Background;
            look.Choose(look.Swatches.Single(s => s.Name == "Cream"));
            await Shown();
            Assert.Equal(C("#FBF4E4"), Now("Surface"));
            Assert.Contains("cannot be read", look.Warning); // Light text is still there.
            Assert.Equal(Colors.Black, Now("Ink"));

            look.Part = LookPart.Text;
            look.Code = "#8A8A";
            Assert.NotNull(look.CodeProblem);
            look.Code = "#9A9A9A";
            Assert.Null(look.CodeProblem);
            Assert.StartsWith("This text is very hard to read", look.Warning, StringComparison.Ordinal);
            Assert.Equal((0, 60), (look.Strength, look.Brightness));
            look.Brightness = 12;
            Assert.Null(look.Warning);
            Assert.Equal("#1F1F1F", look.Code);

            look.Part = LookPart.Accent;
            look.Choose(new Swatch("Pale", C("#F2E8D0")));
            Assert.Contains("accent is hard to see", look.Warning);
            look.TextSize = look.TextSizes.Single(s => s.Percent == 125);
            await Shown();
            Assert.Equal(1.25, ((ScaleTransform)app.FindResource("TextScale")).ScaleX);

            look.Save();
            Assert.Equal(look.Current, new LookViewModel(services.History, () => { }).Current);

            settings.Theme = ThemeChoice.Light; // The other looks stay as they are.
            Assert.All(new[] { "Surface", "Ink", "Accent", "Hover" }, k => Assert.Equal(Of(Own("Light"), k), Now(k)));
            Assert.Equal(1, ((ScaleTransform)app.FindResource("TextScale")).ScaleX);
            settings.Theme = ThemeChoice.Custom;
            Assert.Equal(C("#FBF4E4"), Now("Surface"));

            Assert.Equal("Reset to the light look", look.ResetLabel);
            look.ResetCommand.Execute(null);
            await Shown();
            Assert.Equal((CustomLook.Light, false), (look.Current, look.CanReset));
            Assert.Equal(Colors.White, Now("Surface"));
        }
        finally
        {
            app.ApplyTheme(ThemeChoice.Light, null);
        }
    });

    /// <summary>The window keeps its size then, and only what is inside becomes narrower.</summary>
    [Fact]
    public Task Another_text_size_moves_the_explanation_as_well() => Ui.WithDemo(async (shell, _) =>
    {
        var app = (App)Application.Current;
        app.ApplyTheme(ThemeChoice.Light, null);
        var window = new MainWindow { DataContext = shell, Left = -4000, Width = 900, Height = 600, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
        window.Root.Width = 1280; // Windows makes no window wider than the screen, and the one of the build server is narrow.
        window.Show();
        try
        {
            async Task<int> Column(int percent)
            {
                app.ApplyTheme(ThemeChoice.Custom, null, CustomLook.Light with { TextSize = percent });
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                return System.Windows.Controls.Grid.GetColumn(window.ExplainHost);
            }

            Assert.Equal((2, 1, 2), (await Column(100), await Column(125), await Column(100)));
        }
        finally
        {
            window.Close();
            app.ApplyTheme(ThemeChoice.Light, null);
        }
    });

    [Fact]
    public Task A_contrast_theme_of_Windows_comes_before_the_custom_colours() => Ui.Run(() =>
    {
        var app = (App)Application.Current;
        app.ApplyTheme(ThemeChoice.Custom, ContrastColors.Known["desert"], new CustomLook(C("#123456"), C("#654321"), C("#ABCDEF"), 150));
        try
        {
            Assert.Equal((ContrastColors.Known["desert"].Window, ContrastColors.Known["desert"].Text, ContrastColors.Known["desert"].Highlight), (Now("Surface"), Now("Ink"), Now("Accent")));
            Assert.Equal(1.5, ((ScaleTransform)app.FindResource("TextScale")).ScaleX);
        }
        finally
        {
            app.ApplyTheme(ThemeChoice.Light, null);
        }

        return Task.CompletedTask;
    });

    [Fact]
    public Task A_change_made_right_before_closing_is_saved() => Ui.Run(async () =>
    {
        AppServices services = DemoMachine.Create(Dispatcher.CurrentDispatcher);
        var shell = new ShellViewModel(services);
        shell.Settings.Look.TextSize = shell.Settings.Look.TextSizes.Single(s => s.Percent == 125);
        string expected = shell.Settings.Look.Current.Write();
        services.Dispose();
        await Task.Delay(900); // Longer than a change waits to be saved. Nothing may write to the closed file then.
        using (var again = new HistoryStore(Path.Combine(services.DataFolder, "history.db")))
        {
            Assert.Equal(expected, again.GetSetting(LookViewModel.Setting));
        }

        Directory.Delete(services.DataFolder, recursive: true);
    });

    [Fact]
    public Task Larger_text_also_grows_in_lists_that_open() => Ui.WithDemo(async (shell, _) =>
    {
        var app = (App)Application.Current;
        app.ApplyTheme(ThemeChoice.Custom, null, CustomLook.Light with { TextSize = 150 });
        var window = new MainWindow { DataContext = shell, Left = -4000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            shell.Settings.Theme = ThemeChoice.Custom;
            app.ApplyTheme(ThemeChoice.Custom, null, CustomLook.Light with { TextSize = 150 });
            shell.SelectedPage = shell.Settings;
            async Task Idle() => await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Idle();
            ComboBox box = SearchTests.Within<ComboBox>(window)!;
            box.IsDropDownOpen = true;
            await Idle();
            var item = (ComboBoxItem)box.ItemContainerGenerator.ContainerFromIndex(0);
            double OnScreen(FrameworkElement element) => (element.PointToScreen(new Point(0, element.ActualHeight)) - element.PointToScreen(default)).Y / element.ActualHeight;
            Assert.Equal(OnScreen(box), OnScreen(item), 0.02);
            box.IsDropDownOpen = false;
        }
        finally
        {
            window.Close();
            app.ApplyTheme(ThemeChoice.Light, null);
        }
    });
}
