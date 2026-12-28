using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.Core.Formatting;
using SystemLens.Core.Repositories;
using SystemLens.Core.Storage;

namespace SystemLens.App.ViewModels;

public sealed record RepositoryRow(RepositoryState State)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Name;

    public string Name { get; } = Path.GetFileName(State.Folder) is { Length: > 0 } name ? name : State.Folder;
    public string FullPath => State.Folder;
    public string Uncommitted { get; } = RepositoryText.Uncommitted(State);
    public string Unpushed { get; } = RepositoryText.Unpushed(State);
    public string Stashes { get; } = RepositoryText.Stashes(State);
    public string Remote { get; } = RepositoryText.Remote(State);
    public string LastContact { get; } = State.LastContact is { } at ? at.LocalDateTime.ToString("d MMM yyyy", CultureInfo.CurrentCulture) : State.HasNoRemote ? "" : "Unknown";

    // Unknown sorts above every number, because it may be anything.
    public int UncommittedOrder { get; } = Order(State.Uncommitted);
    public int UnpushedOrder { get; } = Order(State.Unpushed);
    public int StashOrder { get; } = Order(State.Stashes);
    public long LastContactTicks { get; } = State.LastContact?.UtcTicks ?? 0;

    private static int Order(Tally tally) => tally.IsUnknown ? int.MaxValue : tally.Count ?? 0;
}

/// <summary>Shows which Git repositories of the scan hold work that is only on this PC. It reads them when the view opens, and never before.</summary>
public sealed partial class RepositoriesViewModel(IRepositoryReader reader, Action selected) : ObservableObject
{
    private IReadOnlyList<string> _folders = [];
    private CancellationTokenSource? _work;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCheck))]
    public partial bool IsReading { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<RepositoryRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Details))]
    public partial RepositoryRow? Current { get; set; }

    public bool CanCheck => !IsReading && _folders.Count > 0;

    /// <summary>What would be lost with the selected repository, and what the answer rests on.</summary>
    public string Details => Current is { } row ? string.Join("\n", RepositoryText.Explain(row.State)) : "";

    partial void OnCurrentChanged(RepositoryRow? value) => selected();

    /// <summary>A new scan makes earlier answers void.</summary>
    public void Use(DirectoryNode root)
    {
        _work?.Cancel();
        _work = null;
        IsReading = false;
        Current = null;
        Rows = [];
        _folders = RepositoryFinder.Find(root);
        Status = "";
        OnPropertyChanged(nameof(CanCheck));
    }

    public Task ShowAsync() => Rows.Count > 0 || IsReading ? Task.CompletedTask : CheckAsync();

    [RelayCommand]
    public async Task CheckAsync()
    {
        if (IsReading)
        {
            return;
        }

        if (_folders.Count == 0)
        {
            Status = "No Git repositories were found in this scan. Folders of installed programs and AppData are not searched.";
            return;
        }

        using var work = new CancellationTokenSource();
        _work = work;
        IsReading = true;
        string? kept = Current?.FullPath;
        IReadOnlyList<string> folders = _folders;
        Status = $"Reading {Format.Plural(folders.Count, "repository", "repositories")}";
        var progress = new Progress<int>(done =>
        {
            if (_work == work && IsReading)
            {
                Status = $"Read {Format.Count(done)} of {Format.Plural(folders.Count, "repository", "repositories")}";
            }
        });
        try
        {
            RepositoryState[] states = await Task.Run(() => ReadAll(folders, progress, work.Token));
            if (_work != work)
            {
                return;
            }

            Rows = [.. states.Select(s => new RepositoryRow(s)).OrderBy(r => Rank(r.State)).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)];
            Current = Rows.FirstOrDefault(r => r.FullPath == kept);
            Status = Summary(states);
        }
        catch (OperationCanceledException)
        {
            // A new scan started.
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            if (_work == work)
            {
                Status = "The repositories could not be read. " + ex.Message;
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

    private RepositoryState[] ReadAll(IReadOnlyList<string> folders, IProgress<int> progress, CancellationToken cancellation)
    {
        var states = new RepositoryState[folders.Count];
        for (int i = 0; i < states.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            states[i] = reader.Read(folders[i], cancellation);
            progress.Report(i + 1);
        }

        return states;
    }

    /// <summary>Work without any remote first, then other work that is only here, then what is unknown.</summary>
    private static int Rank(RepositoryState state) => state.HasWorkOnlyHere ? (state.WasNeverPushed ? 0 : 1) : state.HasUnknown ? 2 : 3;

    private static string Summary(RepositoryState[] states)
    {
        int only = states.Count(s => s.HasWorkOnlyHere);
        int unknown = states.Count(s => !s.HasWorkOnlyHere && s.HasUnknown);
        string text = only == 0 ? $"No work that is only on this PC was found in {Format.Plural(states.Length, "repository", "repositories")}."
            : $"{Format.Count(only)} of {Format.Plural(states.Length, "repository", "repositories")} {(only == 1 ? "holds" : "hold")} work that is only on this PC.";
        return text + (unknown == 0 ? "" : $" {Format.Count(unknown)} more could not be read in full.")
            + " Not pushed means compared with the last time Git spoke to the server. SystemLens only reads.";
    }
}
