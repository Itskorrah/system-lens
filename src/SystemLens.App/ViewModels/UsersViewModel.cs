using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Formatting;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.ViewModels;

/// <summary>Everything that runs for one person, or for Windows itself.</summary>
public sealed partial class UserRow(int? session, string name) : ObservableObject
{
    /// <summary>Null for what runs for nobody in particular.</summary>
    public int? Session { get; } = session;
    public string Name { get; } = name;

    [ObservableProperty]
    public partial string State { get; set; } = "";

    [ObservableProperty]
    public partial string Cpu { get; set; } = "";

    [ObservableProperty]
    public partial string Memory { get; set; } = "";

    [ObservableProperty]
    public partial string Disk { get; set; } = "";

    [ObservableProperty]
    public partial string Gpu { get; set; } = "";

    [ObservableProperty]
    public partial string Network { get; set; } = ProcessRow.NotMeasured;

    public override string ToString() => Name;
}

public sealed record UserApp(string Name, string Memory);

/// <summary>Who is signed in, and what their programs use.</summary>
public sealed partial class UsersViewModel(AppServices services, ShellViewModel shell, Func<ProcessGroup, string> nameOf) : ObservableObject
{
    private const int MostApps = 12;
    private bool _isReading;

    public ObservableCollection<UserRow> Rows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial UserRow? Selected { get; set; }

    public bool HasSelection => Selected is not null;

    /// <summary>The largest apps of the selected person.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<UserApp> Apps { get; private set; } = [];

    [ObservableProperty]
    public partial string AppsTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string? Failure { get; private set; }

    internal Task Reading { get; private set; } = Task.CompletedTask;

    public Task ReadAsync() => _isReading ? Reading : Reading = ReadNowAsync();

    /// <summary>Windows itself signs people out and manages their accounts.</summary>
    [RelayCommand]
    public void OpenAccounts() => shell.Navigate("ms-settings:otherusers");

    partial void OnSelectedChanged(UserRow? value) => ShowApps();

    private async Task ReadNowAsync()
    {
        _isReading = true;
        try
        {
            IReadOnlyList<UserSession>? users = await Task.Run(services.Users.Read);
            Failure = users is null ? "Windows does not say who is signed in." : null;
            Show(users ?? []);
        }
        finally
        {
            _isReading = false;
        }
    }

    private void Show(IReadOnlyList<UserSession> users)
    {
        IReadOnlyList<ProcessReading> all = services.Monitor.Processes;
        HashSet<int> known = [.. users.Select(u => u.Session)];
        (int? Session, string Name, string State)[] wanted =
        [
            .. users.OrderByDescending(u => u.IsActive).ThenBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase).Select(u => ((int?)u.Session, u.Name,
                (u.IsActive ? "Using this PC" : "Not using it now") + (u.SignedInAt is { } at ? ", signed in " + Format.Ago(at, DateTimeOffset.Now) : ""))),
            (null, "Windows and its services", "Runs for everyone"),
        ];
        if (!wanted.Select(w => (w.Session, w.Name)).SequenceEqual(Rows.Select(r => (r.Session, r.Name))))
        {
            UserRow? before = Selected;
            Rows.Clear();
            foreach ((int? session, string name, _) in wanted)
            {
                Rows.Add(new UserRow(session, name));
            }

            Selected = Rows.FirstOrDefault(r => r.Session == before?.Session && r.Name == before?.Name) ?? Rows[0];
        }

        for (int i = 0; i < wanted.Length; i++)
        {
            ProcessReading[] mine = [.. all.Where(p => p.Id != 0 && (wanted[i].Session is { } session ? p.SessionId == session : !known.Contains(p.SessionId)))];
            UserRow row = Rows[i];
            row.State = wanted[i].State;
            row.Cpu = Format.Percent(mine.Sum(p => p.CpuPercent));
            row.Memory = Format.Bytes(mine.Sum(p => p.PrivateWorkingSetBytes));
            row.Disk = mine.Sum(p => p.IoBytesPerSecond) is >= 1024 and var disk ? Format.Rate(disk) : "0";
            row.Gpu = Format.Percent(Math.Min(100, mine.Sum(p => p.GpuPercent)));
            row.Network = !mine.Any(p => p.NetworkBytesPerSecond is not null) ? ProcessRow.NotMeasured : mine.Sum(p => p.NetworkBytesPerSecond ?? 0) is >= 100 and var moved ? Format.Rate(moved) : "0";
        }

        ShowApps();
    }

    private void ShowApps()
    {
        if (Selected is not { } row)
        {
            Apps = [];
            return;
        }

        HashSet<int> known = [.. Rows.Select(r => r.Session).OfType<int>()];
        IReadOnlyList<ProcessGroup> groups = ProcessGroups.ByName(services.Monitor.Processes.Where(p => row.Session is { } session ? p.SessionId == session : !known.Contains(p.SessionId)));
        Apps = [.. groups.OrderByDescending(g => g.MemoryBytes).Take(MostApps).Select(g => new UserApp(nameOf(g), Format.Bytes(g.MemoryBytes)))];
        AppsTitle = groups.Count > MostApps ? $"The largest {MostApps} of {groups.Count} apps" : Format.Plural(groups.Count, "app", "apps");
    }
}
