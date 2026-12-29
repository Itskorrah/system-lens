using Microsoft.Win32;
using SystemLens.Core.Actions;
using SystemLens.Core.Machine;

namespace SystemLens.Windows.Machine;

/// <summary>The entry "SystemLens" among the programs that start with the current account.</summary>
/// <param name="program">The program file of this copy.</param>
public sealed class OwnStartup(string program) : IOwnStartup
{
    public const string Name = "SystemLens";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly RegistryStartupApprovals _approvals = new();

    public string Command { get; } = AutoStartStepHandler.CommandFor(program);

    public OwnEntry? Read() => StartupReader.Find(StartupSource.UserRegistry, Name) is { } entry ? new OwnEntry(entry.Command, _approvals.Read(StartupSource.UserRegistry, Name)) : null;

    public void Write(OwnEntry? entry)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (entry is null)
        {
            key.DeleteValue(Name, throwOnMissingValue: false);
        }
        else
        {
            key.SetValue(Name, entry.Command, RegistryValueKind.String);
        }

        _approvals.Write(StartupSource.UserRegistry, Name, entry?.Approval);
    }
}
