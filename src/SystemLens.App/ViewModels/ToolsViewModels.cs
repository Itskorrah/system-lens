using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Connection;
using SystemLens.Core.Features;
using SystemLens.Core.Repair;

namespace SystemLens.App.ViewModels;

/// <param name="MayStart">False while the administrator rights are missing.</param>
public sealed record RepairRow(RepairInfo Info, bool MayStart)
{
    public string Loses => string.Join(" ", Info.Loses);
    public string ReviewName => "Review: " + Info.Name;

    /// <summary>What leads on when the repair did not help, or null.</summary>
    public string? NextLabel => Info.Kind switch
    {
        RepairKind.Network => "Open advanced network settings",
        RepairKind.WindowsUpdate => "Open Windows Update",
        RepairKind.WinGet => "Open App Installer in the Store",
        _ => "Show the steps by hand",
    };
}

/// <summary>Repairs that SystemLens can do. Each one says beforehand what is lost.</summary>
public sealed partial class FixesViewModel(AppServices services, ShellViewModel shell) : ObservableObject
{
    public RightsViewModel Rights => shell.Rights;
    public bool LacksRights => !services.WindowsFeatures.HasAdminRights;
    public IReadOnlyList<RepairRow> Rows { get; } = [.. RepairInfo.All.Select(r => new RepairRow(r, !r.NeedsRights || services.WindowsFeatures.HasAdminRights))];

    [RelayCommand]
    private void Start(RepairRow row) => Review(row.Info.Kind);

    public void Review(RepairKind kind)
    {
        if (!shell.HasLayer)
        {
            shell.Dialog = new PlanDialogViewModel(services, services.Plans.Repair(kind), "Start the repair", _ => shell.Dialog = null);
        }
    }

    [RelayCommand]
    public void Next(RepairRow row)
    {
        switch (row.Info.Kind)
        {
            case RepairKind.WindowsFiles:
                shell.Maintenance.Tab = MaintenanceTab.SystemFiles;
                break;
            case RepairKind.WinGet:
                if (shell.CanLeaveApp() && !WindowsLinks.OpenStore("9NBLGGH4NNS1"))
                {
                    shell.Notice = "Windows could not open the Microsoft Store.";
                }

                break;
            default:
                shell.Navigate(row.Info.Kind == RepairKind.Network ? "ms-settings:network-advancedsettings" : "ms-settings:windowsupdate");
                break;
        }
    }
}

public sealed record FeatureRow(FeatureState State, bool HasRights)
{
    private bool IsOn => State.Status is FeatureStatus.On or FeatureStatus.OnAfterRestart;

    public string Name => State.Feature.Name;
    public string What => State.Feature.What;
    public string Now => State.Text;
    public string Downside => IsOn ? State.Feature.Off : State.Feature.Downside;
    public string DownsideLabel => IsOn ? "If you turn it off" : "Downside";
    public string Restart => State.Feature.Restart ? "Needed after the change." : "Usually not needed. Windows says so if it is.";
    public string? Editions => State.Feature.Editions;
    public string? Reason => State.Reason;
    public bool CanTurnOn => HasRights && Reason is null && !IsOn;
    public bool CanTurnOff => HasRights && Reason is null && State.Status is not (FeatureStatus.Off or FeatureStatus.OffAfterRestart);
    public string OnName => "Turn on " + Name;
    public string OffName => "Turn off " + Name;
}

/// <summary>The optional parts of Windows, with their state and what they are for.</summary>
public sealed partial class FeaturesViewModel(AppServices services, ShellViewModel shell) : ObservableObject
{
    private bool _isReading;

    public RightsViewModel Rights => shell.Rights;
    public bool LacksRights => !services.WindowsFeatures.HasAdminRights;

    [ObservableProperty]
    public partial IReadOnlyList<FeatureRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string? Note { get; private set; }

    public async Task ReadAsync()
    {
        if (_isReading)
        {
            return;
        }

        _isReading = true;
        Note = Rows.Count == 0 ? "Asking Windows" : null;
        try
        {
            IReadOnlyList<FeatureState> states = await Task.Run(() => services.FeatureList.Look(services.WindowsFeatures));
            Rows = [.. states.Select(s => new FeatureRow(s, services.WindowsFeatures.HasAdminRights))];
            Note = states.All(s => s.Status == FeatureStatus.Unknown) ? "Windows did not say which features are on."
                : LacksRights ? "Without administrator rights, SystemLens cannot see a change that waits for a restart." : null;
        }
        finally
        {
            _isReading = false;
        }
    }

    [RelayCommand]
    public Task TurnOnAsync(FeatureRow row) => ReviewAsync(row, true);

