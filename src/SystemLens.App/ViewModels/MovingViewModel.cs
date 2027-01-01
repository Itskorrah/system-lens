using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Formatting;
using SystemLens.Core.Recovery;
using SystemLens.Core.Settings;

namespace SystemLens.App.ViewModels;

public enum MovingStep { Start, Making, Opened }

/// <summary>Something that can go into a setup, or that an opened setup asks for.</summary>
public sealed partial class MovingRow(string id, string name, string detail, string state, bool canChoose, Action changed) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Detail { get; } = detail;
    public string State { get; } = state;
    public bool CanChoose { get; } = canChoose;
    internal WantedPreview? Wanted { get; init; }

    [ObservableProperty]
    public partial bool IsChosen { get; set; } = canChoose;

    partial void OnIsChosenChanged(bool value) => changed();

    public override string ToString() => State.Length > 0 ? $"{Name}, {State}" : Name;
}

public sealed record TemplateRow(WorkstationTemplate Template)
{
    public string Name => Template.Setup.Name;
    public string What => Template.What;
    public override string ToString() => $"{Name}, {What}";
}

/// <summary>Writes down what a PC should be like, and shows on another PC what that would change there.</summary>
public sealed partial class MovingViewModel(AppServices services, SystemState state, ShellViewModel shell) : ObservableObject
{
    private Workstation? _opened;

    public IReadOnlyList<TemplateRow> Templates { get; } = [.. WorkstationTemplate.Load().Select(t => new TemplateRow(t))];

