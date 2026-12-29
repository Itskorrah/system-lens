using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Services;

namespace SystemLens.App.ViewModels;

public enum ServiceKind { All, Running, Stopped }

/// <summary>One service in the list. The same object stays when its state changes, so the choice stays too.</summary>
public sealed partial class ServiceRow(ServiceEntry entry) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(State), nameof(Starts), nameof(IsRunning))]
    public partial ServiceEntry Entry { get; set; } = entry;

    public string Name => Entry.DisplayName;
    public string ShortName => Entry.Name;
    public bool IsRunning => Entry.State == ServiceState.Running;
    public string State => Entry.State switch
    {
        ServiceState.Running => "Running",
        ServiceState.Stopped => "Stopped",
        ServiceState.Starting => "Starting",
        ServiceState.Stopping => "Stopping",
        ServiceState.Paused => "Paused",
        _ => "Not known",
    };

    public string Starts => Entry.Start switch
    {
        ServiceStart.Automatic => "With Windows",
        ServiceStart.AutomaticLater => "Soon after",
        ServiceStart.WhenNeeded => "When needed",
        ServiceStart.Disabled => "Switched off",
        _ => "Not known",
    };

    public override string ToString() => $"{Name}, {State}";
}

/// <summary>The programs without a window that Windows starts and stops, with what each of them does.</summary>
public sealed partial class ServicesViewModel(AppServices services, ShellViewModel shell, Action<string> findProgram) : ObservableObject
{
    private IReadOnlyList<ServiceEntry> _all = [];
    private bool _isReading;

