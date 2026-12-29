using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Formatting;
using SystemLens.Core.History;

namespace SystemLens.App.ViewModels;

public enum UsePeriod { Today = 1, Week = 7, Month = 30 }

/// <summary>What one app has used in the chosen time.</summary>
public sealed record AppUseRow(AppUse Use)
{
    public string Name => Use.Title ?? Use.Program;
    public string Program => Use.Program;
    public TimeSpan Time => Use.ProcessorTime;
    public string TimeText => Use.ProcessorTime.TotalSeconds < 1 ? "Under 1 second" : Format.Duration(Use.ProcessorTime);
    public long Bytes => Use.DiskBytes;
    public string BytesText => Use.DiskBytes == 0 ? "0" : Format.Bytes(Use.DiskBytes);
    public int Days => Use.Days;
    public string DaysText => Format.Count(Use.Days);

    public override string ToString() => Name;
}

/// <summary>What apps have used over days, as far as SystemLens was open.</summary>
public sealed partial class AppHistoryViewModel(AppServices services, ShellViewModel shell) : ObservableObject
{
    [ObservableProperty]
    public partial UsePeriod Period { get; set; } = UsePeriod.Week;

    [ObservableProperty]
    public partial IReadOnlyList<AppUseRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string Note { get; private set; } = "";

    /// <summary>Nothing about apps is kept before somebody wants it.</summary>
    [ObservableProperty]
    public partial bool IsOffered { get; private set; }

    [RelayCommand]
    public void Keep()
    {
        shell.Settings.KeepsApps = true;
        Load();
    }

    public void Load()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Now);
        IReadOnlyList<AppUse> uses = services.History.AppUses(today.AddDays(1 - (int)Period));
        Rows = [.. uses.OrderByDescending(u => u.ProcessorTime).Select(u => new AppUseRow(u))];
        IsOffered = !services.Monitor.KeepsApps;
        Note = IsOffered ? "SystemLens does not keep what each app uses. If you want it, it adds up processor time, reading and writing for each app while it is open. The names of your apps then stay on this PC, for 30 days."
            : uses.Count == 0 ? "Nothing here yet. SystemLens adds up what each app uses once a minute while it is open."
            : "Counts only the time when SystemLens was open. It stays on this PC, for 30 days.";
    }

    partial void OnPeriodChanged(UsePeriod value) => Load();
}
