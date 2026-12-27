using System.Reflection;
using System.Text.Json;

namespace SystemLens.Core.Apps;

/// <summary>
/// What SystemLens knows about one app that comes with Windows or a new PC. An app is offered for removal only when
/// everything the user has to know is written down here and the Microsoft Store has it.
/// </summary>
public sealed record KnownApp
{
    /// <summary>Name and publisher as Windows identifies them. It stays the same in every version.</summary>
    public required string FamilyName { get; init; }
    public required string Name { get; init; }
    public required string Maker { get; init; }
    public string? What { get; init; }

    /// <summary>What stops working, and what people may wrongly expect to stop.</summary>
    public string? Without { get; init; }

    /// <summary>What a reinstall does not bring back.</summary>
    public string? Data { get; init; }

    /// <summary>The app's page in the Microsoft Store.</summary>
    public string? StoreId { get; init; }

    /// <summary>Why it is not offered, or null.</summary>
    public string? Keep { get; init; }

    /// <summary>The Store no longer has it, so it could not be installed again.</summary>
    public bool Ended { get; init; }

    public string? WhyKept => Keep
        ?? (Ended ? "Microsoft no longer offers it, so you could not get it back." : null)
        ?? (What is null || Without is null || Data is null || !IsStoreId(StoreId) ? "SystemLens does not know enough about it." : null);

    public static bool IsStoreId(string? id) => id is { Length: >= 12 and <= 14 } && id.All(c => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c));
}

public sealed class PreinstalledCatalog
{
    private readonly Dictionary<string, KnownApp> _apps;

    public PreinstalledCatalog(IEnumerable<KnownApp> apps) => _apps = apps.ToDictionary(a => a.FamilyName, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<KnownApp> Apps => _apps.Values;

    public KnownApp? Find(string familyName) => _apps.GetValueOrDefault(familyName);

    public static PreinstalledCatalog Load()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("preinstalled-apps.json")
            ?? throw new InvalidOperationException("The list of preinstalled apps is missing from the build.");
        CatalogFile file = JsonSerializer.Deserialize<CatalogFile>(stream, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The list of preinstalled apps is empty.");
        return new PreinstalledCatalog(file.Apps);
    }

    private sealed record CatalogFile(int Version, IReadOnlyList<KnownApp> Apps);
}