    [ObservableProperty]
    public partial MovingStep Step { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string SetupName { get; set; } = "";

    [ObservableProperty]
    public partial string Checklist { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<MovingRow> Apps { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<MovingRow> Settings { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> Notes { get; private set; } = [];

    [ObservableProperty]
    public partial string AppsNote { get; private set; } = "";

    [ObservableProperty]
    public partial string SettingsNote { get; private set; } = "";

    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    public bool CanSave => Step == MovingStep.Making && Apps.Concat(Settings).Any(r => r.IsChosen);
    public bool CanInstall => Step == MovingStep.Opened && Apps.Any(r => r.IsChosen);
    public bool CanSet => Step == MovingStep.Opened && Settings.Any(r => r.IsChosen);
    public string InstallLabel => $"Look up {Format.Plural(Apps.Count(r => r.IsChosen), "app", "apps")}";
    public string SetLabel => $"Review {Format.Plural(Settings.Count(r => r.IsChosen), "setting", "settings")}";

    [RelayCommand]
    public async Task MakeAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        Problem = "";
        try
        {
            (IReadOnlyList<CatalogueApp> apps, IReadOnlyList<SettingState> settings) = await Task.Run(() =>
                (WorkstationPreview.Apps(services.Apps, services.Machine.ReadApps()), WorkstationPreview.WorthTaking(SettingsCheck.Of(services.Settings, services.WindowsSettings))));
            Apps = [.. apps.Select(a => new MovingRow(a.Id, a.Name, a.What, "", true, Report))];
            Settings = [.. settings.Select(s => new MovingRow(s.Setting.Id, s.Setting.Name, s.Current!.Effect, s.Current.Name, true, Report) { Wanted = new WantedPreview(s.Setting.Name, s.Now, s.Current.Name, WantedState.Same, null, s, s.Current) })];
            AppsNote = apps.Count == 0 ? "None of your apps is in the list of SystemLens. An app list under Apps can hold more, because it asks WinGet." : "These are the apps that SystemLens knows by name. An app list under Apps can hold more, because it asks WinGet.";
            SettingsNote = settings.Count == 0 ? "No setting that SystemLens knows differs from how Windows comes." : "Only settings that differ from how Windows comes.";
            SetupName = "My PC";
            Checklist = "Copy Documents, Pictures and the Desktop.\nSign in to your accounts again.\nWrite down licence keys somewhere safe. They are not in this file.";
            Title = "A setup of this PC";
            Show(MovingStep.Making);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        if (!CanSave || services.ListPlaces.ChooseNewSetup($"PC setup {DateTime.Now:yyyy-MM-dd}.json") is not { } path)
        {
            return;
        }

        var setup = new Workstation(
            SetupName.Trim() is { Length: > 0 } name ? name : "My PC",
            [.. Apps.Where(r => r.IsChosen).Select(r => r.Id)],
            [.. Settings.Where(r => r.IsChosen).Select(r => new WantedSetting(r.Id, r.Wanted!.Choice!.Data))],
            [],
            [.. Checklist.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]);
        Problem = "";
        try
        {
            await File.WriteAllTextAsync(path, setup.Write());
            shell.Notice = $"Saved {Path.GetFileName(path)}." + (services.IsDemo ? " In the demo it goes to a temporary folder that is removed at the end." : " Copy it to the other PC and open it there. It holds no passwords, keys or files of yours.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problem = "The setup was not saved. " + ex.Message;
        }
    }

    [RelayCommand]
    public async Task OpenAsync()
    {
        if (services.ListPlaces.ChooseSetup() is not { } path)
        {
            return;
        }

        Problem = "";
        try
        {
            byte[] content = await Task.Run(() =>
            {
                using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                byte[] buffer = new byte[Workstation.MostBytes + 1];
                return buffer[..file.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false)];
            });
            await PreviewAsync(Workstation.Read(content));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Problem = ex.Message;
        }
    }

    [RelayCommand]
    public Task UseTemplateAsync(TemplateRow template) => PreviewAsync(template.Template.Setup);

    internal async Task PreviewAsync(Workstation setup)
    {
        IsBusy = true;
        try
        {
            (IReadOnlyList<WantedPreview> settings, IReadOnlyDictionary<string, Core.Machine.InstalledApp> here) = await Task.Run(() =>
                (WorkstationPreview.Settings(setup, SettingsCheck.Of(services.Settings, services.WindowsSettings)), services.Apps.On(services.Machine.ReadApps())));
            _opened = setup;
            Apps = [.. setup.Apps.Select(id => (Id: id, App: services.Apps.Find(id), IsHere: here.ContainsKey(id))).OrderBy(a => a.IsHere)
                .Select(a => new MovingRow(a.Id, a.App?.Name ?? a.Id, a.App?.What ?? "SystemLens does not know this app. WinGet is asked before anything is installed.", a.IsHere ? "Already here" : "Not here yet", !a.IsHere, Report))];
            Settings = [.. settings.Select(s => new MovingRow(s.Setting?.Setting.Id ?? s.Name, s.Name, s.Reason ?? "", s.State == WantedState.Same ? "Already so" : s.Choice is null ? "Left out" : $"{s.Now} now, {s.Wanted} in the setup", s.State == WantedState.CanChange, Report) { Wanted = s })];
            Notes = [.. setup.Tools.Select(t => $"{t.Name} {t.Version}".Trim() + " was on the other PC."), .. setup.Checklist];
            AppsNote = Apps.Count == 0 ? "The setup names no apps." : "Looking them up asks WinGet over the internet. You see each app before anything is installed.";
            SettingsNote = Settings.Count == 0 ? "The setup names no settings." : "You review them before anything changes, and can undo it.";
            Title = setup.Name;
            Show(MovingStep.Opened);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public Task InstallAsync()
    {
        string[] ids = [.. Apps.Where(r => r.IsChosen).Select(r => r.Id)];
        AppsViewModel apps = shell.Pages.OfType<AppsViewModel>().Single();
        shell.SelectedPage = apps;
        apps.Tab = AppsTab.Lists;
        return apps.Lists.LookUpAsync(new AppList(ids, [], 0), Title);
    }

    [RelayCommand]
    public void SetThem()
    {
        SettingRequest[] settings = [.. Settings.Where(r => r.IsChosen).Select(r => r.Wanted is { Setting: { } s, Choice: { } c } ? new SettingRequest(s.Setting, c) : null).OfType<SettingRequest>()];
        if (settings.Length == 0)
        {
            return;
        }

        shell.Dialog = new PlanDialogViewModel(services, services.Plans.SetAsIn($"the setup {Title}", settings, []), "Set them", run =>
        {
            shell.Dialog = null;
            if (run is not null && _opened is { } setup)
            {
                _ = state.RefreshAsync();
                _ = PreviewAsync(setup);
            }
        });
    }

    [RelayCommand]
    public void Back()
    {
        Problem = "";
        _opened = null;
        Show(MovingStep.Start);
    }

    private void Show(MovingStep step)
    {
        Step = step;
        Report();
    }

    private void Report()
    {
        foreach (string name in new[] { nameof(CanSave), nameof(CanInstall), nameof(CanSet), nameof(InstallLabel), nameof(SetLabel) })
        {
            OnPropertyChanged(name);
        }
    }
}
