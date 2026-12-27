using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Formatting;
using SystemLens.Core.Storage;

namespace SystemLens.App.ViewModels;

public sealed record PackageCacheRow(PackageCache Cache)
{
    private const int MostNames = 12;

    public string Title => Cache.Location.Title;
    public string Size { get; } = !Cache.IsFound ? "Not found" : Cache.Bytes is not { } bytes ? "Unknown" : (Cache.IsPartlyRead ? "Over " : "") + Format.Bytes(bytes);
    public long Bytes => Cache.Bytes ?? (Cache.IsFound ? long.MaxValue : -1);
    public string UsedBy { get; } = Cache.Projects.Count == 0 ? "None in this scan" : string.Join(", ", Cache.Projects.Select(ShortName));
    public int Projects => Cache.Projects.Count;
    public string FullPath { get; } = string.Join(", ", Cache.Folders);

    public string Details { get; } = string.Join("\n",
    [
        Cache.IsFound ? Cache.Location.What : "It was not found in its usual place. It may not exist yet, or the tool's own settings may keep it somewhere else.",
        .. Cache.IsFound ? new[] { "Without it: " + Cache.Location.Consequence, "To clear it: " + Cache.Location.Guidance } : [],
        Cache.Projects.Count == 0 ? "No project in this scan points to it. Projects elsewhere may still use it."
            : $"Used by {Format.Plural(Cache.Projects.Count, "project", "projects")} in this scan: {string.Join(", ", Cache.Projects.Take(MostNames).Select(ShortName))}{(Cache.Projects.Count > MostNames ? " and more" : "")}. Recognised by {Names(Cache.Location.ProjectFiles)}.",
    ]);

    private static string ShortName(string folder) => Path.GetFileName(folder) is { Length: > 0 } name ? name : folder;

    private static string Names(IReadOnlyList<string> files) => files.Count == 1 ? files[0] : string.Join(", ", files.SkipLast(1)) + " or " + files[^1];
}

/// <summary>Package caches beside the projects that use them. It explains and measures, and leaves clearing to each tool.</summary>
public sealed partial class PackageCachesViewModel(AppServices services, Action selected) : ObservableObject
{
    private DirectoryNode? _root;
    private CancellationTokenSource? _work;

    [ObservableProperty]
    public partial bool IsReading { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<PackageCacheRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Details))]
    public partial PackageCacheRow? Current { get; set; }

    public string Details => Current?.Details ?? "";

    partial void OnCurrentChanged(PackageCacheRow? value) => selected();

    public void Use(DirectoryNode root)
    {
        _work?.Cancel();
        _work = null;
        _root = root;
        IsReading = false;
        Current = null;
        Rows = [];
        Status = "";
    }

    public Task ShowAsync() => Rows.Count > 0 || IsReading ? Task.CompletedTask : MeasureAsync();

    [RelayCommand]
    public async Task MeasureAsync()
    {
        if (IsReading || _root is not { } root)
        {
            return;
        }

        using var work = new CancellationTokenSource();
        _work = work;
        IsReading = true;
        Status = "Measuring package caches";
        string? kept = Current?.Cache.Location.Id;
        try
        {
            IReadOnlyList<PackageCache> found = await Task.Run(() => PackageCaches.Find(services.Cleanup, services.CreateScanner(), services.KnownFolders, root, work.Token));
            if (_work != work)
            {
                return;
            }

            Rows = [.. found.Select(c => new PackageCacheRow(c))];
            Current = Rows.FirstOrDefault(r => r.Cache.Location.Id == kept);
            PackageCache[] here = [.. found.Where(c => c.IsFound)];
            Status = here.Length == 0 ? "No package caches were found in their usual places."
                : $"{Format.Bytes(here.Sum(c => c.Bytes ?? 0))} in {Format.Plural(here.Length, "package cache", "package caches")}. All projects of this PC share them, whatever folder you scanned. Each tool has its own way to clear its cache, so SystemLens only shows it.";
        }
        catch (OperationCanceledException)
        {
            // A new scan started.
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            if (_work == work)
            {
                Status = "The package caches could not be measured. " + ex.Message;
            }
        }
        finally
        {
            if (_work == work)
            {
                _work = null;
                IsReading = false;
            }
        }
    }
}
