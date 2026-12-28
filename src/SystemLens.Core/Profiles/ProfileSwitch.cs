using System.Text.Json;
using SystemLens.Core.Actions;
using SystemLens.Core.Formatting;
using SystemLens.Core.History;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Profiles;

public enum ActiveItemStatus
{
    /// <summary>As the profile set it. Ending the profile puts the earlier state back.</summary>
    On,
    /// <summary>Already as it was before the profile.</summary>
    AsBefore,
    /// <summary>Someone chose something else since. That choice stays.</summary>
    Changed,
    /// <summary>As the profile set it, but SystemLens cannot put it back at the moment.</summary>
    Blocked,
}

/// <param name="Now">How it is set at the moment, in words.</param>
/// <param name="Reason">Why it is blocked, or null.</param>
public sealed record ActiveItem(int Index, SettingStep Step, ActiveItemStatus Status, string Now, string? Reason = null)
{
    /// <summary>What ending the profile leads to.</summary>
    public string Afterwards => Status is ActiveItemStatus.Changed or ActiveItemStatus.Blocked ? "Stays" : Step.Before.Description;
}

/// <summary>The profile that is on, worked out from the record of its change and from how Windows is set now.</summary>
/// <param name="Items">What is still to be settled when it ends.</param>
public sealed record ActiveProfile(string Id, string Name, ActionRun Run, IReadOnlyList<ActiveItem> Items)
{
    public DateTimeOffset Since => Run.StartedAt;

    /// <summary>Ending it was begun, but something is left.</summary>
    public bool IsPartlyEnded => Run.Steps.Any(s => s.Result.Status == StepStatus.Restored);

    /// <summary>SystemLens or the PC stopped while it was being switched on, so some of it may be missing.</summary>
    public bool WasInterrupted => Run.Status is RunStatus.Interrupted or RunStatus.Running;
}

/// <summary>
/// Switches one profile on at a time and ends it again. The settings themselves are changed and put back by <see cref="ActionExecutor"/>,
/// and its journal holds the earlier state. All that is kept here is which run belongs to the profile, so a crash at any moment
/// leaves nothing that contradicts it.
/// </summary>
public sealed class ProfileSwitch(HistoryStore store, ActionExecutor executor, SettingsCatalog catalog, IWindowsSettings windows)
{
    internal const string OnSetting = "profile.on";

    private sealed record Mark(string Id, string Name, Guid Plan);

    /// <summary>Changes nothing. Null when no profile is on.</summary>
    public ActiveProfile? Read()
    {
        if (ReadMark() is not { } mark || store.RunOf(mark.Plan) is not { CanRestore: true } run)
        {
            return null; // Never started, never changed anything, or everything is settled.
        }

        return new ActiveProfile(mark.Id, mark.Name, run, [.. run.Steps.Where(s => s.Result.CanRestore && s.Step is SettingStep).Select(s => Look(s.Index, (SettingStep)s.Step))]);
    }

    /// <summary>Ends the profile that is on, if there is one, and then switches on the approved one. If the first cannot end completely, the second does not start.</summary>
    public async Task<(ActionRun? Ended, ActionRun Started)> SwitchOnAsync(Profile profile, ApprovedPlan approved, IProgress<StepRecord>? progress, CancellationToken cancellation)
    {
        ActionRun? ended = null;
        if (Read() is { } before)
        {
            ended = await EndAsync(before.Run, null, cancellation).ConfigureAwait(false);
            if (ended.CanRestore)
            {
                throw new InvalidOperationException($"{before.Name} did not end completely, so {profile.Name} was not switched on. " + (ended.Steps.FirstOrDefault(s => s.Result.CanRestore)?.Result.Message ?? ""));
            }

            cancellation.ThrowIfCancellationRequested();
        }

        // Before the first change, so that a crash cannot leave a profile on that nobody knows about.
        store.SetSetting(OnSetting, JsonSerializer.Serialize(new Mark(profile.Id, profile.Name, approved.Plan.Id)));
        try
        {
            return (ended, await executor.RunAsync(approved, progress, cancellation).ConfigureAwait(false));
        }
        finally
        {
            Tidy();
        }
    }

    /// <summary>Puts back what the profile changed. A newer choice stays, and what cannot be put back now is kept for another try.</summary>
    /// <param name="run">The run that switched it on. It may be the one in memory, in case it could not be saved.</param>
    public async Task<ActionRun> EndAsync(ActionRun run, IProgress<StepRecord>? progress, CancellationToken cancellation)
    {
        try
        {
            return await executor.RestoreAsync(run, progress, cancellation, settle: true).ConfigureAwait(false);
        }
        finally
        {
            Tidy();
        }
    }

    /// <summary>Ends the profile and leaves the rest as it is now. History can still undo it.</summary>
    public void LetGo() => store.RemoveSetting(OnSetting);

    private void Tidy()
    {
        try
        {
            if (ReadMark() is { } mark && store.RunOf(mark.Plan) is not { CanRestore: true })
            {
                store.RemoveSetting(OnSetting);
            }
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException)
        {
            // A mark that is left over says nothing, because Read looks at the run. It must not hide how the run went.
        }
    }

    private Mark? ReadMark()
    {
        try
        {
            return store.GetSetting(OnSetting) is { } text ? JsonSerializer.Deserialize<Mark>(text) : null;
        }
        catch (JsonException)
        {
            return null; // The change itself is still in History.
        }
    }

    private ActiveItem Look(int index, SettingStep step)
    {
        if (catalog.Find(step.SettingId) is not { Key: not null } setting)
        {
            return new ActiveItem(index, step, ActiveItemStatus.Blocked, "Not known", "This version of SystemLens does not know the setting.");
        }

        SettingState state = SettingsCheck.Of(setting, windows);
        StepState now;
        try
        {
            now = SettingStepHandler.State(setting, windows.Read(setting));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new ActiveItem(index, step, ActiveItemStatus.Blocked, state.Now, state.Reason);
        }

        return now.Token == step.Before.Token ? new ActiveItem(index, step, ActiveItemStatus.AsBefore, now.Description)
            : now.Token != SettingStepHandler.Token(step.Value) ? new ActiveItem(index, step, ActiveItemStatus.Changed, now.Description)
            : state.CanChange ? new ActiveItem(index, step, ActiveItemStatus.On, now.Description)
            : new ActiveItem(index, step, ActiveItemStatus.Blocked, now.Description, state.Reason);
    }
}
