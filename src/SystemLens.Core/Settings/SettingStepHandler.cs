using System.Globalization;
using SystemLens.Core.Actions;

namespace SystemLens.Core.Settings;

/// <summary>Switches one known setting to one known choice, and puts back exactly what was stored before, or nothing if nothing was.</summary>
public sealed class SettingStepHandler(IWindowsSettings windows, SettingsCatalog catalog) : IStepHandler
{
    private const string NotSet = "none";
    private const string Unlisted = "This version of SystemLens does not know the setting.";

    public Type StepType => typeof(SettingStep);

    public StepState Observe(PlanStep step)
    {
        if (Find(step) is not { Key: not null } setting)
        {
            return new StepState("unlisted", "Not known");
        }

        StoredValue stored = windows.Read(setting);
        return new StepState(Token(stored), SettingsCheck.Describe(setting, stored));
    }

    /// <summary>Nothing stored counts as well when the default is what was chosen, because Windows then works that way.</summary>
    public bool IsSatisfied(PlanStep step, StepState state)
    {
        int wanted = ((SettingStep)step).Value;
        return state.Token == Token(wanted) || (state.Token == NotSet && Find(step)?.Default == wanted);
    }

    /// <summary>Asks the list, the policies and the version of Windows again, so a plan alone can never name anything else.</summary>
    public string? Refuse(PlanStep step)
    {
        var change = (SettingStep)step;
        if (Find(step) is not { } setting)
        {
            return Unlisted;
        }

        SettingChoice? choice = setting.Choice(change.Value);
        return SettingsCheck.Of(setting, windows).Reason
            ?? (choice is null || choice.Name != change.Choice ? "This version of SystemLens does not know that choice." : choice.OnlyInWindows);
    }

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        WindowsSetting setting = Find(step) ?? throw new InvalidOperationException(Unlisted);
        IReadOnlyList<string> made = windows.Write(setting, ((SettingStep)step).Value);
        return new StepOutcome(string.Join('|', made.Prepend(step.Before.Token)));
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        WindowsSetting setting = Find(step) is { Key: not null } found ? found : throw new InvalidOperationException(Unlisted);
        (StoredValue earlier, string[] made) = Parse(setting, restoreData);
        if (SettingsCheck.Of(setting, windows) is { CanChange: false } state)
        {
            throw new InvalidOperationException(state.Reason);
        }

        StepState now = Observe(step);
        if (now.Token == Token(earlier))
        {
            return; // The user or Windows was faster.
        }

        if (!IsSatisfied(step, now))
        {
            throw new InvalidOperationException("The setting was changed after SystemLens changed it. It is now: " + now.Description + ".");
        }

        if (earlier.Kind == StoredKind.NotSet)
        {
            windows.Clear(setting, made);
        }
        else
        {
            windows.Write(setting, earlier.Number);
        }

        if (Observe(step).Token != Token(earlier))
        {
            throw new InvalidOperationException("Windows reported no error, but the setting did not change back.");
        }
    }

    /// <summary>The record lies in a file that other programs can edit, so it may only name a listed choice and keys on the way to this setting.</summary>
    private static (StoredValue Earlier, string[] MadeKeys) Parse(WindowsSetting setting, string restoreData)
    {
        string[] parts = restoreData.Split('|');
        string[] made = parts[1..];
        if (made.All(k => k.Length > 0 && (setting.Key + "\\").StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase)))
        {
            if (parts[0] == NotSet)
            {
                return (StoredValue.NotSet, made);
            }

            if (made.Length == 0 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int number) && setting.Choice(number) is not null)
            {
                return (new StoredValue(StoredKind.Number, number), made);
            }
        }

        throw new InvalidOperationException("The record of the earlier state cannot be used.");
    }

    private WindowsSetting? Find(PlanStep step) => catalog.Find(((SettingStep)step).SettingId);

    private static string Token(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static string Token(StoredValue stored) => stored.Kind switch
    {
        StoredKind.NotSet => NotSet,
        StoredKind.Number => Token(stored.Number),
        _ => "other",
    };
}
