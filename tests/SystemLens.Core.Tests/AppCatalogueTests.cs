using SystemLens.Core.Apps;
using SystemLens.Core.Machine;

namespace SystemLens.Core.Tests;

public class AppCatalogueTests
{
    private static readonly AppCatalogue Catalogue = AppCatalogue.Load();

    [Fact]
    public void Every_entry_is_complete_and_leads_to_the_WinGet_catalogue()
    {
        Assert.InRange(Catalogue.Apps.Count, 150, 240);
        Assert.Equal(Catalogue.Apps.Count, Catalogue.Apps.Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(Catalogue.Apps, a =>
        {
            Assert.True(AppListFile.IsPackageId(a.Id) && a.Id.Contains('.'), a.Id); // An app of the Microsoft Store has no dot.
            Assert.Contains(Catalogue.Categories, c => c.Id == a.Category);
            Assert.True(a.What.Length is > 15 and < 115 && a.What.EndsWith('.'), a.Id);
        });
        Assert.All(Catalogue.Categories, c => Assert.InRange(Catalogue.Apps.Count(a => a.Category == c.Id), 8, 40));
        Assert.All(Catalogue.Categories.Select(c => c.Icon).Concat(Catalogue.Sets.Select(s => s.Icon)), i => Assert.InRange(Convert.ToInt32(i, 16), 0xE700, 0xF8FF));
    }

    [Fact]
    public void Every_starter_set_names_apps_of_the_list()
    {
        Assert.Equal(["Gaming", "School and work", "Coding", "Media"], Catalogue.Sets.Select(s => s.Name));
        Assert.All(Catalogue.Sets, s => Assert.All(s.Apps, id => Assert.NotNull(Catalogue.Find(id))));
    }

    [Theory]
    [InlineData("Git", "Git", true)]
    [InlineData("GitHub Desktop", "Git", false)]
    [InlineData("Git Extensions 5.2", "Git", false)]
    [InlineData("7-Zip 24.08 (x64)", "7-Zip", true)]
    [InlineData("Mozilla Firefox (x64 en-GB)", "Mozilla Firefox", true)]
    [InlineData("Mozilla Firefox ESR (x64 en-GB)", "Mozilla Firefox", false)]
    [InlineData("Python 3.14.0 (64-bit)", "Python 3.14", true)]
    [InlineData("Python 3.14.0 Executables (64-bit)", "Python 3.14", false)]
    [InlineData("PowerToys (Preview) x64", "PowerToys", true)]
    [InlineData("Go Programming Language amd64 go1.25.1", "Go Programming Language", true)]
    [InlineData("Files Backup", "Files", false)]
    public void An_installed_app_is_recognised_by_its_name_and_no_other(string installed, string name, bool same) => Assert.Equal(same, AppCatalogue.IsNamed(installed, name));

    [Fact]
    public void Apps_that_are_here_and_words_that_are_typed_are_found()
    {
        static InstalledApp Here(string name, bool system = false) => new(name, name, null, "1", null, null, AppKind.Desktop, null, system);
        Assert.Equal(["7zip.7zip"], Catalogue.On([Here("7-Zip 25.01 (x64)"), Here("Git", system: true), Here("Something else")]).Keys);
        Assert.Equal("Mozilla.Firefox", Catalogue.Filter("firefox")[0].Id);
        Assert.Contains(Catalogue.Filter("password vault"), a => a.Id == "Bitwarden.Bitwarden");
        Assert.Empty(Catalogue.Filter("no such app at all"));
    }

    /// <summary>The apps that WinUtil can remove. Each one is on our list, either as removable or with the reason to keep it.</summary>
    [Theory]
    [InlineData("Clipchamp.Clipchamp MSTeams MicrosoftCorporationII.QuickAssist Microsoft.BingNews Microsoft.BingSearch Microsoft.BingWeather Microsoft.Copilot Microsoft.GamingApp Microsoft.GetHelp Microsoft.MicrosoftOfficeHub Microsoft.MicrosoftSolitaireCollection Microsoft.MicrosoftStickyNotes Microsoft.OutlookForWindows Microsoft.Paint Microsoft.PowerAutomateDesktop Microsoft.ScreenSketch Microsoft.StartExperiencesApp Microsoft.Todos Microsoft.WindowsAlarms Microsoft.WindowsCalculator Microsoft.WindowsCamera MicrosoftWindows.CrossDevice Microsoft.Windows.DevHome Microsoft.WindowsFeedbackHub Microsoft.WindowsNotepad Microsoft.Windows.Photos Microsoft.WindowsSoundRecorder Microsoft.XboxGamingOverlay Microsoft.XboxIdentityProvider Microsoft.XboxSpeechToTextOverlay Microsoft.Xbox.TCUI Microsoft.YourPhone Microsoft.ZuneMusic Microsoft.ZuneVideo")]
    public void Preinstalled_apps_that_others_remove_are_all_known(string names) =>
        Assert.All(names.Split(' '), n => Assert.Contains(PreinstalledCatalog.Load().Apps, a => a.FamilyName.StartsWith(n + "_", StringComparison.OrdinalIgnoreCase)));
}
