using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Formatting;
using SystemLens.Core.Machine;

namespace SystemLens.App.ViewModels;

public enum AppsTab { Installed, Preinstalled, Updates, Find, Lists }

public enum UpdatesPhase { Ask, Checking, Ready }

public sealed partial class AppRow(InstalledApp app, bool isChosen, Action<AppRow> choiceChanged) : ObservableObject
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Name;

    public InstalledApp App { get; } = app;

    [ObservableProperty]
    public partial bool IsChosen { get; set; } = isChosen;

    partial void OnIsChosenChanged(bool value) => choiceChanged(this);

    public string Name => App.Name;
    public string Publisher => App.Publisher ?? "";
    public string Version => App.Version ?? "";
    public string Size => App.SizeBytes is { } bytes ? Format.Bytes(bytes) : "";
    public long SizeBytes => App.SizeBytes ?? -1;
    public string Installed => App.InstalledOn?.ToString("d MMM yyyy", CultureInfo.CurrentCulture) ?? "";
    public DateOnly InstalledOn => App.InstalledOn ?? DateOnly.MinValue;
    public string Kind => App.Kind == AppKind.Store ? "Store" : "Desktop";
}

public sealed partial class UpdateRow(AppUpdate update, Action selectionChanged) : ObservableObject
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{Name}, {InstalledVersion} to {NewVersion}";

    public AppUpdate Update { get; } = update;
    public string Name => Update.Name;
    public string Publisher => Update.Publisher;
    public string InstalledVersion => Update.InstalledVersion;
    public string NewVersion => Update.NewVersion;
    public string Approval => Update.NeedsAgreement ? "Needs an agreement" : Update.AsksForAdmin ? "May ask for approval" : "";
    public string Licence => Update.License ?? "not stated";
    public bool HasNotes => Update.ReleaseNotesUrl?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value) => selectionChanged();
}

public sealed partial class AppsViewModel : PageViewModel
{
    private readonly ShellViewModel _shell;
    private readonly AppServices _services;
    private readonly List<InstalledApp> _chosen = [];
    private IReadOnlyList<InstalledApp>? _all;
    private bool _outdated = true;
    private CancellationTokenSource? _check;

    public AppsViewModel(ShellViewModel shell, AppServices services)
        : base("apps", "Apps", "\uE71D")
    {
        _shell = shell;
        _services = services;
        Find = new FindAppsViewModel(shell, services, () => _ = ReloadAsync());
        Lists = new AppListsViewModel(shell, services, () => _ = ReloadAsync());
        Preinstalled = new PreinstalledViewModel(shell, services, () => _ = ReloadAsync());
        shell.State.Changed += (_, _) =>
        {
            _outdated = true;
            OnShownOrChanged();
        };
    }

    public FindAppsViewModel Find { get; }
    public AppListsViewModel Lists { get; }
    public PreinstalledViewModel Preinstalled { get; }

