using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Devices;
using SystemLens.Core.Diagnostics;
using SystemLens.Core.Formatting;
using SystemLens.Core.Machine;

namespace SystemLens.App.ViewModels;

public enum MaintenanceTab { Drivers, Fixes, Features, SystemFiles }

public enum DriverList { Makers, All }

public sealed record DriverRow(DeviceRow Row)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Heading;

    public string Name => Row.Count > 1 ? $"{Row.Device.Name} ({Row.Count})" : Row.Device.Name;
    public string Kind => KindOf(Row.Device.Class);
    public string Version => Row.Device.DriverVersion ?? "Not stated";
    public DateOnly? SortedDate => Row.Device.DriverDate;
    public string Date => Row.Device.DriverDate?.ToString("d MMM yyyy", CultureInfo.CurrentCulture) ?? "Not stated";
    public DateTimeOffset? SortedInstalled => Row.Device.InstalledAt;
    public string Installed => Row.Device.InstalledAt?.LocalDateTime.ToString("d MMM yyyy", CultureInfo.CurrentCulture) ?? "Not stated";
    public string From => Row.Device.IsWindowsDriver ? "Comes with Windows" : Row.Device.DriverMaker ?? "Not stated";
    public string State => Row.Problem.Title;
    public string Code => Row.Device.Problem is > 0 ? $"Code {Row.Device.Problem}" : "";
    public string Meaning => Row.Problem.Meaning;
    public string Heading => $"{Name}: {State}";

    private static string KindOf(string? group) => group?.ToUpperInvariant() switch
    {
        null => "Not known",
        "NET" => "Network",
        "DISPLAY" => "Graphics",
        "MONITOR" => "Screen",
        "MEDIA" or "AUDIOENDPOINT" or "AUDIOPROCESSINGOBJECT" => "Sound",
        "BLUETOOTH" => "Bluetooth",
        "HIDCLASS" => "Input",
        "KEYBOARD" => "Keyboard",
        "MOUSE" => "Mouse",
        "CAMERA" or "IMAGE" => "Camera",
        "DISKDRIVE" or "CDROM" => "Drive",
        "HDC" or "SCSIADAPTER" => "Drive controller",
        "VOLUME" or "VOLUMESNAPSHOT" => "Storage",
        "USB" or "USBDEVICE" => "USB",
        "PROCESSOR" => "Processor",
        "BATTERY" => "Battery",
        "FIRMWARE" => "Firmware",
        "PRINTER" or "PRINTQUEUE" => "Printing",
        "SECURITYDEVICES" => "Security",
        "SOFTWARECOMPONENT" or "SOFTWAREDEVICE" or "EXTENSION" => "Software part",
        "SYSTEM" or "COMPUTER" => "System",
        _ => group!,
    };
}

/// <summary>One step of the repair of Windows. The user starts them. Fixes does the third one without a command.</summary>
/// <param name="Command">Exactly what to type, or null.</param>
public sealed record GuideStep(int Number, string Title, string What, string Time, string Changes, string? Command, FindingAction? Action);

/// <summary>Shows the state of the drivers and explains the check of the system files. Repairs and Windows features have parts of their own.</summary>
public sealed partial class MaintenanceViewModel : PageViewModel
{
    private static readonly FindingAction Updates = new("Open Windows Update", "ms-settings:windowsupdate");
    private static readonly FindingAction Recovery = new("Open Recovery", "ms-settings:recovery");
    private readonly SystemState _state;
    private readonly ShellViewModel _shell;
    private DeviceReport? _report;

    public MaintenanceViewModel(AppServices services, SystemState state, ShellViewModel shell)
        : base("maintenance", "Maintenance", "\uE90F")
    {
        _state = state;
        _shell = shell;
        Fixes = new FixesViewModel(services, shell);
        Features = new FeaturesViewModel(services, shell);
        state.Changed += (_, _) => Load();
    }

    public FixesViewModel Fixes { get; }
    public FeaturesViewModel Features { get; }

    [ObservableProperty]
    public partial MaintenanceTab Tab { get; set; }

    partial void OnTabChanged(MaintenanceTab value)
    {
        if (value == MaintenanceTab.Features)
        {
            _ = Features.ReadAsync();
        }
    }

    [ObservableProperty]
    public partial DriverList List { get; set; }

    [ObservableProperty]
    public partial string Headline { get; private set; } = "Reading the devices";

