using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SystemLens.App.Services;
using SystemLens.Core.Apps;
using SystemLens.Core.Machine;

namespace SystemLens.App.ViewModels;

/// <summary>One app of our own list, as a card that can be ticked.</summary>
public sealed partial class AppCard(CatalogueApp app, string icon, Action<AppCard> choiceChanged) : ObservableObject
{
    /// <summary>What a screen reader calls the card.</summary>
    public override string ToString() => $"{Name}{(App.Open ? ", open source" : "")}{(IsHere ? ", installed" : "")}. {What}";

    public CatalogueApp App { get; } = app;
    public string Name => App.Name;
    public string What => App.What;

    /// <summary>The app's own icon, or null if there is no good one.</summary>
    public ImageSource? Picture => AppIcons.Of(App.Id);

    /// <summary>The sign of the category, for an app without a picture.</summary>
    public string Icon { get; } = icon;

    public bool IsOpen => App.Open;
    public bool IsHere => Here is not null;

    /// <summary>The app on this PC, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHere), nameof(Spoken))]
    public partial InstalledApp? Here { get; set; }

    public string Spoken => ToString();

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    partial void OnIsChosenChanged(bool value) => choiceChanged(this);
}

/// <summary>A category or a starter set.</summary>
public sealed partial class BrowsePlace(string name, string icon, string what, AppCategory? category, AppSet? set) : ObservableObject
{
    public override string ToString() => IsSet ? Name + ", starter set" : Name;

    public string Name { get; } = name;
    public string Icon { get; } = SignOf(icon);
    public string What { get; } = what;
    public AppSet? Set { get; } = set;
    public bool IsSet => Set is not null;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public bool Holds(CatalogueApp app) => Set?.Apps.Contains(app.Id) ?? app.Category == category!.Id;

    internal static string SignOf(string number) => ((char)int.Parse(number, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString();
}

/// <param name="Here">The app on this PC, for updating or uninstalling it. Null for one to install.</param>
internal sealed record ChosenApp(FoundApp App, InstalledApp? Here);
