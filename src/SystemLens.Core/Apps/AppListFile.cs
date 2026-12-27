using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SystemLens.Core.Apps;

/// <summary>What a list file asks for. It holds package IDs only, because nothing else in the file is believed.</summary>
/// <param name="FromElsewhere">IDs that belong to another source, such as the Microsoft Store.</param>
/// <param name="Unreadable">Entries without a usable ID. Their text is not passed on, because it could be anything.</param>
public sealed record AppList(IReadOnlyList<string> PackageIds, IReadOnlyList<string> FromElsewhere, int Unreadable)
{
    public int Count => PackageIds.Count + FromElsewhere.Count + Unreadable;
}

/// <summary>
/// Reads and writes the format of "winget export", so lists work with both. A list can come from anyone, so reading
/// takes nothing from it but package IDs. Names, versions, download addresses and installer options are ignored.
/// </summary>
public static class AppListFile
{
    public const int MostBytes = 1024 * 1024;
    public const int MostApps = 1000;
    private const string Schema = "https://aka.ms/winget-packages.schema.2.0.json";
    private const string Catalogue = "Microsoft.Winget.Source_8wekyb3d8bbwe";
    private const string NotAList = "This file is not an app list. Choose one that was saved by SystemLens or by \"winget export\".";

    public static void Save(string path, IEnumerable<string> packageIds, DateTimeOffset at)
    {
        // An older list with this name stays whole until the new one is complete.
        string unfinished = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.WriteAllBytes(unfinished, Write(packageIds, at));
            File.Move(unfinished, path, overwrite: true);
        }
        finally
        {
            File.Delete(unfinished);
        }
    }

    /// <exception cref="InvalidDataException">The file is not a list. The message can be shown as it is.</exception>
    public static AppList Load(string path)
    {
        using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        byte[] content = new byte[MostBytes + 1];
        int length = file.ReadAtLeast(content, content.Length, throwOnEndOfStream: false);
        return Read(content.AsMemory(0, length));
    }

    public static byte[] Write(IEnumerable<string> packageIds, DateTimeOffset at)
    {
        using var content = new MemoryStream();
        using (var json = new Utf8JsonWriter(content, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteString("$schema", Schema);
            json.WriteString("CreationDate", at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fff'-00:00'", CultureInfo.InvariantCulture));
            json.WriteStartArray("Sources");
            json.WriteStartObject();
            json.WriteStartArray("Packages");
            foreach (string id in packageIds.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
            {
                json.WriteStartObject();
                json.WriteString("PackageIdentifier", id);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteStartObject("SourceDetails");
            json.WriteString("Argument", "https://cdn.winget.microsoft.com/cache");
            json.WriteString("Identifier", Catalogue);
            json.WriteString("Name", "winget");
            json.WriteString("Type", "Microsoft.PreIndexed.Package");
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndArray();
            json.WriteEndObject();
        }

        return content.ToArray();
    }

    /// <exception cref="InvalidDataException">The content is not a list. The message can be shown as it is.</exception>
    public static AppList Read(ReadOnlyMemory<byte> content)
    {
        if (content.Length > MostBytes)
        {
            throw new InvalidDataException("This file is too large to be an app list.");
        }

        if (content.Span.StartsWith("\uFEFF"u8))
        {
            content = content[3..]; // Some editors add this mark.
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(content);
            return Read(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // The second one is how text with broken characters is reported.
            throw new InvalidDataException(NotAList, ex);
        }
    }

    private static AppList Read(JsonElement root)
    {
        if (Text(root, "$schema") is not { } schema || !schema.StartsWith("https://aka.ms/winget-packages.schema.", StringComparison.Ordinal))
        {
            throw new InvalidDataException(NotAList);
        }

        if (schema != Schema)
        {
            throw new InvalidDataException("This app list uses a version of the format that SystemLens does not know.");
        }

        var ours = new List<string>();
        var others = new List<string>();
        int unreadable = 0;
        int entries = 0;
        foreach (JsonElement source in Items(root, "Sources"))
        {
            bool isCatalogue = source.ValueKind == JsonValueKind.Object && source.TryGetProperty("SourceDetails", out JsonElement details) && Text(details, "Identifier") == Catalogue;
            foreach (JsonElement package in Items(source, "Packages"))
            {
                if (++entries > MostApps)
                {
                    throw new InvalidDataException($"This list has more than {Formatting.Format.Count(MostApps)} apps, which is more than SystemLens reads.");
                }

                string? id = Text(package, "PackageIdentifier");
                if (isCatalogue && IsPackageId(id))
                {
                    ours.Add(id!);
                }
                else if (!isCatalogue && IsPlain(id))
                {
                    others.Add(id!);
                }
                else
                {
                    unreadable++;
                }
            }
        }

        return entries == 0 ? throw new InvalidDataException("This app list is empty.")
            : entries == unreadable ? throw new InvalidDataException("Nothing in this app list has a valid package name.")
            : new AppList([.. ours.Distinct(StringComparer.OrdinalIgnoreCase)], [.. others.Distinct(StringComparer.OrdinalIgnoreCase)], unreadable);
    }

    /// <summary>The rule from the manifest schema of WinGet, without characters that are invisible or change the direction of text.</summary>
    public static bool IsPackageId(string? id) =>
        id is { Length: > 0 and <= 128 }
        && id.Split('.') is { Length: >= 2 and <= 8 } parts
        && parts.All(p => p.Length is >= 1 and <= 32)
        && id.All(c => !char.IsWhiteSpace(c) && !@"\/:*?""<>|".Contains(c, StringComparison.Ordinal) && char.GetUnicodeCategory(c) is not
            (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned));

    /// <summary>Other sources have their own rules. These IDs are only shown, so letters, digits and a few marks are enough.</summary>
    private static bool IsPlain(string? id) => id is { Length: > 0 and <= 128 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '+');

    private static string? Text(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static JsonElement.ArrayEnumerator Items(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
            : throw new InvalidDataException(NotAList);
}
