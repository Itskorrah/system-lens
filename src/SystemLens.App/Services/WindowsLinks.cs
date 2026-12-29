using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace SystemLens.App.Services;

/// <summary>Opens other parts of Windows. Only known kinds of address are accepted.</summary>
internal static class WindowsLinks
{
    public static bool OpenSettings(string uri) =>
        uri.StartsWith("ms-settings:", StringComparison.Ordinal) && uri.All(c => char.IsAsciiLetterOrDigit(c) || c is ':' or '-') && Start(new ProcessStartInfo(uri) { UseShellExecute = true });

    public static bool OpenWeb(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? address) && address.Scheme == Uri.UriSchemeHttps && Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });

    /// <summary>Opens the address that leads to the sign-in page of a network. It is not encrypted, because such networks answer only then.</summary>
    public static bool OpenSignIn() => Start(new ProcessStartInfo(Core.Connection.ConnectionCheck.SignInAddress) { UseShellExecute = true });

    /// <summary>Opens the page of one app in the Microsoft Store.</summary>
    public static bool OpenStore(string storeId) =>
        Core.Apps.KnownApp.IsStoreId(storeId) && Start(new ProcessStartInfo("ms-windows-store://pdp/?ProductId=" + storeId) { UseShellExecute = true });

    public static bool ShowInExplorer(string path) =>
        !path.Contains('"', StringComparison.Ordinal) && Path.Exists(path) && Start(new ProcessStartInfo(Explorer, "/select,\"" + path + "\""));

    public static bool OpenRecycleBin() => Start(new ProcessStartInfo(Explorer, "shell:RecycleBinFolder"));

    /// <summary>The list of services that Windows itself has.</summary>
    public static bool OpenServices() => Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "services.msc")) { UseShellExecute = true });

    private static string Explorer => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    private static bool Start(ProcessStartInfo info)
    {
        if (Environment.IsPrivilegedProcess)
        {
            // What SystemLens starts by itself would get its administrator rights.
            return Windows.Actions.DesktopShell.Open(info.FileName, info.Arguments);
        }

        try
        {
            using Process? process = Process.Start(info);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            return false;
        }
    }
}
