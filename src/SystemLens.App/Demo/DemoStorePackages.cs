using SystemLens.Core.Apps;

namespace SystemLens.App.Demo;

/// <summary>Uses the real list of known apps, on a PC where a made-up few of them are installed.</summary>
internal sealed class DemoStorePackages : IStorePackages
{
    /// <summary>The one app of which this PC kept no copy, so that the other way back can be seen as well.</summary>
    public const string NotKept = "BytedancePte.Ltd.TikTok_6yccndn6064se";

    private readonly Dictionary<string, StorePackage> _all;
    private readonly HashSet<string> _here;

    public DemoStorePackages()
    {
        PreinstalledCatalog catalog = PreinstalledCatalog.Load();
        StorePackage Known(string family, string version) => catalog.Find(family) is { } app
            ? Package(family, app.Name, app.Maker == "Microsoft" ? "Microsoft Corporation" : app.Maker, version)
            : throw new InvalidOperationException(family);
        _all = new StorePackage[]
        {
            Known("Microsoft.WindowsCalculator_8wekyb3d8bbwe", "11.2508.4.0"),
            Known("Clipchamp.Clipchamp_yxz26nhyzhsrt", "4.4.10420.0"),
            Known("Microsoft.WindowsAlarms_8wekyb3d8bbwe", "11.2509.3.0"),
            Known("Microsoft.WindowsFeedbackHub_8wekyb3d8bbwe", "1.2510.1.0"),
            Known("Microsoft.BingNews_8wekyb3d8bbwe", "4.55.6211.0"),
            Known("Microsoft.MicrosoftSolitaireCollection_8wekyb3d8bbwe", "4.24.9010.0"),
            Known("Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe", "6.1.4.0"),
            Known(NotKept, "1.0.9.0"),
            Known("Microsoft.BingWeather_8wekyb3d8bbwe", "4.54.6310.0"),
            Known("Microsoft.GamingApp_8wekyb3d8bbwe", "2511.1001.6.0"),
            Known("Microsoft.Getstarted_8wekyb3d8bbwe", "10.2312.1.0"),
            Known("Microsoft.WindowsStore_8wekyb3d8bbwe", "22511.1401.5.0"),
            Known("Microsoft.YourPhone_8wekyb3d8bbwe", "1.25102.79.0"),
            Known("Microsoft.Windows.Photos_8wekyb3d8bbwe", "2025.11100.17007.0"),
            Known("Microsoft.ScreenSketch_8wekyb3d8bbwe", "11.2510.31.0"),
            Known("Microsoft.WindowsTerminal_8wekyb3d8bbwe", "1.23.12811.0"),
            Known("MicrosoftWindows.Client.WebExperience_cw5n1h2txyewy", "525.31002.150.0"),
            Known("Microsoft.XboxIdentityProvider_8wekyb3d8bbwe", "12.130.16001.0"),
            Package("Example.Music_example000000", "Music", "Example Audio", "1.2.76"),
        }.ToDictionary(p => p.FamilyName);
        _here = [.. _all.Keys];
    }

    public IEnumerable<StorePackage> Apps() => _all.Values.Where(p => _here.Contains(p.FamilyName));

    public IReadOnlyList<StorePackage> Read() =>
    [
        .. Apps(),
        .. Enumerable.Range(1, 36).Select(i => Package("Example.WindowsPart" + i, "Part", "Microsoft Corporation", "1.0") with { Kind = StorePackageKind.WindowsPart }),
        .. Enumerable.Range(1, 21).Select(i => Package("Example.SharedPart" + i, "Part", "Microsoft Corporation", "1.0") with { Kind = StorePackageKind.SharedPart }),
    ];

    public StorePackage? Find(string familyName) => _here.Contains(familyName) ? _all[familyName] : null;

    public StoreVersion? Installed(string familyName) => Find(familyName) is { } package ? new StoreVersion(package.FullName, package.Version) : null;

    public void Remove(string fullName, IProgress<string> activity)
    {
        activity.Report("Removing");
        Thread.Sleep(250);
        _here.Remove(_all.Values.Single(p => p.FullName == fullName).FamilyName);
    }

    public void PutBack(string familyName, IProgress<string> activity, bool closeFirst = false)
    {
        activity.Report("Setting up");
        Thread.Sleep(250);
        if (familyName == NotKept)
        {
            throw new AppSourceException("Windows kept no copy of this app. " + Core.Actions.RemoveAppStep.StoreHint);
        }

        _here.Add(familyName);
    }

    private static StorePackage Package(string family, string name, string publisher, string version) =>
        new(family, $"{family.Split('_')[0]}_{version}_x64__{family.Split('_')[^1]}", name, publisher, version, StorePackageKind.App);
}