    [ObservableProperty]
    public partial string? Counts { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<DriverRow> Problems { get; private set; } = [];

    /// <summary>Turned off or waiting for a restart. Shown, but no fault.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DriverRow> Quiet { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<DriverRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string? EmptyNote { get; private set; }

    /// <summary>Where a driver can come from, with the name of this PC if it is known.</summary>
    [ObservableProperty]
    public partial string Sources { get; private set; } = "";

    /// <summary>What this PC shows that is worth knowing before a repair. None of it proves damaged files.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Signs { get; private set; } = [];

    public IReadOnlyList<GuideStep> Steps { get; } =
    [
        new(1, "Install waiting updates and restart", "An update that is half done causes the same trouble as a damaged file.", "Depends on the updates.", "Installs what Windows Update offers.", null, Updates),
        new(2, "Look without changing anything", "Compares the protected files of Windows with what they should be. If it finds no damage, you can stop here.", "Microsoft names no time. The window counts up to 100 percent. Leave it open.", "Nothing.", "sfc /verifyonly", null),
        new(3, "Repair the store of originals", "Windows takes replacements from this store, so it comes first.", "Several minutes, says Microsoft. It can seem to stand still.", "Replaces damaged originals. It normally downloads them from Windows Update.", "DISM.exe /Online /Cleanup-image /Restorehealth", null),
        new(4, "Repair the system files", "Compares again and replaces what is damaged. Restart afterwards.", "About as long as step 2.", "Puts back Microsoft’s version of damaged files. A system file that somebody changed on purpose goes back too. Your own files and apps stay.", "sfc /scannow", null),
        new(5, "If damage stays, install Windows again through Windows Update", "On the page Recovery this is called “Fix problems using Windows Update”. Older versions of Windows 11 and some PCs from work or school do not have it.", "Microsoft names no time. Plan for a large update, with power and internet.", "Replaces Windows itself. Apps, files and settings stay. Back up what matters first anyway.", null, Recovery),
    ];

    [RelayCommand]
    public void Go(FindingAction action) => _shell.Navigate(action.Destination);

    [RelayCommand]
    public void OpenOptionalUpdates() => _shell.Navigate("ms-settings:windowsupdate-optionalupdates");

    protected override void OnShown() => _ = _state.RefreshIfOlderAsync(TimeSpan.FromMinutes(1));

    partial void OnListChanged(DriverList value) => ShowRows();

    private void Load()
    {
        MachineProfile? machine = _state.Profile;
        string place = machine?.SystemModel is { Length: > 0 } model ? $"the maker of this PC, {model}," : machine?.Motherboard is { Length: > 0 } board ? $"the maker of the mainboard, {board}," : "the maker of the PC";
        Sources = $"Look in Windows Update first, under Optional updates. If nothing is there, look at the support page of {place} or of the device. Type that address yourself, and do not use programs that promise to find drivers.";
        Signs = [.. ReadSigns()];
        if (_state.Devices is not { } devices)
        {
            _report = null;
            Headline = _state.LoadedAt is null ? "Reading the devices" : "Windows did not give the list of devices";
            Counts = null;
            Problems = Quiet = [];
            ShowRows();
            return;
        }

        _report = DeviceReport.Of(devices);
        Problems = [.. _report.Problems.Select(r => new DriverRow(r))];
        Quiet = [.. _report.Quiet.Select(r => new DriverRow(r))];
        int count = _report.Problems.Sum(r => r.Count);
        int unknown = devices.Count(d => d.Problem is null);
        Headline = count == 0 ? "No connected device reports a problem" : Format.Plural(count, "device needs", "devices need") + " something";
        Counts = $"Windows lists {Format.Plural(devices.Count, "connected device", "connected devices")}. {Format.Count(devices.Count(d => d.IsWindowsDriver))} of them use a driver that comes with Windows and {Format.Count(devices.Count(d => !d.IsWindowsDriver && d.DriverVersion is not null))} one from a maker."
            + (unknown > 0 ? $" For {Format.Count(unknown)} it did not say whether they work." : "");
        ShowRows();
    }

    private void ShowRows()
    {
        Rows = _report is null ? [] : [.. _report.All.Where(r => r.Device.DriverVersion is not null && (List == DriverList.All || !r.Device.IsWindowsDriver)).Select(r => new DriverRow(r))];
        EmptyNote = Rows.Count > 0 ? null : _report is null ? "Nothing to show, because the list could not be read." : "Every device uses a driver that comes with Windows.";
    }

    private IEnumerable<string> ReadSigns()
    {
        if (_state.LoadedAt is null)
        {
            yield break;
        }

        if (_state.RestartPending)
        {
            yield return "Windows is waiting for a restart to finish an update. Do that first.";
        }

        if (_state.Stability is not { } events)
        {
            yield return "Recent errors could not be read.";
            yield break;
        }

        static string Times(int count) => count == 1 ? "once" : $"{Format.Count(count)} times";
        int crashes = events.Count(e => e.Kind == StabilityKind.SystemCrash);
        int shutdowns = events.Count(e => e.Kind == StabilityKind.UnexpectedShutdown);
        yield return crashes > 0 ? $"Windows itself crashed {Times(crashes)} in the last 30 days. A driver or hardware is more often the reason than a damaged file."
            : shutdowns > 0 ? $"This PC lost power or was forced off {Times(shutdowns)} in the last 30 days. Windows itself did not crash."
            : "Windows did not crash in the last 30 days.";
        if (events.Any(e => e.AppName is not null))
        {
            yield return "Apps crashed or stopped answering. If it is always the same app, update or reinstall that app first.";
        }
    }
}