    [ObservableProperty]
    public partial AppsTab Tab { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AppRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent), nameof(CurrentNote), nameof(CanUninstall))]
    public partial AppRow? Current { get; set; }

    public bool HasCurrent => Current is not null;
    public string CurrentNote => Current is null ? "Tick the apps to uninstall, or select one." : "  " + Current.Publisher;
    public bool CanUninstall => !IsPreparing && (Current is not null || HasChosen);

    /// <summary>Ticked apps go before the one that is only selected. They stay ticked while the filter changes.</summary>
    public bool HasChosen => _chosen.Count > 0;
    public string ChosenText => $"{Format.Plural(_chosen.Count, "app", "apps")} chosen: {string.Join(", ", _chosen.Select(a => a.Name))}";
    public string UninstallLabel => _chosen.Count > 1 ? $"Uninstall {Format.Count(_chosen.Count)} apps" : "Uninstall";

    /// <summary>Why the last review could not be made.</summary>
    [ObservableProperty]
    public partial string UninstallProblem { get; private set; } = "";

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    [ObservableProperty]
    public partial bool ShowSystem { get; set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = "Reading installed apps";

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial UpdatesPhase Phase { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<UpdateRow> Updates { get; private set; } = [];

    /// <summary>Why the last check gave nothing. Shown where the check was started.</summary>
    [ObservableProperty]
    public partial string CheckProblem { get; private set; } = "";

    [ObservableProperty]
    public partial string CheckSummary { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrentUpdate))]
    public partial UpdateRow? CurrentUpdate { get; set; }

    [ObservableProperty]
    public partial bool IsPreparing { get; private set; }

    public bool HasCurrentUpdate => CurrentUpdate is not null;
    public bool HasUpdates => Updates.Count > 0;
    public bool HasNoUpdates => Phase == UpdatesPhase.Ready && Updates.Count == 0;
    public bool CanReview => !IsPreparing && Updates.Any(u => u.IsSelected);
    public string SelectionSummary => Updates.Count(u => u.IsSelected) is var count and > 0 ? Format.Plural(count, "app", "apps") + " selected"
        : _services.AppChoices.StartsAtOnce ? "Select the apps to update. They start right after your click." : "Select the apps to update. Nothing changes until you confirm.";
    public string UpdateLabel => _services.AppChoices.StartsAtOnce ? "Update now" : "Review updates";

    public bool? AllSelected
    {
        get => Updates.All(u => u.IsSelected) ? Updates.Count > 0 : Updates.Any(u => u.IsSelected) ? null : false;
        set
        {
            foreach (UpdateRow row in Updates)
            {
                row.IsSelected = value == true;
            }
        }
    }

    [RelayCommand]
    public async Task ReloadAsync()
    {
        _outdated = false;
        try
        {
            _all = await Task.Run(_services.Machine.ReadApps);
            _chosen.RemoveAll(c => _all.All(a => a.Id != c.Id));
            Find.ShowInstalled(_all);
            Load();
            ReportChosen();
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Summary = "Installed apps could not be read. " + ex.Message;
        }
    }

    [RelayCommand]
    public void OpenUninstall() => _shell.Navigate("ms-settings:appsfeatures");

    [RelayCommand]
    public async Task ReviewUninstallAsync()
    {
        if (!CanUninstall)
        {
            return;
        }

        InstalledApp[] apps = HasChosen ? [.. _chosen] : [Current!.App];
        UninstallProblem = "";
        IsPreparing = true;
        try
        {
            ProposedPlan plan = await Task.Run(() => PlanUninstall(_services, apps));
            _shell.Dialog = new PlanDialogViewModel(_services, plan, "Uninstall", OnUninstallClosed);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            UninstallProblem = $"{(apps.Length == 1 ? apps[0].Name : "The apps")} could not be looked at. {ex.Message}";
        }
        finally
        {
            IsPreparing = false;
        }
    }

    /// <summary>For an app that Windows can often bring back, the change with an undo is the better one.</summary>
    internal static ProposedPlan PlanUninstall(AppServices services, IReadOnlyList<InstalledApp> apps) => services.Plans.Uninstall(apps, app =>
        app is { Kind: AppKind.Store, Entry: { } family } && services.Preinstalled.Find(family) is { } known
            && services.StorePackages.Find(family) is { } package && PreinstalledCheck.WhyNot(package, services.Preinstalled) is null
            ? known : null);

    [RelayCommand]
    public void ClearChosen()
    {
        _chosen.Clear();
        foreach (AppRow row in Rows)
        {
            row.IsChosen = false;
        }

        ReportChosen();
    }

    private void OnChoiceChanged(AppRow row)
    {
        _chosen.RemoveAll(a => a.Id == row.App.Id);
        if (row.IsChosen)
        {
            _chosen.Add(row.App);
        }

        ReportChosen();
    }

    private void ReportChosen()
    {
        OnPropertyChanged(nameof(HasChosen));
        OnPropertyChanged(nameof(ChosenText));
        OnPropertyChanged(nameof(CanUninstall));
        OnPropertyChanged(nameof(UninstallLabel));
    }

    private void OnUninstallClosed(ActionRun? run)
    {
        _shell.Dialog = null;
        if (run is not null)
        {
            Current = null;
            _ = ReloadAsync();
        }
    }

    /// <summary>Uses the internet, so it starts only from its button.</summary>
    [RelayCommand]
    public async Task CheckForUpdatesAsync()
    {
        if (Phase == UpdatesPhase.Checking)
        {
            return;
        }

        using var stop = new CancellationTokenSource();
        _check = stop;
        CheckProblem = "";
        CurrentUpdate = null;
        Phase = UpdatesPhase.Checking;
        try
        {
            // WinGet cannot be interrupted in the middle of a request, so stopping leaves it to finish unseen.
            UpdateCheck result = await Task.Run(() => _services.AppSource.Check(stop.Token), stop.Token).WaitAsync(stop.Token);
            CheckSummary = $"WinGet knows {Format.Count(result.Known)} of the {Format.Plural(result.Installed, "app", "apps")} it found here. Others update themselves or through the Microsoft Store.";
            Show(result.Updates);
            Phase = UpdatesPhase.Ready;
        }
        catch (OperationCanceledException)
        {
            Show([]);
            Phase = UpdatesPhase.Ask;
        }
        catch (AppSourceException ex)
        {
            CheckProblem = ex.Message;
            Show([]);
            Phase = UpdatesPhase.Ask;
        }
        finally
        {
            _check = null;
        }
    }

    [RelayCommand]
    public void StopCheck() => _check?.Cancel();

    [RelayCommand]
    public async Task ReviewUpdatesAsync()
    {
        if (!CanReview)
        {
            return;
        }

        AppUpdate[] chosen = [.. Updates.Where(u => u.IsSelected).Select(u => u.Update)];
        IsPreparing = true;
        try
        {
            ProposedPlan plan = await Task.Run(() => _services.Plans.Update(chosen, _services.AppChoices.AcceptsAgreements));
            _shell.ReviewApps(plan, "Update", OnReviewClosed);
        }
        catch (AppSourceException ex)
        {
            CheckProblem = ex.Message;
            Phase = UpdatesPhase.Ask;
        }
        finally
        {
            IsPreparing = false;
        }
    }

    [RelayCommand]
    public void OpenReleaseNotes()
    {
        if (CurrentUpdate is { HasNotes: true, Update.ReleaseNotesUrl: { } url } && _shell.CanLeaveApp())
        {
            WindowsLinks.OpenWeb(url);
        }
    }

    protected override void OnShown()
    {
        OnPropertyChanged(nameof(UpdateLabel)); // The settings may have changed meanwhile.
        OnPropertyChanged(nameof(SelectionSummary));
        Find.ReportChosen();
        Lists.ReportChosen();
        OnShownOrChanged();
        OnTabChanged(Tab);
    }

    partial void OnTabChanged(AppsTab value)
    {
        if (IsShown && value == AppsTab.Preinstalled)
        {
            _ = Preinstalled.ReloadAsync();
        }
    }

    private void OnShownOrChanged()
    {
        if (IsShown && _outdated)
        {
            _ = ReloadAsync();
        }
    }

    partial void OnFilterChanged(string value) => Load();

    partial void OnShowSystemChanged(bool value) => Load();

    partial void OnPhaseChanged(UpdatesPhase value) => OnPropertyChanged(nameof(HasNoUpdates));

    partial void OnIsPreparingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanReview));
        OnPropertyChanged(nameof(CanUninstall));
    }

    partial void OnCurrentChanged(AppRow? value) => UninstallProblem = "";

    private void OnReviewClosed(ActionRun? run)
    {
        _shell.Dialog = null;
        if (run is null)
        {
            return;
        }

        // No second check on its own: that would use the internet without being asked.
        HashSet<string> done = [.. run.Steps.Where(s => s.Result.Status == StepStatus.Succeeded).Select(s => ((UpdateStep)s.Step).PackageId)];
        CurrentUpdate = null;
        Show([.. Updates.Select(u => u.Update).Where(u => !done.Contains(u.PackageId))]);
        _ = ReloadAsync();
    }

    private void Show(IReadOnlyList<AppUpdate> updates)
    {
        Updates = [.. updates.Select(u => new UpdateRow(u, OnSelectionChanged))];
        OnPropertyChanged(nameof(HasUpdates));
        OnPropertyChanged(nameof(HasNoUpdates));
        OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(CanReview));
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(AllSelected));
    }

    private void Load()
    {
        if (_all is null)
        {
            return;
        }

        string[] words = Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        InstalledApp[] visible = [.. _all.Where(a => ShowSystem || !a.IsSystemComponent)];
        Rows = [.. visible.Where(a => words.All(w => a.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) || (a.Publisher?.Contains(w, StringComparison.CurrentCultureIgnoreCase) ?? false))).Select(a => new AppRow(a, _chosen.Any(c => c.Id == a.Id), OnChoiceChanged))];
        int hidden = _all.Count - visible.Length;
        Summary = Filter.Trim().Length > 0
            ? $"{Format.Plural(Rows.Count, "match", "matches")} in {Format.Plural(visible.Length, "app", "apps")}"
            : Format.Plural(visible.Length, "app", "apps") + (hidden > 0 ? $", and {Format.Plural(hidden, "system component", "system components")} hidden" : "");
        IsEmpty = Rows.Count == 0;
    }
}
