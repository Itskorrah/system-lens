using System.Text;
using SystemLens.Core.Machine;

namespace SystemLens.Core.Actions;

/// <summary>Lets SystemLens itself start with Windows, or no longer. It names no command of its own choice: the handler accepts only its own.</summary>
/// <param name="Command">What Windows runs at sign-in, as shown in the review.</param>
public sealed record AutoStartStep(bool Enable, string Command) : PlanStep
{
    public override string Title => Enable ? "Start with Windows" : "No longer start with Windows";
    public override string Target => "SystemLens";
    public override string ProposedState => Enable ? "Starts at sign-in" : "Does not start at sign-in";
}

/// <param name="Approval">The on/off record of Windows for this entry, or null when nobody has switched it.</param>
public sealed record OwnEntry(string Command, byte[]? Approval);

/// <summary>The one startup entry that belongs to SystemLens. Behind an interface so that tests and the demo never touch a real registry.</summary>
public interface IOwnStartup
{
    /// <summary>What this copy of SystemLens would enter.</summary>
    string Command { get; }

    /// <summary>Null when there is no entry.</summary>
    OwnEntry? Read();

    /// <summary>Null removes the entry together with its on/off record.</summary>
    void Write(OwnEntry? entry);
}

public enum AutoStart
{
    Off,
    On,

    /// <summary>The entry is there, but it was switched off in Task Manager, in Settings or on the page Startup apps.</summary>
    SwitchedOff,

    /// <summary>The entry leads to another folder, for example because SystemLens was moved.</summary>
    Elsewhere,

    /// <summary>Another program uses the same name for its entry.</summary>
    Foreign,
}

public sealed class AutoStartStepHandler(IOwnStartup startup) : IStepHandler
{
    public const string Argument = "--background";
    private const string None = "none";
    private const string Program = "SystemLens.exe";

    public Type StepType => typeof(AutoStartStep);

    /// <summary>The command for a program file. Nothing else is ever entered.</summary>
    public static string CommandFor(string program) => $"\"{program}\" {Argument}";

    /// <summary>Whether a command could have been entered by a copy of SystemLens, wherever it was.</summary>
    public static bool IsOurs(string command) => ProgramOf(command) is { } path && Path.IsPathFullyQualified(path) && Path.GetFileName(path).Equals(Program, StringComparison.OrdinalIgnoreCase);

    /// <summary>The program file in such a command, or null.</summary>
    public static string? ProgramOf(string command) =>
        command.StartsWith('"') && command.EndsWith("\" " + Argument, StringComparison.Ordinal) && command[1..^(Argument.Length + 2)] is { Length: > 0 } path && !path.Contains('"', StringComparison.Ordinal) ? path : null;

    public static AutoStart StateOf(IOwnStartup startup) => startup.Read() is not { } entry ? AutoStart.Off
        : !IsOurs(entry.Command) ? AutoStart.Foreign
        : !entry.Command.Equals(startup.Command, StringComparison.OrdinalIgnoreCase) ? AutoStart.Elsewhere
        : StartupApproval.IsEnabled(entry.Approval) ? AutoStart.On : AutoStart.SwitchedOff;

    public StepState Observe(PlanStep step) => Describe(startup.Read());

    public bool IsSatisfied(PlanStep step, StepState state) => ((AutoStartStep)step).Enable ? StateOf(startup) == AutoStart.On : state.Token == None;

    public string? Refuse(PlanStep step)
    {
        var change = (AutoStartStep)step;
        return change.Command != startup.Command || !IsOurs(change.Command) ? "SystemLens now runs from another folder. Open the page again."
            : StateOf(startup) == AutoStart.Foreign ? "Another program uses the name SystemLens for its own startup entry, so SystemLens leaves it alone."
            : null;
    }

    public string? Prepare(PlanStep step) => step.Before.Token;

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        startup.Write(((AutoStartStep)step).Enable ? new OwnEntry(startup.Command, null) : null);
        return new StepOutcome(step.Before.Token);
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        OwnEntry? earlier = Parse(restoreData);
        StepState now = Observe(step);
        if (now.Token == Describe(earlier).Token)
        {
            return;
        }

        if (now.Token != Describe(((AutoStartStep)step).Enable ? new OwnEntry(((AutoStartStep)step).Command, null) : null).Token)
        {
            throw new ChangedSinceException("The startup entry was changed after SystemLens changed it. It is now: " + now.Description + ".");
        }

        startup.Write(earlier);
    }

    private static StepState Describe(OwnEntry? entry) => entry is null ? new StepState(None, "Does not start at sign-in")
        : new StepState(Convert.ToBase64String(Encoding.UTF8.GetBytes(entry.Command)) + "|" + (entry.Approval is { } record ? Convert.ToHexString(record) : None),
            StartupApproval.IsEnabled(entry.Approval) ? "Starts at sign-in" : "Entered, but switched off");

    /// <summary>The record lies in a file that other programs can edit, so it may only name a copy of SystemLens.</summary>
    private static OwnEntry? Parse(string token)
    {
        if (token == None)
        {
            return null;
        }

        try
        {
            if (token.Split('|') is [var command, var record] && Encoding.UTF8.GetString(Convert.FromBase64String(command)) is var text && IsOurs(text))
            {
                return new OwnEntry(text, record == None ? null : Convert.FromHexString(record) is { Length: StartupApproval.Length } bytes ? bytes : throw new FormatException());
            }
        }
        catch (FormatException)
        {
            // Said below.
        }

        throw new InvalidOperationException("The record of the earlier state cannot be used.");
    }
}
