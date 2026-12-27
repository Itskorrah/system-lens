using System.Diagnostics;
using Microsoft.Win32;
using SystemLens.Core.Machine;

namespace SystemLens.Windows.Machine;

/// <summary>Where Windows keeps the on/off record of startup entries. Behind an interface so tests never touch a real registry.</summary>
public interface IStartupApprovals
{
    byte[]? Read(StartupSource source, string name);

    /// <summary>Null removes the record, which is how Windows represents an entry nobody has switched.</summary>
    void Write(StartupSource source, string name, byte[]? value);

    bool EntryExists(StartupSource source, string name);
}

public sealed class RegistryStartupApprovals : IStartupApprovals
{
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public byte[]? Read(StartupSource source, string name)
    {
        using RegistryKey? key = Hive(source).OpenSubKey(KeyPath(source));
        return key?.GetValue(name) as byte[];
    }

    public void Write(StartupSource source, string name, byte[]? value)
    {
        using RegistryKey key = Hive(source).CreateSubKey(KeyPath(source), writable: true);
        if (value is null)
        {
            key.DeleteValue(name, throwOnMissingValue: false);
        }
        else
        {
            key.SetValue(name, value, RegistryValueKind.Binary);
        }
    }

    public bool EntryExists(StartupSource source, string name) => StartupReader.Exists(source, name);

    private static RegistryKey Hive(StartupSource source) =>
        source is StartupSource.UserRegistry or StartupSource.UserFolder ? Registry.CurrentUser : Registry.LocalMachine;

    private static string KeyPath(StartupSource source) => ApprovedKey + source switch
    {
        StartupSource.MachineRegistry32 => "Run32",
        StartupSource.UserFolder or StartupSource.MachineFolder => "StartupFolder",
        _ => "Run",
    };
}

public static class StartupReader
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunKey32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";

    public static IReadOnlyList<StartupEntry> Read(IStartupApprovals approvals)
    {
        var entries = new List<StartupEntry>();
        foreach (StartupSource source in new[] { StartupSource.UserRegistry, StartupSource.MachineRegistry, StartupSource.MachineRegistry32 })
        {
            using RegistryKey? key = OpenRun(source);
            foreach (string name in key?.GetValueNames() ?? [])
            {
                if (name.Length > 0 && key!.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string { Length: > 0 } command)
                {
                    string? path = CommandLine.ExecutablePath(command, File.Exists);
                    entries.Add(Describe(name, command, path, source, approvals));
                }
            }
        }

        foreach (StartupSource source in new[] { StartupSource.UserFolder, StartupSource.MachineFolder })
        {
            string folder = Folder(source);
            foreach (string file in Directory.Exists(folder) ? Directory.EnumerateFiles(folder) : [])
            {
                string name = Path.GetFileName(file);
                if (!name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                {
                    entries.Add(Describe(name, file, file, source, approvals));
                }
            }
        }

        return [.. entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    internal static bool Exists(StartupSource source, string name)
    {
        if (source is StartupSource.UserFolder or StartupSource.MachineFolder)
        {
            return Path.GetFileName(name) == name && File.Exists(Path.Combine(Folder(source), name));
        }

        using RegistryKey? key = OpenRun(source);
        return key?.GetValue(name) is not null;
    }

    private static StartupEntry Describe(string name, string command, string? path, StartupSource source, IStartupApprovals approvals)
    {
        // A bare name such as "app.exe" is looked up along PATH by Windows, so its absence here proves nothing.
        bool? exists = path is not null && Path.IsPathFullyQualified(path) ? File.Exists(path) : null;
        return new StartupEntry(name, command, path, exists == true ? Publisher(path!) : null, source, approvals.Read(source, name)) { TargetExists = exists };
    }

    private static string? Publisher(string path)
    {
        try
        {
            string? company = FileVersionInfo.GetVersionInfo(path).CompanyName?.Trim();
            return string.IsNullOrEmpty(company) ? null : company;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static RegistryKey? OpenRun(StartupSource source) => source switch
    {
        StartupSource.UserRegistry => Registry.CurrentUser.OpenSubKey(RunKey),
        StartupSource.MachineRegistry => Registry.LocalMachine.OpenSubKey(RunKey),
        _ => Registry.LocalMachine.OpenSubKey(RunKey32),
    };

    private static string Folder(StartupSource source) => Environment.GetFolderPath(
        source == StartupSource.UserFolder ? Environment.SpecialFolder.Startup : Environment.SpecialFolder.CommonStartup);
}
