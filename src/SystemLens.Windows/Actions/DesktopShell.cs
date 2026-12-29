using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace SystemLens.Windows.Actions;

/// <summary>
/// Asks the desktop of Windows to open something. The desktop runs without administrator rights, so what it opens has none
/// either, even when SystemLens does.
/// </summary>
public static class DesktopShell
{
    private const int Desktop = 8;
    private const int WithDispatch = 1;

    public static bool Open(string target, string arguments = "", bool isHidden = false) => Ask(shell => shell.ShellExecute(target, arguments, "", "open", isHidden ? 0 : 1));

    /// <summary>The window of Windows that asks what to run.</summary>
    public static bool AskWhatToRun() => Ask(shell => shell.FileRun());

    private static bool Ask(Action<dynamic> act)
    {
        try
        {
            if (Type.GetTypeFromProgID("Shell.Application") is not { } type || Activator.CreateInstance(type) is not { } own)
            {
                return false;
            }

            object nowhere = 0;
            object noRoot = 0;
            dynamic? desktop = ((dynamic)own).Windows().FindWindowSW(ref nowhere, ref noRoot, Desktop, out int _, WithDispatch);
            if (desktop is null)
            {
                return false; // Nobody shows a desktop.
            }

            act(desktop.Document.Application);
            return true;
        }
        catch (Exception ex) when (ex is COMException or RuntimeBinderException or InvalidCastException)
        {
            return false;
        }
    }
}
