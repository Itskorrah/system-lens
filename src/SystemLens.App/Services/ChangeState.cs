using System.IO;
using SystemLens.Core.Changes;

namespace SystemLens.App.Services;

/// <summary>
/// Puts what Windows recorded and what SystemLens knows on one timeline. Each time it also compares this PC with the
/// last look, at the start and then about once an hour, because Windows does not record every change. Lives on the interface thread.
/// </summary>
public sealed class ChangeState
{
    public static readonly TimeSpan LookEvery = TimeSpan.FromHours(1);
    private readonly AppServices _services;
    private Task? _refresh;

    public ChangeState(AppServices services, SystemState state)
    {
        _services = services;
        state.Changed += (_, _) => _ = RefreshIfOlderAsync(LookEvery);
    }

    public event EventHandler? Changed;

    public Timeline? Timeline { get; private set; }

    /// <summary>Why the timeline could not be made, or null. An earlier one is kept.</summary>
    public string? Problem { get; private set; }

    public DateTimeOffset? LoadedAt { get; private set; }

    /// <summary>One at a time. Asking during one gets another right after it, because it may have started before what the caller did.</summary>
    public Task RefreshAsync() => _refresh = _refresh is { IsCompleted: false } running ? AfterAsync(running) : ReadAsync();

    public Task RefreshIfOlderAsync(TimeSpan age) =>
        _refresh is { IsCompleted: false } running ? running
        : LoadedAt is { } at && (DateTimeOffset.Now - at).Duration() < age ? Task.CompletedTask
        : RefreshAsync();

    private async Task AfterAsync(Task running)
    {
        await running;
        await ReadAsync();
    }

    private async Task ReadAsync()
    {
        try
        {
            Timeline = await Task.Run(Read);
            Problem = null;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Problem = "The timeline could not be read. " + ex.Message;
        }

        LoadedAt = DateTimeOffset.Now;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private Timeline Read()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        WindowsRecords windows = _services.Machine.ReadChanges();
        if (_services.Memory.IsOn)
        {
            _services.Memory.Look(WhatIsThere(windows), now);
        }

        IReadOnlyList<Core.History.MinuteRecord> minutes = _services.History.Minutes(now - TimelineBuilder.Period);
        return TimelineBuilder.Build(
            windows,
            new OwnRecords
            {
                Runs = new(_services.History.Recent(500)),
                Minutes = _services.Monitor.IsRecording ? new(minutes) : Reading.Off(minutes, null, "Recording activity is turned off in Settings."),
                Noticed = _services.Memory.Read(now - TimelineBuilder.Period),
            },
            now,
            TimeZoneInfo.Local);
    }

    /// <summary>A part that cannot be read now is left out, so that it does not look as if it were empty.</summary>
    private Dictionary<StatePart, IReadOnlyList<SeenItem>> WhatIsThere(WindowsRecords windows)
    {
        var parts = new Dictionary<StatePart, IReadOnlyList<SeenItem>>();
        void Add(StatePart part, Func<IReadOnlyList<SeenItem>> read)
        {
            try
            {
                parts[part] = read();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
            {
                // The next look tries again.
            }
        }

        if (windows.Apps.Items is { } apps)
        {
            Add(StatePart.Apps, () => ChangeMemory.Apps(apps));
        }

        Add(StatePart.Startup, () => ChangeMemory.Startup(_services.Machine.ReadStartup()));
        Add(StatePart.Settings, () => ChangeMemory.Settings(_services.Settings, _services.WindowsSettings));
        return parts;
    }
}
