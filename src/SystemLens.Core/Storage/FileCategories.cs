using System.Collections.Frozen;

namespace SystemLens.Core.Storage;

public enum FileCategory { Applications, Media, Documents, Archives, Development, GamesAndDiskImages, System, Other }

/// <summary>Groups files by extension. This says what kind of file it is, not whether it is needed.</summary>
public static class FileCategories
{
    private static readonly FrozenDictionary<string, FileCategory>.AlternateLookup<ReadOnlySpan<char>> ByExtension = Build();

    public static FileCategory Of(ReadOnlySpan<char> fileName) =>
        ByExtension.TryGetValue(Path.GetExtension(fileName), out FileCategory category) ? category : FileCategory.Other;

    public static string Label(FileCategory category) => category switch
    {
        FileCategory.Applications => "Apps and libraries",
        FileCategory.Media => "Photos, video and audio",
        FileCategory.Documents => "Documents",
        FileCategory.Archives => "Archives and installers",
        FileCategory.Development => "Code and databases",
        FileCategory.GamesAndDiskImages => "Game data and disk images",
        FileCategory.System => "Windows and caches",
        _ => "Other files",
    };

    public static IReadOnlyDictionary<FileCategory, long> Totals(DirectoryNode root)
    {
        var totals = new long[Enum.GetValues<FileCategory>().Length];
        foreach (DirectoryNode node in root.SelfAndDescendants())
        {
            foreach (FileEntry file in node.Files)
            {
                totals[(int)Of(file.Name)] += file.CountedBytes;
            }
        }

        return totals.Select((bytes, i) => ((FileCategory)i, bytes)).ToDictionary(t => t.Item1, t => t.bytes);
    }

    private static FrozenDictionary<string, FileCategory>.AlternateLookup<ReadOnlySpan<char>> Build()
    {
        var map = new Dictionary<string, FileCategory>(StringComparer.OrdinalIgnoreCase);
        void Add(FileCategory category, string extensions)
        {
            foreach (string extension in extensions.Split(' '))
            {
                map.Add("." + extension, category);
            }
        }

        Add(FileCategory.Applications, "exe dll ocx node pyd so jar appx msix winmd");
        Add(FileCategory.Media, "jpg jpeg png gif bmp tif tiff webp heic avif raw cr2 cr3 nef arw dng psd svg mp4 mkv mov avi wmv webm m4v mpg mpeg ts mp3 flac wav aac m4a ogg opus wma");
        Add(FileCategory.Documents, "pdf doc docx xls xlsx ppt pptx odt ods odp rtf txt md epub csv one eml pst ost");
        Add(FileCategory.Archives, "zip 7z rar tar gz tgz bz2 xz zst cab msi msu msp msixbundle appxbundle whl nupkg deb rpm");
        Add(FileCategory.Development, "cs js mjs cjs tsx jsx py rs go c h cpp hpp java kt swift rb php html css scss json xml yaml yml toml sql db sqlite sqlite3 mdf pdb lib obj o a rlib rmeta class pyc map wasm pack idx safetensors gguf onnx pt pth");
        Add(FileCategory.GamesAndDiskImages, "pak ucas utoc vpk bsa ba2 forge rpf assets bundle iso img vhd vhdx vmdk vdi qcow2 wim esd");
        Add(FileCategory.System, "sys mui cat inf evtx etl dmp log tmp cache dat blf regtrans-ms mum manifest");
        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();
    }
}
