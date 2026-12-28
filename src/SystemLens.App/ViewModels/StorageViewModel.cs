using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Formatting;
using SystemLens.Core.History;
using SystemLens.Core.Machine;
using SystemLens.Core.Storage;

namespace SystemLens.App.ViewModels;

public enum StorageTab { Map, Largest, Duplicates, Developer, Cleanup }

public enum DeveloperView { Folders, Repositories, Caches }

public enum StoragePhase { Choose, Scanning, Ready }

public sealed record StorageItem(string Name, string FullPath, bool IsFolder, bool CanOpen, string Size, double Share, string Note, string Change, long Bytes)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{Name}, {Size}";

    public string Icon => IsFolder ? "\uE8B7" : "\uE8A5";
}

public sealed record Crumb(string Name, DirectoryNode Node);

public sealed record CategoryShare(string Label, string BrushKey, string Size, double Share);

public sealed record LargeFile(string Name, string Folder, string FullPath, string Kind, string Size, string Changed, long Bytes)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{Name}, {Size}";
}

public sealed record DeveloperRow(DeveloperItem Item)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{What}, {Owner}, {Size}";

    public string Owner { get; } = Path.GetFileName(Item.Owner) is { Length: > 0 } name ? name : Item.Owner;
    public string What { get; } = DeveloperStorage.Label(Item.Kind) + (Item.Kind == DeveloperKind.DotNetOutput ? $" ({Path.GetFileName(Item.FullPath)})" : "");
    public string Changed { get; } = Item.ProjectChangedTicks == 0 ? "" : new DateTimeOffset(Item.ProjectChangedTicks, TimeSpan.Zero).LocalDateTime.ToString("d MMM yyyy");
    public long ChangedTicks => Item.ProjectChangedTicks;
    public string Size { get; } = Format.Bytes(Item.Bytes);
    public long Bytes => Item.Bytes;
    public string FullPath => Item.FullPath;
}

public sealed partial class DuplicateCopy(FoundFile file) : ObservableObject
{
    public FoundFile File { get; } = file;
    public string FullPath { get; } = file.FullPath;
    public string Changed { get; } = "Changed " + file.Entry.LastWrite.LocalDateTime.ToString("d MMM yyyy");

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

public sealed record DuplicateSet(DuplicateGroup Group, IReadOnlyList<DuplicateCopy> Copies)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Title;

    public string Title { get; } = $"{Format.Count(Group.Files.Count)} copies of {Path.GetFileName(Group.Files[0].FullPath)}";
    public string Size { get; } = $"{Format.Bytes(Group.FileBytes)} each, {Format.Bytes(Group.ReclaimableBytes)} in extra copies";
}

public sealed partial class CleanupRow(CleanupOpportunity opportunity, CleanupLocation location) : ObservableObject
{
    public CleanupOpportunity Opportunity { get; } = opportunity;
    public CleanupLocation Location { get; } = location;
    public bool CanRecycle { get; } = location.Disposal == CleanupDisposal.Recycle && opportunity.Items.Count > 0;
    public bool IsGuidance { get; } = location.Disposal == CleanupDisposal.Guidance;
    public string Size { get; } = Format.Bytes(opportunity.Bytes);
    public string HeldBack { get; } = opportunity.HeldBackItems == 0 ? ""
        : $"{Format.Bytes(opportunity.HeldBackBytes)} more was used in the last {location.MinimumAgeDays} days and is left alone.";

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

public sealed partial class StorageViewModel(AppServices services, SystemState state, ShellViewModel shell)
    : PageViewModel("storage", "Storage", "\uEDA2")
{
    private const string Intro = "Scan a drive or folder to see what is using the space. A scan reads names and sizes only. It never opens or changes a file.";
    private CancellationTokenSource? _scanWork;
    private CancellationTokenSource? _duplicateWork;
    private Dictionary<string, long> _previousScan = [];
    private string _lastFolder = "";

    public ShellViewModel Shell { get; } = shell;
    public ObservableCollection<StorageItem> Items { get; } = [];
    public ObservableCollection<Crumb> Crumbs { get; } = [];
    public ObservableCollection<LargeFile> LargestFiles { get; } = [];
    public ObservableCollection<DuplicateSet> Duplicates { get; } = [];
    public ObservableCollection<CleanupRow> CleanupRows { get; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<DeveloperRow> DeveloperRows { get; private set; } = [];

    [ObservableProperty]
    public partial string DeveloperStatus { get; private set; } = "";

    /// <summary>What the selected developer folders are, and what happens without them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRecycleSelection))]
    public partial IReadOnlyList<DeveloperRow> DeveloperSelection { get; set; } = [];

    [ObservableProperty]
    public partial string DeveloperNote { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRecycleSelection))]
    public partial DeveloperView DeveloperView { get; set; }

