using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using SystemLens.Core.Actions;
using SystemLens.Core.Machine;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace SystemLens.Windows.Machine;

public static class InstalledAppsReader
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string UninstallKey32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    public static IReadOnlyList<InstalledApp> Read()
    {
        var apps = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
        ReadUninstall(Registry.LocalMachine, UninstallKey, apps);
        ReadUninstall(Registry.LocalMachine, UninstallKey32, apps);
        ReadUninstall(Registry.CurrentUser, UninstallKey, apps);
        ReadStore(apps);
        return [.. apps.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static readonly TimeSpan FoldersStayFresh = TimeSpan.FromSeconds(10);
    private static Tuple<long, IReadOnlyList<AppFolder>>? _folders;

    /// <summary>
    /// Only where desktop apps are. Store apps live in folders that Windows protects itself. A plan asks once for each item
    /// and can have hundreds, so the answer is used again for a few seconds.
    /// </summary>
    public static IReadOnlyList<AppFolder> ReadFolders()
    {
        if (_folders is not { } known || Stopwatch.GetElapsedTime(known.Item1) > FoldersStayFresh)
        {
            _folders = known = Tuple.Create(Stopwatch.GetTimestamp(), FindFolders());
        }

        return known.Item2;
    }

    private static IReadOnlyList<AppFolder> FindFolders()
    {
        var apps = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
        ReadUninstall(Registry.LocalMachine, UninstallKey, apps);
        ReadUninstall(Registry.LocalMachine, UninstallKey32, apps);
        ReadUninstall(Registry.CurrentUser, UninstallKey, apps);
        return [.. apps.Values.Where(a => a.InstallLocation is not null).Select(a => new AppFolder(a.Name, a.InstallLocation!))];
    }

    private static void ReadUninstall(RegistryKey hive, string path, Dictionary<string, InstalledApp> apps)
    {
        using RegistryKey? root = hive.OpenSubKey(path);
        foreach (string id in root?.GetSubKeyNames() ?? [])
        {
            using RegistryKey? key = root!.OpenSubKey(id);
            if (key?.GetValue("DisplayName") is not string name || string.IsNullOrWhiteSpace(name) || key.GetValue("ParentKeyName") is not null)
            {
                continue; // Entries with a parent are updates to another entry.
            }

            string? version = key.GetValue("DisplayVersion") as string;
            var app = new InstalledApp(
                id,
                name.Trim(),
                (key.GetValue("Publisher") as string)?.Trim(),
                version,
                key.GetValue("EstimatedSize") is int kilobytes and > 0 ? kilobytes * 1024L : null,
                DateOnly.TryParseExact(key.GetValue("InstallDate") as string, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date) ? date : null,
                AppKind.Desktop,
                (key.GetValue("InstallLocation") as string)?.Trim('"', ' ') is { Length: > 0 } location ? location : null,
                key.GetValue("SystemComponent") is 1);

            // The same product can register in both the 32-bit and 64-bit views.
            apps.TryAdd(app.Name + "\n" + version, app);
        }
    }

    private static void ReadStore(Dictionary<string, InstalledApp> apps)
    {
        foreach (Package package in new PackageManager().FindPackagesForUser(string.Empty))
        {
            try
            {
                if (package.IsFramework || package.IsResourcePackage || package.IsBundle)
                {
                    continue;
                }

                PackageVersion v = package.Id.Version;
                string name = package.DisplayName;
                bool unnamed = string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase);
                apps.TryAdd(package.Id.FamilyName, new InstalledApp(
                    package.Id.FamilyName,
                    unnamed ? package.Id.Name : name,
                    package.PublisherDisplayName,
                    $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}",
                    null,
                    DateOnly.FromDateTime(package.InstalledDate.LocalDateTime),
                    AppKind.Store,
                    null,
                    unnamed || package.SignatureKind == PackageSignatureKind.System)
                {
                    InstalledAt = package.InstalledDate.ToUniversalTime(),
                });
            }
            catch (Exception ex) when (ex is COMException or IOException or ArgumentException)
            {
                // One damaged package must not hide the others.
            }
        }
    }
}