    public ObservableCollection<ServiceRow> Rows { get; } = [];
    public RightsViewModel Rights => shell.Rights;
    public bool MayChange => services.ServiceControl.MayChange;

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    [ObservableProperty]
    public partial ServiceKind Kind { get; set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = "Asking Windows";

    /// <summary>Windows did not give the list.</summary>
    [ObservableProperty]
    public partial string? Failure { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial ServiceRow? Selected { get; set; }

    public bool HasSelection => Selected is not null;

    /// <summary>In plain words, or in those of its maker.</summary>
    public string What => Selected?.Entry is not { } entry ? "" : services.ServiceList.Find(entry)?.What ?? entry.Description ?? "Its maker does not say what it does.";
    public string? WhoSays => Selected?.Entry is { Description: not null } entry && services.ServiceList.Find(entry) is null ? "In the words of its maker" : null;
    public string? Without => Selected?.Entry is { } entry ? services.ServiceList.Find(entry)?.Without : null;
    public string? NeededBy => Selected?.Entry is { } entry ? Names(ServiceRules.NeededBy(entry, _all)) : null;
    public string? Needs => Selected?.Entry is { } entry ? Names(_all.Where(o => entry.Needs.Contains(o.Name, StringComparer.OrdinalIgnoreCase))) : null;
    public string? Process => Selected?.Entry is { ProcessId: > 0 } entry ? "ID " + entry.ProcessId.ToString(CultureInfo.CurrentCulture) + Shared(entry) : null;
    public string? Account => Selected?.Entry.Account;
    public string? File => Selected?.Entry.Path;

    /// <summary>Why it cannot be stopped or started. Null when it can.</summary>
    public string? WhyNot => Selected?.Entry is not { } entry ? null
        : entry.State == ServiceState.Stopped ? ServiceRules.WhyNotStart(entry) : ServiceRules.WhyNotStop(entry, _all);

    public bool ShowsStart => MayChange && Selected is { IsRunning: false };
    public bool ShowsStop => MayChange && Selected is { IsRunning: true };
    public bool NeedsRights => HasSelection && !MayChange && WhyNot is null;
    public bool ShowsOffer => NeedsRights && Rights.CanGet;

    /// <summary>Set while the list is read, which tests wait for.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    public Task ReadAsync() => _isReading ? Reading : Reading = ReadNowAsync();

    /// <summary>Shows and selects one of them by its name for Windows.</summary>
    public async Task FindAsync(string name)
    {
        (Kind, Filter) = (ServiceKind.All, "");
        await ReadAsync();
        Selected = Rows.FirstOrDefault(r => r.ShortName.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    private bool CanStart() => ShowsStart && WhyNot is null;

    private bool CanStop() => ShowsStop && WhyNot is null;

    [RelayCommand(CanExecute = nameof(CanStart))]
    public void Start() => Review("Start", entry => services.Plans.StartService(entry));

    [RelayCommand(CanExecute = nameof(CanStop))]
    public void Stop() => Review("Stop", entry => services.Plans.StopService(entry, _all, Without));

    [RelayCommand(CanExecute = nameof(CanStop))]
    public void Restart() => Review("Restart", entry => services.Plans.RestartService(entry, _all));

    private bool HasProcess() => Selected?.Entry is { ProcessId: > 0, Path: not null };

    [RelayCommand(CanExecute = nameof(HasProcess))]
    public void ShowProcess()
    {
        if (Selected?.Entry.Path is { } path)
        {
            findProgram(System.IO.Path.GetFileName(path));
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    public void SearchOnline()
    {
        if (Selected?.Entry is { } entry && shell.CanLeaveApp())
        {
            WindowsLinks.OpenWeb("https://duckduckgo.com/?q=" + Uri.EscapeDataString($"Windows service {entry.BaseName} {entry.DisplayName}"));
        }
    }

    /// <summary>The window of Windows where the way a service starts can be changed.</summary>
    [RelayCommand]
    public void OpenWindow()
    {
        if (shell.CanLeaveApp() && !WindowsLinks.OpenServices())
        {
            shell.Notice = "Windows could not open its Services window.";
        }
    }

    partial void OnFilterChanged(string value) => Show();

    partial void OnKindChanged(ServiceKind value) => Show();

    partial void OnSelectedChanged(ServiceRow? value) => Explain();

    private void Review(string label, Func<ServiceEntry, ProposedPlan> plan)
    {
        if (Selected?.Entry is not { } entry || shell.HasLayer)
        {
            return;
        }

        shell.Dialog = new PlanDialogViewModel(services, plan(entry), label, run =>
        {
            shell.Dialog = null;
            if (run is not null)
            {
                _ = ReadAsync();
            }
        });
    }

    private async Task ReadNowAsync()
    {
        _isReading = true;
        try
        {
            IReadOnlyList<ServiceEntry>? all = await Task.Run(services.ServiceControl.Read);
            Failure = all is null ? "Windows did not give the list of its services." : null;
            if (all is not null)
            {
                _all = [.. all.OrderBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];
                Show();
            }
        }
        finally
        {
            _isReading = false;
        }
    }

    /// <summary>Changes the list in place, so that the choice, the focus and the scroll position stay.</summary>
    private void Show()
    {
        string text = Filter.Trim();
        ServiceEntry[] wanted = [.. _all.Where(s => (Kind == ServiceKind.All || (s.State == ServiceState.Stopped) == (Kind == ServiceKind.Stopped))
            && (s.DisplayName.Contains(text, StringComparison.CurrentCultureIgnoreCase) || s.Name.Contains(text, StringComparison.OrdinalIgnoreCase)))];
        var names = wanted.Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = Rows.Count - 1; i >= 0; i--)
        {
            if (!names.Contains(Rows[i].ShortName))
            {
                Rows.RemoveAt(i);
            }
        }

        for (int i = 0; i < wanted.Length; i++)
        {
            if (i < Rows.Count && Rows[i].ShortName.Equals(wanted[i].Name, StringComparison.OrdinalIgnoreCase))
            {
                Rows[i].Entry = wanted[i];
            }
            else
            {
                Rows.Insert(i, new ServiceRow(wanted[i]));
            }
        }

        int running = _all.Count(s => s.State == ServiceState.Running);
        Summary = $"{running} of {_all.Count} services run";
        Explain();
    }

    private void Explain()
    {
        foreach (string name in (string[])[nameof(What), nameof(WhoSays), nameof(Without), nameof(NeededBy), nameof(Needs), nameof(Process), nameof(Account), nameof(File), nameof(WhyNot), nameof(ShowsStart), nameof(ShowsStop), nameof(NeedsRights), nameof(ShowsOffer)])
        {
            OnPropertyChanged(name);
        }

        StartCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
        RestartCommand.NotifyCanExecuteChanged();
        ShowProcessCommand.NotifyCanExecuteChanged();
        SearchOnlineCommand.NotifyCanExecuteChanged();
    }

    private string Shared(ServiceEntry entry) => _all.Count(o => o.ProcessId == entry.ProcessId) - 1 is > 0 and var others ? $", together with {Core.Formatting.Format.Plural(others, "other service", "other services")}" : "";

    private static string? Names(IEnumerable<ServiceEntry> of) => string.Join(", ", of.Select(s => s.DisplayName)) is { Length: > 0 } names ? names : null;
}
