using System.Management;
using System.Runtime.InteropServices;
using SystemLens.Core.Features;

namespace SystemLens.Windows.Repair;

/// <summary>The optional features of Windows. With administrator rights it asks the part that changes them, and otherwise a list that everybody may read.</summary>
public sealed class WindowsFeatures : IWindowsFeatures
{
    public bool HasAdminRights => Environment.IsPrivilegedProcess;

    public IReadOnlyDictionary<string, PartState>? Read(IReadOnlyCollection<string> parts)
    {
        try
        {
            return HasAdminRights ? Exactly(parts) : FromList();
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or InvalidOperationException or DllNotFoundException)
        {
            return null;
        }
    }

    public bool Switch(string part, bool on, IProgress<string> activity)
    {
        using var windows = new Dism();
        return windows.Switch(part, on, new Percent(on ? "Turning on" : "Turning off", activity));
    }

    private static Dictionary<string, PartState> Exactly(IReadOnlyCollection<string> parts)
    {
        using var windows = new Dism();
        return parts.ToDictionary(p => p, windows.Read, StringComparer.Ordinal);
    }

    internal static Dictionary<string, PartState> FromList()
    {
        var found = new Dictionary<string, PartState>(StringComparer.Ordinal);
        using var search = new ManagementObjectSearcher("SELECT Name, InstallState FROM Win32_OptionalFeature");
        using ManagementObjectCollection rows = search.Get();
        foreach (ManagementBaseObject row in rows)
        {
            using (row)
            {
                if (row["Name"] is string name)
                {
                    found[name] = row["InstallState"] is uint state ? state switch { 1 => PartState.On, 2 or 3 => PartState.Off, _ => PartState.Unknown } : PartState.Unknown;
                }
            }
        }

        return found.Count > 0 ? found : throw new InvalidOperationException("Windows gave an empty list.");
    }
}

/// <summary>Turns a number into the words under a running step, and says each one once.</summary>
internal sealed class Percent(string doing, IProgress<string> activity) : IProgress<int>
{
    private int _last = -1;

    public void Report(int value)
    {
        if (value != _last)
        {
            _last = value;
            activity.Report($"{doing}, {value} %");
        }
    }
}
