using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Formatting;

namespace SystemLens.App.ViewModels;

public enum PreinstalledList { Offered, LeftOut, Removed }

public sealed partial class PreinstalledRow(PreinstalledApp app, Action choiceChanged) : ObservableObject
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Name;

    public PreinstalledApp App { get; } = app;
    public string FamilyName => App.Package.FamilyName;
    public string Name => App.Name;
    public string Maker => App.Maker;
    public string What => App.Known?.What ?? "";
    public string Without => App.Known?.Without ?? "";
    public string Data => App.Known?.Data ?? "";
    public string Reason => App.Reason ?? "";

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    partial void OnIsChosenChanged(bool value) => choiceChanged();
}

/// <summary>An app that SystemLens removed and that is still gone.</summary>
/// <param name="Run">The run that removed it, cut down to this one step, so it can be undone alone.</param>
public sealed record RemovedRow(ActionRun Run, RemoveAppStep Step, string? StoreId)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Name;

    public string FamilyName => Step.FamilyName;
    public string Name => Step.Name;
    public string Maker => Step.Maker;
    public string RemovedAt => When.Text(Run.StartedAt);
    public DateTimeOffset RemovedOrder => Run.StartedAt;
    public bool CanPutBack => Run.CanRestore;
    public bool HasStorePage => StoreId is not null;

    /// <summary>What an earlier attempt to put it back said.</summary>
    public string Problem => Run.Steps[0].Result.Message is { } message && message.StartsWith(ActionExecutor.UndoFailed, StringComparison.Ordinal) ? "Could not be put back" : "";
}