    [RelayCommand]
    public Task TurnOffAsync(FeatureRow row) => ReviewAsync(row, false);

    private async Task ReviewAsync(FeatureRow row, bool turnOn)
    {
        if (shell.HasLayer)
        {
            return;
        }

        ProposedPlan plan = await Task.Run(() => services.Plans.SwitchFeature(row.State.Feature, turnOn)); // Windows takes a second or two to answer.
        if (shell.HasLayer)
        {
            return;
        }

        shell.Dialog = new PlanDialogViewModel(services, plan, turnOn ? "Turn on" : "Turn off", run =>
        {
            shell.Dialog = null;
            if (run is not null)
            {
                _ = ReadAsync();
            }
        });
    }

    [RelayCommand]
    public void More(FeatureRow row)
    {
        if (shell.CanLeaveApp())
        {
            WindowsLinks.OpenWeb(row.State.Feature.More);
        }
    }
}

public sealed record AdapterRow(NetworkLink Link, string Now, string? WhyNot)
{
    public string Text => $"{Link.Name}{(Link.IsUp ? "" : ", not connected")}: {Now}";

    public override string ToString() => Text;
}

/// <summary>Which servers answer the name lookups of each network adapter.</summary>
public sealed partial class NameServersViewModel(AppServices services, ShellViewModel shell) : ObservableObject
{
    private ConnectionFacts _facts = new() { Links = null };

    public RightsViewModel Rights => shell.Rights;
    public bool LacksRights => !services.NameServers.HasAdminRights;
    public IReadOnlyList<NameServerChoice> Choices => services.NameServerList.Choices;

    [ObservableProperty]
    public partial IReadOnlyList<AdapterRow> Adapters { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReview), nameof(Problem))]
    [NotifyCanExecuteChangedFor(nameof(ReviewCommand))]
    public partial AdapterRow? Adapter { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    [NotifyCanExecuteChangedFor(nameof(ReviewCommand))]
    public partial NameServerChoice? Choice { get; set; }

    [ObservableProperty]
    public partial string? Warning { get; private set; }

    /// <summary>Why nothing can be changed, or null.</summary>
    public string? Problem => Adapters.Count == 0 ? "Windows shows no network adapter." : Adapter?.WhyNot;

    public bool CanReview => !LacksRights && Adapter is { WhyNot: null } && Choice is not null;

    public async Task ReadAsync()
    {
        string? chosen = Adapter?.Link.Id;
        try
        {
            (_facts, Adapters) = await Task.Run(() =>
            {
                ConnectionFacts facts = services.Connection.Read();
                IEnumerable<NetworkLink> links = (facts.Links ?? []).Where(l => l.Kind is LinkKind.Cable or LinkKind.WiFi or LinkKind.Mobile);
                return (facts, (IReadOnlyList<AdapterRow>)[.. links.OrderByDescending(l => l == facts.Near).ThenByDescending(l => l.IsUp).Select(l =>
                    new AdapterRow(l, services.NameServerList.Describe(services.NameServers.Read(l.Id)), NameServerStepHandler.WhyNot(services.NameServers, l.Id)))]);
            });
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Adapters = [];
        }

        Adapter = Adapters.FirstOrDefault(a => a.Link.Id == chosen) ?? (Adapters.Count > 0 ? Adapters[0] : null);
        Warning = _facts.Up.Any(l => l.Kind == LinkKind.Vpn) ? "A VPN is connected. While it is, it usually answers the lookups itself, and a change here has no effect."
            : services.NameServers.HasRules ? "A VPN or your organisation has a rule on this PC that sends some names to its own servers. It still applies after a change here."
            : null;
        OnPropertyChanged(nameof(Problem));
    }

    /// <summary>The list starts with what is set now.</summary>
    partial void OnAdapterChanged(AdapterRow? value) => Choice = value is null ? null : services.NameServerList.Match(services.NameServers.Read(value.Link.Id));

    [RelayCommand(CanExecute = nameof(CanReview))]
    public void Review()
    {
        if (Adapter is not { } adapter || Choice is not { } choice || shell.HasLayer)
        {
            return;
        }

        ProposedPlan plan = services.Plans.ChooseNameServers(adapter.Link, choice, _facts, services.NameServers.HasRules);
        shell.Dialog = new PlanDialogViewModel(services, plan, "Change DNS servers", run =>
        {
            shell.Dialog = null;
            if (run is not null)
            {
                _ = ReadAsync();
            }
        });
    }

    [RelayCommand]
    public void More()
    {
        if (Choice is { } choice && shell.CanLeaveApp())
        {
            WindowsLinks.OpenWeb(choice.More);
        }
    }

    [RelayCommand]
    public void OpenSettings() => shell.Navigate("ms-settings:network-status");
}
