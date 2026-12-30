using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using SystemLens.Core.Machine;

namespace SystemLens.Core.Apps;

/// <param name="Icon">The number of a sign in the icon font of Windows. An app without an icon of its own shows it as well.</param>
public sealed record AppCategory(string Id, string Name, string Icon);

/// <summary>A few apps that go together, to start from.</summary>
public sealed record AppSet(string Id, string Name, string Icon, string What, IReadOnlyList<string> Apps);

/// <summary>One app that people can choose without searching. Version and publisher come from WinGet when it is installed.</summary>
/// <param name="Id">Its name in the WinGet catalogue.</param>
/// <param name="Open">Its source code is public, under an open-source licence.</param>
public sealed record CatalogueApp(string Id, string Name, string Category, string What, bool Open = false)
{
    /// <summary>How the app calls itself in Windows, if that differs from <see cref="Name"/>.</summary>
    public IReadOnlyList<string>? InstalledAs { get; init; }
}

/// <summary>The apps on the page Get apps. The list comes with SystemLens, so looking through it needs no internet.</summary>
public sealed partial class AppCatalogue
{
    private readonly Dictionary<string, CatalogueApp> _byId;

    private AppCatalogue(CatalogueFile file)
    {
        (Categories, Sets, Apps) = (file.Categories, file.Sets, file.Apps);
        _byId = file.Apps.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<AppCategory> Categories { get; }
    public IReadOnlyList<AppSet> Sets { get; }
    public IReadOnlyList<CatalogueApp> Apps { get; }

    public CatalogueApp? Find(string id) => _byId.GetValueOrDefault(id);

    /// <summary>Apps with every word in their name, purpose or package, those with a match in the name first.</summary>
    public IReadOnlyList<CatalogueApp> Filter(string words)
    {
        string[] parts = words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool In(string text, string part) => text.Contains(part, StringComparison.CurrentCultureIgnoreCase);
        return
        [
            .. Apps.Where(a => parts.All(p => In(a.Name, p) || In(a.What, p) || In(a.Id, p)))
                .OrderBy(a => parts.All(p => In(a.Name, p)) ? 0 : 1),
        ];
    }

    /// <summary>
    /// Which of these apps are here, by the name each one gave itself in Windows. It needs no internet. An app with an unusual
    /// name can be missed, so WinGet is asked again before anything is installed.
    /// </summary>
    public IReadOnlyDictionary<string, InstalledApp> On(IEnumerable<InstalledApp> installed)
    {
        InstalledApp[] here = [.. installed.Where(a => !a.IsSystemComponent)];
        var found = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
        foreach (CatalogueApp app in Apps)
        {
            if (Array.Find(here, h => IsNamed(h.Name, app.Name) || app.InstalledAs?.Any(name => IsNamed(h.Name, name)) == true) is { } match)
            {
                found[app.Id] = match;
            }
        }

        return found;
    }

    /// <summary>The same name, or the name followed by nothing but a version, a language or a kind of processor.</summary>
    internal static bool IsNamed(string installed, string name) =>
        installed.StartsWith(name, StringComparison.OrdinalIgnoreCase) && Rest().IsMatch(installed.AsSpan(name.Length));

    [GeneratedRegex(@"^([\s.,\-]+(\([^)]*\)|[a-z]{0,2}\d[\w.+\-]*|x64|x86|amd64|arm64|version|release|stable|user|64-bit|32-bit)|\.\d[\w.+\-]*)*\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Rest();

    public static AppCatalogue Load()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("app-catalogue.json")
            ?? throw new InvalidOperationException("The list of apps is missing from the build.");
        return new AppCatalogue(JsonSerializer.Deserialize<CatalogueFile>(stream, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The list of apps is empty."));
    }

    private sealed record CatalogueFile(int Version, IReadOnlyList<AppCategory> Categories, IReadOnlyList<AppSet> Sets, IReadOnlyList<CatalogueApp> Apps);
}
