using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace SystemLens.Windows.Machine;

public enum RightsAnswer { Started, Declined, Failed }

/// <summary>Whether SystemLens has administrator rights, and how it gets them: only by starting again through the question that Windows itself asks.</summary>
public interface IAdminRights
{
    bool Has { get; }

    /// <summary>This account is an administrator that runs without the rights. With any other account Windows would ask for somebody else's password, and SystemLens would then show and change what belongs to that account.</summary>
    bool CanGet { get; }

    /// <summary>Starts a second copy with the rights. It waits until this one has closed.</summary>
    RightsAnswer StartAgain();
}

public sealed partial class AdminRights : IAdminRights
{
    /// <summary>Followed by the number of the copy that is about to close.</summary>
    public const string Argument = "--after";
    private const int Cancelled = 1223;
    private const int ElevationType = 18;
    private const int Limited = 3;

    public bool Has => Environment.IsPrivilegedProcess;

    public bool CanGet { get; } = ReadElevation() == Limited;

    public RightsAnswer StartAgain()
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{Argument} {Environment.ProcessId}") { UseShellExecute = true, Verb = "runas", WorkingDirectory = AppContext.BaseDirectory });
            return RightsAnswer.Started;
        }
        catch (Win32Exception ex)
        {
            return ex.NativeErrorCode == Cancelled ? RightsAnswer.Declined : RightsAnswer.Failed;
        }
    }

    /// <summary>Waits for the copy that started this one, because two at once would share one history.</summary>
    public static void WaitForEarlier(IReadOnlyList<string> arguments)
    {
        for (int i = 0; i + 1 < arguments.Count; i++)
        {
            if (arguments[i] == Argument && int.TryParse(arguments[i + 1], System.Globalization.CultureInfo.InvariantCulture, out int id))
            {
                try
                {
                    using var earlier = Process.GetProcessById(id);
                    earlier.WaitForExit(TimeSpan.FromSeconds(30));
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
                {
                    // It has closed already.
                }
            }
        }
    }

    internal static int ReadElevation()
    {
        using WindowsIdentity current = WindowsIdentity.GetCurrent();
        return GetTokenInformation(current.AccessToken.DangerousGetHandle(), ElevationType, out int type, sizeof(int), out _) ? type : 0;
    }

    [LibraryImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(nint token, int what, out int value, int size, out int needed);
}