    public RepositoriesViewModel Repositories => field ??= new(services.Repositories, SelectInDeveloper);

    public PackageCachesViewModel Caches => field ??= new(services, SelectInDeveloper);

    /// <summary>A virtual disk and a repository hold original data, and each tool clears its own cache. The Developer view never offers to move those.</summary>
    public bool CanRecycleSelection => Tab != StorageTab.Developer || (DeveloperView == DeveloperView.Folders && DeveloperSelection.All(r => r.Item.CanBeMadeAgain));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsChooser), nameof(ShowsResults), nameof(Subtitle))]
    public partial StoragePhase Phase { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsChooser), nameof(ShowsResults), nameof(Subtitle), nameof(CanRecycleSelection))]
    public partial StorageTab Tab { get; set; }

    /// <summary>Clean up looks at fixed places, so it is the one view that needs no scan.</summary>
    public bool ShowsChooser => Phase == StoragePhase.Choose && Tab != StorageTab.Cleanup;
    public bool ShowsResults => Phase == StoragePhase.Ready && Tab != StorageTab.Cleanup;
    public string Subtitle => Phase == StoragePhase.Ready ? ScanSummary : Tab == StorageTab.Cleanup ? "What apps left behind on this PC" : Intro;

    [ObservableProperty]
    public partial IReadOnlyList<VolumeInfo> Volumes { get; private set; } = [];

    [ObservableProperty]
    public partial string ScanStatus { get; private set; } = "";

    [ObservableProperty]
    public partial string ScanPath { get; private set; } = "";

    /// <summary>Null when the total is not known in advance, as with a single folder.</summary>
    [ObservableProperty]
    public partial double? ScanShare { get; private set; }

    [ObservableProperty]
    public partial ScanResult? Scan { get; private set; }

    [ObservableProperty]
    public partial DirectoryNode? Current { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle))]
    public partial string ScanSummary { get; private set; } = "";

    [ObservableProperty]
    public partial string ScanNotes { get; private set; } = "";

    [ObservableProperty]
    public partial string ChangeNote { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<CategoryShare> Categories { get; private set; } = [];

    /// <summary>Goes up when the map must be drawn again for the same folder.</summary>
    [ObservableProperty]
    public partial int MapVersion { get; private set; }

    [ObservableProperty]
    public partial bool IsFindingDuplicates { get; private set; }

    [ObservableProperty]
    public partial string DuplicateStatus { get; private set; } = "Looks for files over 1 MB with exactly the same content inside the scanned area. It reads every possible match in full, so it can take a while.";

    [ObservableProperty]
    public partial string DuplicateSelection { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasDuplicateSelection { get; private set; }

    [ObservableProperty]
    public partial bool IsMeasuringCleanup { get; private set; }

    [ObservableProperty]
    public partial string CleanupStatus { get; private set; } = "";

    [ObservableProperty]
    public partial string CleanupSelection { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasCleanupSelection { get; private set; }

    /// <summary>What the list, the map or the largest files table has selected. The bar at the bottom acts on it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectionText), nameof(IsSingleSelection), nameof(CanOpenSelection), nameof(CanMoveSelection), nameof(CanRenameSelection))]
    public partial IReadOnlyList<(string Path, bool IsFolder, long Bytes)> Selection { get; set; } = [];

    /// <summary>Why something that is selected has to stay where it is. Known before anyone chooses a destination.</summary>
    [ObservableProperty]
    public partial string SelectionNote { get; private set; } = "";

    /// <summary>Nothing in the selection can be moved or renamed.</summary>
    [ObservableProperty]
    public partial bool IsSelectionFixed { get; private set; }

    /// <summary>Nothing in the selection can go to the Recycle Bin either.</summary>
    [ObservableProperty]
    public partial bool IsSelectionKept { get; private set; }

    partial void OnSelectionChanged(IReadOnlyList<(string Path, bool IsFolder, long Bytes)> value) => _ = ExplainSelectionAsync(value);

    private async Task ExplainSelectionAsync(IReadOnlyList<(string Path, bool IsFolder, long Bytes)> selection)
    {
        const int most = 25; // Beyond that the review says it, because each item takes a look at the disk.
        (SelectionNote, IsSelectionFixed, IsSelectionKept) = ("", false, false);
        if (!CanMoveSelection || selection.Count > most)
        {
            return;
        }

        (string? Fixed, string? Kept)[] reasons;
        try
        {
            reasons = await Task.Run(() => selection.Select(s => (services.Plans.WhyFixed(s.Path), services.Plans.WhyKept(s.Path))).ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // The review looks again and says what is wrong.
        }

        int fixedItems = reasons.Count(r => r.Fixed is not null);
        if (!ReferenceEquals(selection, Selection) || fixedItems == 0)
        {
            return;
        }

        bool all = fixedItems == reasons.Length;
        bool kept = all && reasons.All(r => r.Kept is not null);
        string what = kept ? "moved, renamed or deleted" : "moved or renamed";
        string why = reasons.Select(r => r.Fixed).OfType<string>().Distinct().ToList() is [var one] ? " " + one : "";
        SelectionNote = reasons.Length == 1 ? $"This cannot be {what}.{why}"
            : all ? $"None of these can be {what}.{why}"
            : $"{Format.Count(fixedItems)} of these cannot be {what} and will be left out.{why}";
        (IsSelectionFixed, IsSelectionKept) = (all, kept);
    }

    public string SelectionText => Selection.Count switch
    {
        0 => "",
        1 => Selection[0].Path + ", " + Format.Bytes(Selection[0].Bytes),
        _ => $"{Format.Count(Selection.Count)} items, {Format.Bytes(Selection.Sum(s => s.Bytes))}",
    };

    public bool IsSingleSelection => Selection.Count == 1;

    /// <summary>The Developer view lists folders that tools find by their place, so it offers neither of these.</summary>
    public bool CanMoveSelection => Tab is StorageTab.Map or StorageTab.Largest && Selection.Count > 0;

    public bool CanRenameSelection => CanMoveSelection && IsSingleSelection;

    public bool CanOpenSelection => Tab == StorageTab.Map && Selection is [{ IsFolder: true }];

    [RelayCommand]
    public void RevealSelection() => ShowInExplorer(Selection.Count == 1 ? Selection[0].Path : null);

    [RelayCommand]
    public void OpenSelection()
    {
        if (CanOpenSelection && Scan?.Root.Find(Selection[0].Path) is { } node)
        {
            Open(node);
        }
    }

    [RelayCommand]
    public Task RecycleSelectionAsync() => Selection.Count == 0 || !CanRecycleSelection || IsSelectionKept ? Task.CompletedTask
        : Tab == StorageTab.Developer ? ReviewDeveloperAsync()
        : ReviewRecycleAsync(Selection);

    [RelayCommand]
    public void RenameSelection()
    {
        if (!CanRenameSelection || IsSelectionFixed || Shell.HasLayer)
        {
            return;
        }

        (string path, bool isFolder, long bytes) = Selection[0];
        string name = Path.GetFileName(path);
        Task<string?> Accept(string text) =>
            (text == name ? "It already has this name." : MoveRules.CheckName(text)) is { } problem
                ? Task.FromResult<string?>(problem)
                : OpenReviewAsync(() => services.Plans.Rename(new MoveRequest(path, isFolder, bytes), text), _ => "Rename");
        Shell.Prompt = new PlacePromptViewModel("Rename " + name, "New name", name, Accept, () => Shell.Prompt = null)
        {
            SelectedLength = isFolder || Path.GetFileNameWithoutExtension(name).Length == 0 ? name.Length : Path.GetFileNameWithoutExtension(name).Length,
        };
    }

    [RelayCommand]
    public async Task MoveSelectionAsync()
    {
        if (!CanMoveSelection || IsSelectionFixed || Shell.HasLayer)
        {
            return;
        }

        MoveRequest[] items = [.. Selection.Select(s => new MoveRequest(s.Path, s.IsFolder, s.Bytes))];
        await LoadVolumesAsync(); // Free space may have changed since the scan.
        if (Shell.HasLayer)
        {
            return;
        }

        string source = Path.GetPathRoot(items[0].Path)!;
        Shell.Prompt = new PlacePromptViewModel(
            items.Length == 1 ? "Move " + Path.GetFileName(items[0].Path) : $"Move {Format.Count(items.Length)} items",
            "Move to this folder",
            _lastFolder,
            async text =>
            {
                string folder = text.Trim().Trim('"');
                string? problem = await OpenReviewAsync(() => services.Plans.Move(folder, items), count => count == 1 ? "Move" : $"Move {Format.Count(count)} items");
                _lastFolder = problem is null ? folder : _lastFolder;
                return problem;
            },
            () => Shell.Prompt = null)
        {
            Hint = @"For example D:\Archive",
            CanBrowse = !services.IsDemo,
            Drives = [.. Volumes.Where(v => !v.Root.Equals(source, StringComparison.OrdinalIgnoreCase)).Select(PlacePromptViewModel.Choice)],
        };
    }

    /// <summary>Replaces the prompt by the review. When nothing can be done, the reason stays with the text that caused it.</summary>
    private async Task<string?> OpenReviewAsync(Func<ProposedPlan> propose, Func<int, string> label)
    {
        PlacePromptViewModel? asked = Shell.Prompt;
        ProposedPlan plan = await Task.Run(propose);
        if (Shell.Prompt != asked)
        {
            return null; // The user cancelled in the meantime.
        }

        if (plan.Plan.Steps.Count == 0 && plan.LeftOut.Select(l => l.Reason).Distinct().ToList() is [var reason])
        {
            return reason;
        }

        Shell.Dialog = new PlanDialogViewModel(services, plan, label(plan.Plan.Steps.Count), OnReviewClosed);
        Shell.Prompt = null;
        return null;
    }

    private Task ReviewDeveloperAsync() => ReviewAsync(
        DeveloperSelection.Count == 1 ? $"Move {Path.GetFileName(DeveloperSelection[0].FullPath)} of {DeveloperSelection[0].Owner} to the Recycle Bin" : $"Move {Format.Count(DeveloperSelection.Count)} developer folders to the Recycle Bin",
        "Development tools made these folders and can make them again. SystemLens recognised each by the project file beside it or by its own settings file.",
        [.. DeveloperSelection.Select(r => r.Item.Kind).Distinct().Select(k => DeveloperStorage.Label(k) + ": " + DeveloperStorage.Explain(k)), "Close editors, terminals and running programs that use these projects first."],
        [.. DeveloperSelection.Select(r => new RecycleRequest(r.FullPath, true, r.Bytes))]);

    partial void OnDeveloperSelectionChanged(IReadOnlyList<DeveloperRow> value)
    {
        Selection = [.. value.Select(r => (r.FullPath, r.Item.CanBeMadeAgain, r.Bytes))];
        DeveloperNote = string.Join("\n", value.Select(r => r.Item.Kind).Distinct().Select(DeveloperStorage.Explain));
    }

    partial void OnDeveloperViewChanged(DeveloperView value)
    {
        DeveloperSelection = [];
        SelectInDeveloper();
        ShowDeveloperView();
    }

    /// <summary>The bar at the bottom acts on what the view in front has selected.</summary>
    private void SelectInDeveloper()
    {
        if (Tab == StorageTab.Developer)
        {
            Selection = DeveloperView switch
            {
                DeveloperView.Repositories when Repositories.Current is { } row => [(row.FullPath, true, Scan?.Root.Find(row.FullPath)?.AllocatedBytes ?? 0)],
                DeveloperView.Caches when Caches.Current is { Cache: { IsFound: true, Folders: [var folder, ..] } cache } => [(folder, true, cache.Bytes ?? 0)],
                _ => [],
            };
        }
    }

    /// <summary>Repositories and caches are read when someone asks for them, because that opens files a scan leaves closed.</summary>
    private void ShowDeveloperView()
    {
        if (Tab == StorageTab.Developer && Phase == StoragePhase.Ready)
        {
            _ = DeveloperView switch
            {
                DeveloperView.Repositories => Repositories.ShowAsync(),
                DeveloperView.Caches => Caches.ShowAsync(),
                _ => Task.CompletedTask,
            };
        }
    }

    protected override void OnShown()
    {
        if (Phase == StoragePhase.Choose)
        {
            _ = LoadVolumesAsync();
        }
    }

    [RelayCommand]
    public async Task StartScanAsync(string root)
    {
        _scanWork?.Cancel();
        _duplicateWork?.Cancel();
        using var work = new CancellationTokenSource();
        _scanWork = work;
        Phase = StoragePhase.Scanning;
        ScanStatus = "Starting";
        ScanPath = root;
        ScanShare = null;
        VolumeInfo? volume = Volumes.FirstOrDefault(v => v.Root.Equals(root, StringComparison.OrdinalIgnoreCase));
        var progress = new Progress<ScanProgress>(p =>
        {
            ScanStatus = $"{Format.Plural(p.Files, "file", "files")} found, {Format.Bytes(p.AllocatedBytes)} so far";
            ScanPath = p.CurrentPath;
            ScanShare = volume is { UsedBytes: > 0 } ? Math.Min(0.99, (double)p.AllocatedBytes / volume.UsedBytes) : null;
        });
        ScanResult result;
        try
        {
            result = await services.CreateScanner().ScanAsync(root, progress, work.Token);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            if (_scanWork == work)
            {
                _scanWork = null;
                Phase = StoragePhase.Choose;
                Shell.Notice = $"{root} could not be scanned. {ex.Message}";
            }

            return;
        }

        if (_scanWork != work)
        {
            return; // A newer scan took over.
        }

        _scanWork = null;
        if (result.WasCancelled)
        {
            Phase = StoragePhase.Choose;
            return;
        }

        if (result.Root.Status != DirectoryStatus.Read)
        {
            Phase = StoragePhase.Choose;
            Shell.Notice = $"{root} could not be read. {result.Root.Error}";
            return;
        }

        await FinishScanAsync(result, volume);
    }

    [RelayCommand]
    public void CancelScan() => _scanWork?.Cancel();

    [RelayCommand]
    public void NewScan()
    {
        _scanWork?.Cancel();
        _duplicateWork?.Cancel();
        Tab = StorageTab.Map;
        Phase = StoragePhase.Choose;
        _ = LoadVolumesAsync();
    }

    /// <summary>Something outside this page put items back, so the scan no longer matches the disk.</summary>
    public void MarkOutdated()
    {
        if (Scan is not null)
        {
            ScanNotes = "Something was put back after this scan. Scan again to see it here.";
        }
    }

    public void Open(DirectoryNode node)
    {
        Current = node;
        Selection = [];
        Crumbs.Clear();
        var path = new Stack<DirectoryNode>();
        for (DirectoryNode? n = node; n is not null; n = n.Parent)
        {
            path.Push(n);
        }

        foreach (DirectoryNode n in path)
        {
            Crumbs.Add(new Crumb(n.Parent is null ? n.Name.TrimEnd('\\') : n.Name, n));
        }

        ShowItems(node);
    }

    [RelayCommand]
    public void OpenCrumb(Crumb crumb) => Open(crumb.Node);

    public void Open(StorageItem item)
    {
        if (item.CanOpen && Scan?.Root.Find(item.FullPath) is { } node)
        {
            Open(node);
        }
    }

    [RelayCommand]
    public void ShowInExplorer(string? path)
    {
        if (path is not null && Shell.CanLeaveApp() && !WindowsLinks.ShowInExplorer(path))
        {
            Shell.Notice = "That item is no longer there. Scan again to update the list.";
        }
    }

    public Task ReviewRecycleAsync(IReadOnlyList<(string Path, bool IsFolder, long Bytes)> items) => ReviewAsync(
        items.Count == 1 ? $"Move {Path.GetFileName(items[0].Path)} to the Recycle Bin" : $"Move {Format.Count(items.Count)} items to the Recycle Bin",
        "You selected these in Storage. SystemLens has not judged whether you need them.",
        ["Apps that use these files will no longer find them.", "Files that sync with OneDrive or a similar service are also removed from your other devices."],
        [.. items.Select(i => new RecycleRequest(i.Path, i.IsFolder, i.Bytes))],
        mayDelete: true);

    /// <summary>A review of its own, for items that Windows has no Recycle Bin for.</summary>
    private async Task ReviewDeletionAsync(IReadOnlyList<RecycleRequest> items)
    {
        ProposedPlan plan = await Task.Run(() => services.Plans.Delete(items));
        if (!Shell.HasLayer)
        {
            Shell.Dialog = new PlanDialogViewModel(services, plan, "Delete permanently", OnReviewClosed);
        }
    }

    [RelayCommand]
    public async Task FindDuplicatesAsync()
    {
        if (Scan is null || IsFindingDuplicates)
        {
            return;
        }

        using var work = new CancellationTokenSource();
        _duplicateWork = work;
        IsFindingDuplicates = true;
        Duplicates.Clear();
        var progress = new Progress<DuplicateProgress>(p =>
        {
            if (IsFindingDuplicates)
            {
                DuplicateStatus = $"Compared {Format.Count(p.FilesChecked)} of {Format.Count(p.FilesToCheck)} possible matches, read {Format.Bytes(p.BytesRead)}";
            }
        });
        DirectoryNode root = Scan.Root;
        DuplicateResult result;
        try
        {
            result = await Task.Run(() => new DuplicateFinder(services.Content).Find(root, 1 << 20, progress, work.Token));
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            DuplicateStatus = "The search stopped early. " + ex.Message;
            return;
        }
        finally
        {
            IsFindingDuplicates = false;
            _duplicateWork = null;
        }

        if (Scan?.Root != root)
        {
            DuplicateStatus = "The search stopped because a new scan started.";
            return;
        }

        foreach (DuplicateGroup group in result.Groups.Take(200))
        {
            var copies = group.Files.Select(f => new DuplicateCopy(f)).ToList();
            copies.ForEach(c => c.PropertyChanged += (_, _) => UpdateDuplicateSelection());
            Duplicates.Add(new DuplicateSet(group, copies));
        }

        string skipped = result.FilesSkipped > 0 ? $" {Format.Plural(result.FilesSkipped, "file", "files")} could not be read." : "";
        DuplicateStatus = result.WasCancelled ? "Stopped early, so this list is incomplete." + skipped
            : result.Groups.Count == 0 ? "No duplicates over 1 MB here." + skipped
            : $"{Format.Bytes(result.Groups.Sum(g => g.ReclaimableBytes))} in extra copies across {Format.Plural(result.Groups.Count, "set", "sets")}"
                + (result.Groups.Count > 200 ? ", largest 200 shown." : ".") + skipped + " Copies inside app folders are often needed, so choose with care.";
        UpdateDuplicateSelection();
    }

    [RelayCommand]
    public void StopDuplicates() => _duplicateWork?.Cancel();

    [RelayCommand]
    public Task ReviewDuplicatesAsync()
    {
        var requests = new List<RecycleRequest>();
        foreach (DuplicateSet set in Duplicates.Where(s => s.Copies.Any(c => c.IsSelected)))
        {
            // UpdateDuplicateSelection already blocks this, but a set must never lose its last copy.
            if (set.Copies.FirstOrDefault(c => !c.IsSelected) is not { } kept)
            {
                return Task.CompletedTask;
            }

            requests.AddRange(set.Copies.Where(c => c.IsSelected).Select(c => new RecycleRequest(c.FullPath, false, c.File.Entry.AllocatedBytes, kept.FullPath, set.Group.Sha256)));
        }

        return ReviewAsync(
            $"Move {Format.Plural(requests.Count, "duplicate", "duplicates")} to the Recycle Bin",
            "Each file has an identical copy that stays where it is. Both are read and compared again just before the move.",
            ["Shortcuts and apps that point to the moved copy will no longer find it."],
            requests);
    }

    [RelayCommand]
    public async Task MeasureCleanupAsync()
    {
        if (IsMeasuringCleanup)
        {
            return;
        }

        IsMeasuringCleanup = true;
        CleanupStatus = "Measuring temporary files and caches";
        IReadOnlyList<CleanupOpportunity> found;
        try
        {
            found = await Task.Run(() =>
                services.Cleanup.Measure(services.CreateScanner(), services.KnownFolders, DateTimeOffset.UtcNow, CancellationToken.None));
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            CleanupStatus = "These places could not be measured. " + ex.Message;
            return;
        }
        finally
        {
            IsMeasuringCleanup = false;
        }

        CleanupRows.Clear();
        foreach (CleanupOpportunity opportunity in found)
        {
            var row = new CleanupRow(opportunity, opportunity.Location);
            row.PropertyChanged += (_, _) => UpdateCleanupSelection();
            CleanupRows.Add(row);
        }

        CleanupStatus = found.Count == 0 ? "None of the places SystemLens knows about use space on this PC." : "";
        UpdateCleanupSelection();
    }

    [RelayCommand]
    public Task ReviewCleanupAsync()
    {
        CleanupRow[] rows = [.. CleanupRows.Where(r => r.IsSelected && r.CanRecycle)];
        return ReviewAsync(
            rows.Length == 1 ? $"Move leftovers to the Recycle Bin: {rows[0].Location.Title}" : "Move leftover files to the Recycle Bin",
            "Apps left these behind and nothing has changed them recently.",
            [.. rows.Select(r => r.Location.Title + ": " + r.Location.Consequence)],
            [.. rows.SelectMany(r => r.Opportunity.Items).Select(i => new RecycleRequest(i.Path, i.IsDirectory, i.Bytes))]);
    }

    partial void OnTabChanged(StorageTab value)
    {
        Selection = [];
        DeveloperSelection = [];
        Repositories.Current = null;
        Caches.Current = null;
        ShowDeveloperView();
        if (value == StorageTab.Cleanup && CleanupRows.Count == 0)
        {
            _ = MeasureCleanupAsync();
        }
    }

    private async Task LoadVolumesAsync()
    {
        try
        {
            Volumes = await Task.Run(services.Machine.ReadVolumes);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Shell.Notice = "The drives could not be read. " + ex.Message;
        }
    }

    /// <param name="mayDelete">Only for what the user picked item by item. Clean-up and duplicates never lead to a deletion for good.</param>
    private async Task ReviewAsync(string title, string why, IReadOnlyList<string> sideEffects, IReadOnlyList<RecycleRequest> requests, bool mayDelete = false)
    {
        ProposedPlan plan = await Task.Run(() => services.Plans.Recycle(title, why, sideEffects, requests, mayDelete));
        if (plan.Plan.Steps.Count == 0 && plan.LeftOut.Count == 0)
        {
            return;
        }

        string label = plan.Plan.Steps.Count == 1 ? "Move to Recycle Bin" : $"Move {Format.Count(plan.Plan.Steps.Count)} items to Recycle Bin";
        Shell.Dialog = new PlanDialogViewModel(services, plan, label, OnReviewClosed, items => _ = ReviewDeletionAsync(items));
    }

    private void OnReviewClosed(ActionRun? run)
    {
        Shell.Dialog = null;
        if (run is null)
        {
            return;
        }

        string[] moved = [.. run.Steps.Where(s => s is { Step: RecycleStep or DeleteStep, Result: { Status: StepStatus.Succeeded } or { After.Token: "missing" } }).Select(s => s.Step.Target)];
        MoveStep[] placed = [.. run.Steps.Where(s => s is { Step: MoveStep, Result.Status: StepStatus.Succeeded }).Select(s => (MoveStep)s.Step)];
        _ = state.RefreshAsync();
        if (Scan is not null && run.Steps.Any(s => s is { Step: MoveStep, Result.Status: StepStatus.Unverified }))
        {
            ScanNotes = "A move did not finish cleanly, so this scan may no longer match. Scan again to be sure.";
        }

        if (Scan is not null && run.Steps.Any(s => s is { Step: DeleteStep, Result.Status: StepStatus.Unverified }))
        {
            ScanNotes = "Something was only partly deleted, so this scan no longer matches. Scan again to see what is left.";
        }

        if (moved.Length + placed.Length == 0)
        {
            return;
        }

        if (Scan is { } scan)
        {
            DirectoryNode current = Current ?? scan.Root;
            foreach (string path in moved)
            {
                ScanEdits.Remove(scan.Root, path);
            }

            foreach (MoveStep step in placed)
            {
                ScanEdits.Move(scan.Root, step.Path, step.Destination);
            }

            // The open folder itself may be what moved.
            Open(scan.Root.Find(current.FullPath) ?? scan.Root);
            ShowTotals(scan);
            ScanSummary = Summarise(scan) + " after your changes";
            MapVersion++;
        }

        string[] gone = [.. moved, .. placed.Select(s => s.Path)];
        foreach (DuplicateSet set in Duplicates.Where(s => s.Copies.Any(c => gone.Any(g => c.FullPath.Equals(g, StringComparison.OrdinalIgnoreCase) || c.FullPath.StartsWith(g + '\\', StringComparison.OrdinalIgnoreCase)))).ToList())
        {
            Duplicates.Remove(set);
        }

        UpdateDuplicateSelection();
        if (CleanupRows.Count > 0)
        {
            _ = MeasureCleanupAsync();
        }
    }

    private async Task FinishScanAsync(ScanResult result, VolumeInfo? volume)
    {
        Scan = result;
        state.SetScan(result);
        Duplicates.Clear();
        UpdateDuplicateSelection();
        string root = result.Root.FullPath;
        IReadOnlyList<FolderRecord> previous = await Task.Run(() =>
        {
            IReadOnlyList<FolderRecord> earlier = services.History.PreviousScan(root, result.StartedAt);
            if (services.Monitor.IsRecording)
            {
                services.History.AddScan(root, result.StartedAt, SignificantFolders(result.Root));
            }

            return earlier;
        });
        _previousScan = previous.ToDictionary(f => f.Path, f => f.Bytes, StringComparer.OrdinalIgnoreCase);
        ChangeNote = previous.Count > 0 ? "Changes are since your scan on " + When.Text(previous[0].ScannedAt) : "";

        ScanSummary = $"{Summarise(result)}, read in {(result.Elapsed.TotalSeconds < 1 ? "under a second" : result.Elapsed.TotalSeconds.ToString("0") + " seconds")}";
        var notes = new List<string>();
        if (volume is not null && volume.UsedBytes - result.Root.AllocatedBytes is > 0 and var unseen)
        {
            notes.Add($"Windows counts {Format.Bytes(unseen)} more as used. That is space for restore points, file system records and folders SystemLens may not read.");
        }

        if (result.Root.UnreadableCount > 0)
        {
            notes.Add($"{Format.Plural(result.Root.UnreadableCount, "folder", "folders")} could not be read.");
        }

        ScanNotes = string.Join(" ", notes);
        ShowTotals(result);
        Open(result.Root);
        Repositories.Use(result.Root);
        Caches.Use(result.Root);
        Phase = StoragePhase.Ready;
        ShowDeveloperView();
    }

    private static string Summarise(ScanResult result) => $"{Format.Bytes(result.Root.AllocatedBytes)} in {Format.Plural(result.Root.FileCount, "file", "files")}";

    private void ShowTotals(ScanResult result)
    {
        LargestFiles.Clear();
        foreach (FoundFile file in StorageQueries.LargestFiles(result.Root, 200))
        {
            LargestFiles.Add(new LargeFile(
                file.Entry.Name,
                file.Directory.FullPath,
                file.FullPath,
                FileCategories.Label(FileCategories.Of(file.Entry.Name)),
                Format.Bytes(file.Entry.CountedBytes),
                file.Entry.LastWrite.LocalDateTime.ToString("d MMM yyyy"),
                file.Entry.CountedBytes));
        }

        DeveloperRows = [.. DeveloperStorage.Find(result.Root).Select(i => new DeveloperRow(i))];
        long again = DeveloperRows.Where(r => r.Item.CanBeMadeAgain).Sum(r => r.Bytes);
        DeveloperStatus = DeveloperRows.Count == 0
            ? "No development projects or virtual disks were found in this scan."
            : again == 0 ? "Only virtual disks were found. They hold original data."
            : $"{Format.Bytes(again)} can be made again by development tools. A project that has not changed for a long time is usually the best place to start.";

        long total = Math.Max(1, result.Root.AllocatedBytes);
        Categories = [.. FileCategories.Totals(result.Root).Where(c => c.Value > 0)
            .Select(c => new CategoryShare(FileCategories.Label(c.Key), "Kind." + c.Key, Format.Bytes(c.Value), (double)c.Value / total))];
    }

    private void ShowItems(DirectoryNode node)
    {
        Items.Clear();
        long total = Math.Max(1, node.AllocatedBytes);
        IEnumerable<StorageItem> folders = node.Directories.Select(d => new StorageItem(
            d.Name, d.FullPath, true, d.Status == DirectoryStatus.Read, Format.Bytes(d.AllocatedBytes), (double)d.AllocatedBytes / total, Note(d), Change(d), d.AllocatedBytes));
        IEnumerable<StorageItem> files = node.Files.Take(500).Select(f => new StorageItem(
            f.Name, Path.Combine(node.FullPath, f.Name), false, false, Format.Bytes(f.CountedBytes), (double)f.CountedBytes / total, Note(f), "", f.CountedBytes));
        foreach (StorageItem item in folders.Concat(files).OrderByDescending(i => i.Bytes))
        {
            Items.Add(item);
        }
    }

    private static string Note(DirectoryNode node) => node.Status switch
    {
        DirectoryStatus.AccessDenied => "Access denied",
        DirectoryStatus.Failed => "Could not be read",
        DirectoryStatus.LinkNotFollowed => "Link to another folder",
        DirectoryStatus.OnlineOnly => "Online only",
        _ => "",
    };

    private static string Note(FileEntry file) =>
        (file.Traits & FileTraits.ExtraHardLink) != 0 ? "Counted elsewhere"
        : (file.Traits & FileTraits.OnlineOnly) != 0 ? "Online only"
        : (file.Traits & FileTraits.Link) != 0 ? "Link"
        : "";

    private string Change(DirectoryNode node)
    {
        const long worthMentioning = 10 << 20;
        return _previousScan.TryGetValue(node.FullPath, out long before) && Math.Abs(node.AllocatedBytes - before) >= worthMentioning
            ? (node.AllocatedBytes > before ? "+" : "") + Format.Bytes(node.AllocatedBytes - before)
            : "";
    }

    /// <summary>Large folders near the top, which is enough to show what grew without storing every folder.</summary>
    internal static IEnumerable<(string Path, long Bytes)> SignificantFolders(DirectoryNode root)
    {
        const long minimum = 50 << 20;
        const int depth = 5;
        var queue = new Queue<(DirectoryNode Node, int Depth)>();
        queue.Enqueue((root, 0));
        for (int stored = 0; stored < 2000 && queue.TryDequeue(out (DirectoryNode Node, int Depth) item); stored++)
        {
            yield return (item.Node.FullPath, item.Node.AllocatedBytes);
            foreach (DirectoryNode child in item.Depth < depth ? item.Node.Directories.Where(d => d.AllocatedBytes >= minimum) : [])
            {
                queue.Enqueue((child, item.Depth + 1));
            }
        }
    }

    private void UpdateDuplicateSelection()
    {
        DuplicateCopy[] selected = [.. Duplicates.SelectMany(s => s.Copies).Where(c => c.IsSelected)];
        bool losesAll = Duplicates.Any(s => s.Copies.All(c => c.IsSelected));
        HasDuplicateSelection = selected.Length > 0 && !losesAll;
        DuplicateSelection = losesAll ? "Leave at least one copy in each set."
            : selected.Length == 0 ? "Tick the copies you do not need."
            : $"{Format.Plural(selected.Length, "copy", "copies")} selected, {Format.Bytes(selected.Sum(c => c.File.Entry.AllocatedBytes))}";
    }

    private void UpdateCleanupSelection()
    {
        CleanupRow[] selected = [.. CleanupRows.Where(r => r.IsSelected && r.CanRecycle)];
        HasCleanupSelection = selected.Length > 0;
        CleanupSelection = selected.Length == 0 ? "Nothing is selected for you."
            : $"{Format.Bytes(selected.Sum(r => r.Opportunity.Bytes))} in {Format.Plural(selected.Sum(r => r.Opportunity.Items.Count), "item", "items")} selected";
    }
}