/// <summary>Apps that came with Windows or the PC: which can be removed, which stay and why, and which were removed. Reads only this PC.</summary>
public sealed partial class PreinstalledViewModel(ShellViewModel shell, AppServices services, Action changed) : ObservableObject
{
    private int _reading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(EmptyText))]
    public partial PreinstalledList List { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OfferedLabel), nameof(LeftOutLabel), nameof(RemovedLabel), nameof(Status), nameof(EmptyText), nameof(CanReview), nameof(ChosenText))]
    public partial PreinstalledCheck? Check { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<PreinstalledRow> Offered { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<PreinstalledRow> LeftOut { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemovedLabel), nameof(EmptyText))]
    public partial IReadOnlyList<RemovedRow> Removed { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent))]
    public partial PreinstalledRow? Current { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPutBack), nameof(CanOpenStore), nameof(RemovedText))]
    public partial RemovedRow? CurrentRemoved { get; set; }

    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    public partial bool IsPreparing { get; private set; }

    public string OfferedLabel => "Can be removed" + Count(Check?.Offered.Count);
    public string LeftOutLabel => "Left out" + Count(Check?.LeftOut.Count);
    public string RemovedLabel => "Removed" + Count(Check is null ? null : Removed.Count);
    public bool HasCurrent => Current is not null;
    public bool CanReview => !IsPreparing && Offered.Any(r => r.IsChosen);
    public bool CanPutBack => CurrentRemoved is { CanPutBack: true };
    public bool CanOpenStore => CurrentRemoved is { HasStorePage: true };

    public string ChosenText => Offered.Count(r => r.IsChosen) is var count and > 0
        ? Format.Plural(count, "app", "apps") + " chosen"
        : "Choose the apps to remove. Nothing changes until you confirm.";

    public string RemovedText => CurrentRemoved is null ? "Choose an app to get it back."
        : CurrentRemoved.CanPutBack ? "Putting it back uses the copy that Windows kept and no internet. The Microsoft Store uses the internet and may ask you to sign in."
        : "There is no record of how to put it back. The Microsoft Store uses the internet and may ask you to sign in.";

    public string Status => Check is null ? (Problem.Length > 0 ? "" : "Reading the apps of your account") : List switch
    {
        PreinstalledList.Offered => "These apps often come with Windows or a new PC. Windows does not say who installed an app, so one you installed yourself looks the same. Removing changes only your account.",
        PreinstalledList.LeftOut => $"SystemLens does not offer these, for the reason beside each one. It also found {Format.Plural(Check.WindowsParts, "part of Windows", "parts of Windows")} and {Format.Plural(Check.SharedParts, "part", "parts")} that apps share. Those are never offered, so they are not listed.",
        _ => "Apps that SystemLens removed and that are not here now. An app that comes back is set up as new, without the settings and data it had.",
    };

    public string EmptyText => Check is null ? "" : List switch
    {
        PreinstalledList.Offered when Offered.Count == 0 => "None of the apps that SystemLens can remove are here.",
        PreinstalledList.LeftOut when LeftOut.Count == 0 => "Nothing was left out.",
        PreinstalledList.Removed when Removed.Count == 0 => "There is nothing to get back.",
        _ => "",
    };

    /// <summary>Reads again each time the list is shown, because apps can also be removed in Windows Settings. Choices stay.</summary>
    [RelayCommand]
    public async Task ReloadAsync()
    {
        int reading = ++_reading;
        try
        {
            (PreinstalledCheck check, RemovedRow[] removed) = await Task.Run(() =>
            {
                PreinstalledCheck found = PreinstalledCheck.Of(services.StorePackages.Read(), services.Preinstalled);
                return (found, FindRemoved(found));
            });
            if (reading == _reading)
            {
                Show(check, removed);
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            if (reading == _reading)
            {
                Problem = "The apps of your account could not be read. " + ex.Message;
                Check = null;
                Offered = LeftOut = [];
                Removed = [];
                OnChoiceChanged();
            }
        }
    }

    [RelayCommand]
    public async Task ReviewAsync()
    {
        if (!CanReview)
        {
            return;
        }

        KnownApp[] chosen = [.. Offered.Where(r => r.IsChosen).Select(r => r.App.Known!)];
        IsPreparing = true;
        Problem = "";
        try
        {
            ProposedPlan plan = await Task.Run(() => services.Plans.RemoveApps(chosen));
            int count = plan.Plan.Steps.Count;
            shell.Dialog = new PlanDialogViewModel(services, plan, count == 1 ? "Remove" : $"Remove {Format.Count(count)} apps", OnReviewClosed);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Problem = "The review could not be prepared. " + ex.Message;
        }
        finally
        {
            IsPreparing = false;
        }
    }

    [RelayCommand]
    public void PutBack()
    {
        if (CurrentRemoved is { CanPutBack: true } removed)
        {
            shell.Dialog = new PlanDialogViewModel(services, removed.Run, OnReviewClosed);
        }
    }

    [RelayCommand]
    public void OpenStore()
    {
        if (CurrentRemoved?.StoreId is { } id && shell.CanLeaveApp())
        {
            shell.Notice = WindowsLinks.OpenStore(id) ? null : "Windows could not open the Microsoft Store.";
        }
    }

    private void OnReviewClosed(ActionRun? run)
    {
        shell.Dialog = null;
        if (run is not null)
        {
            _ = ReloadAsync();
            changed();
        }
    }

    /// <summary>The newest record of each app that is gone now. The record alone does not count, since an app may have come back.</summary>
    private RemovedRow[] FindRemoved(PreinstalledCheck check)
    {
        HashSet<string> here = new(check.Offered.Concat(check.LeftOut).Select(a => a.Package.FamilyName), StringComparer.OrdinalIgnoreCase);
        return
        [
            .. services.History.Recent(500)
                .SelectMany(run => run.Steps, (run, record) => (run, record))
                .Where(r => r.record is { Step: RemoveAppStep, Result.Status: StepStatus.Succeeded or StepStatus.Unverified or StepStatus.Started })
                .Select(r => new RemovedRow(
                    r.run with { Plan = r.run.Plan with { Title = "Remove " + ((RemoveAppStep)r.record.Step).Name, Steps = [r.record.Step] }, Steps = [r.record] },
                    (RemoveAppStep)r.record.Step,
                    services.Preinstalled.Find(((RemoveAppStep)r.record.Step).FamilyName)?.StoreId))
                .Where(r => !here.Contains(r.FamilyName))
                .OrderByDescending(r => r.RemovedOrder)
                .DistinctBy(r => r.FamilyName, StringComparer.OrdinalIgnoreCase),
        ];
    }

    private void Show(PreinstalledCheck check, RemovedRow[] removed)
    {
        HashSet<string> chosen = [.. Offered.Where(r => r.IsChosen).Select(r => r.FamilyName)];
        string? current = Current?.FamilyName;
        string? currentRemoved = CurrentRemoved?.FamilyName;
        Problem = "";
        Offered = [.. check.Offered.Select(a => new PreinstalledRow(a, OnChoiceChanged) { IsChosen = chosen.Contains(a.Package.FamilyName) })];
        LeftOut = [.. check.LeftOut.Select(a => new PreinstalledRow(a, OnChoiceChanged))];
        Removed = removed;
        Check = check;
        Current = Offered.FirstOrDefault(r => r.FamilyName == current);
        CurrentRemoved = Removed.FirstOrDefault(r => r.FamilyName == currentRemoved);
    }

    private void OnChoiceChanged()
    {
        OnPropertyChanged(nameof(CanReview));
        OnPropertyChanged(nameof(ChosenText));
    }

    private static string Count(int? count) => count is { } n ? $" ({Format.Count(n)})" : "";
}
