using System.Runtime.InteropServices;
using Microsoft.Management.Deployment;
using SystemLens.Core.Apps;
using Windows.Foundation;

namespace SystemLens.Windows.Apps;

/// <summary>
/// Windows Package Manager through its own programming interface, limited to Microsoft's community catalogue.
/// No command line is involved, and WinGet checks every download against the hash in the catalogue.
/// </summary>
public sealed class WinGetSource(TimeProvider? time = null) : IAppUpdateSource
{
    private const int ClassNotRegistered = unchecked((int)0x80040154);
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public UpdateCheck Check(CancellationToken cancellation) => Guard(() =>
    {
        IReadOnlyList<MatchResult> matches = Search(new PackageManager(), null);
        cancellation.ThrowIfCancellationRequested();

        // Lists from WinGet live in another process and support indexing but not foreach.
        var packages = new CatalogPackage[matches.Count];
        for (int i = 0; i < packages.Length; i++)
        {
            packages[i] = matches[i].CatalogPackage;
        }

        var updates = new AppUpdate?[packages.Length];
        int known = 0;
        Parallel.For(0, packages.Length, new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = cancellation }, i =>
        {
            if (packages[i].AvailableVersions.Count > 0)
            {
                Interlocked.Increment(ref known);
                updates[i] = packages[i].IsUpdateAvailable ? Describe(packages[i]) : null;
            }
        });
        return new UpdateCheck([.. updates.OfType<AppUpdate>().OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase)], known, packages.Length, _time.GetUtcNow());
    });

    public string? InstalledVersion(string packageId) => Guard(() => Find(new PackageManager(), packageId)?.InstalledVersion?.Version);

    public string? Install(string packageId, string version, IProgress<string> activity, CancellationToken cancellation) => Guard(() =>
    {
        var manager = new PackageManager();
        activity.Report("Preparing");
        CatalogPackage package = Find(manager, packageId) ?? throw new AppUpdateException("It is no longer installed.");
        var options = new InstallOptions
        {
            PackageVersionId = VersionOf(package, version) ?? throw new AppUpdateException($"WinGet no longer offers version {version}. Check for updates again."),
            AcceptPackageAgreements = false,
        };

        cancellation.ThrowIfCancellationRequested();
        bool installing = false;
        IAsyncOperationWithProgress<InstallResult, InstallProgress> operation = manager.UpgradePackageAsync(package, options);
        operation.Progress = (_, progress) =>
        {
            if (progress.State >= PackageInstallProgressState.Installing)
            {
                Volatile.Write(ref installing, true);
            }

            activity.Report(Text(progress));
        };

        // Stopping an installer halfway can break the app, so stopping only applies to the download.
        using CancellationTokenRegistration stop = cancellation.Register(() =>
        {
            if (!Volatile.Read(ref installing))
            {
                operation.Cancel();
            }
        });

        InstallResult result;
        try
        {
            result = operation.AsTask(CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (Volatile.Read(ref installing))
        {
            throw new AppUpdateException("It was stopped while the installer was running. Open the app to see whether it still works.");
        }

        return result.Status == InstallResultStatus.Ok
            ? result.RebootRequired ? "Restart Windows to finish this update." : null
            : throw new AppUpdateException(Explain(result));
    });

    private static AppUpdate Describe(CatalogPackage package)
    {
        PackageVersionInfo version = package.DefaultInstallVersion;
        CatalogPackageMetadata? details = Optional(version.GetCatalogPackageMetadata);
        PackageInstallerInfo? installer = Optional(() => version.GetApplicableInstaller(new InstallOptions()));
        return new AppUpdate(package.Id, package.Name, version.Publisher, package.InstalledVersion.Version, version.Version)
        {
            // When WinGet cannot say, assume the installer asks.
            AsksForAdmin = installer is null || installer.Scope == PackageInstallerScope.System || installer.ElevationRequirement != ElevationRequirement.Unknown,
            NeedsAgreement = details?.Agreements.Count > 0,
            License = NullIfEmpty(details?.License),
            ReleaseNotesUrl = NullIfEmpty(details?.ReleaseNotesUrl),
        };
    }

    private static CatalogPackage? Find(PackageManager manager, string packageId)
    {
        IReadOnlyList<MatchResult> matches = Search(manager, packageId);
        return matches.Count > 0 ? matches[0].CatalogPackage : null;
    }

    /// <summary>Installed apps, each connected to its catalogue entry when there is one.</summary>
    private static IReadOnlyList<MatchResult> Search(PackageManager manager, string? packageId)
    {
        var both = new CreateCompositePackageCatalogOptions { CompositeSearchBehavior = CompositeSearchBehavior.LocalCatalogs };
        both.Catalogs.Add(manager.GetPredefinedPackageCatalog(PredefinedPackageCatalog.OpenWindowsCatalog));
        ConnectResult connection = manager.CreateCompositePackageCatalog(both).Connect();
        if (connection.Status != ConnectResultStatus.Ok)
        {
            throw new AppUpdateException("WinGet could not open its catalogue. Check the internet connection and try again.");
        }

        var options = new FindPackagesOptions();
        if (packageId is not null)
        {
            options.Filters.Add(new PackageMatchFilter { Field = PackageMatchField.Id, Option = PackageFieldMatchOption.EqualsCaseInsensitive, Value = packageId });
        }

        FindPackagesResult found = connection.PackageCatalog.FindPackages(options);
        return found.Status == FindPackagesResultStatus.Ok
            ? found.Matches
            : throw new AppUpdateException($"WinGet could not list the installed apps ({found.Status}).");
    }

    private static PackageVersionId? VersionOf(CatalogPackage package, string version)
    {
        IReadOnlyList<PackageVersionId> versions = package.AvailableVersions;
        for (int i = 0; i < versions.Count; i++)
        {
            if (versions[i].Version == version)
            {
                return versions[i];
            }
        }

        return null;
    }

    private static string Text(InstallProgress progress) => progress.State switch
    {
        PackageInstallProgressState.Queued => "Waiting for another installation",
        PackageInstallProgressState.Downloading when progress.BytesRequired > 0 =>
            $"Downloading, {Core.Formatting.Format.Bytes((long)progress.BytesDownloaded)} of {Core.Formatting.Format.Bytes((long)progress.BytesRequired)}",
        PackageInstallProgressState.Downloading => "Downloading",
        PackageInstallProgressState.Installing => "Installing",
        _ => "Finishing",
    };

    private static string Explain(InstallResult result) => result.Status switch
    {
        InstallResultStatus.DownloadError => "The download failed. Check the internet connection and try again.",
        InstallResultStatus.InstallError => $"The installer stopped with code {result.InstallerErrorCode}. The app may be open, or the request for administrator approval may have been declined.",
        InstallResultStatus.BlockedByPolicy => "A policy on this PC does not allow it.",
        InstallResultStatus.PackageAgreementsNotAccepted => "Its publisher wants you to accept an agreement first. Update it from the app itself.",
        InstallResultStatus.NoApplicableInstallers or InstallResultStatus.NoApplicableUpgrade => "WinGet has no installer of this version for this PC.",
        _ => $"WinGet stopped ({result.Status}).",
    };

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    /// <summary>For details that older versions of WinGet do not offer.</summary>
    private static T? Optional<T>(Func<T> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or NotImplementedException)
        {
            return null;
        }
    }

    private static T Guard<T>(Func<T> work)
    {
        try
        {
            return work();
        }
        catch (Exception ex) when (Unwrap(ex) is COMException { HResult: ClassNotRegistered } or TypeInitializationException or FileNotFoundException or DllNotFoundException)
        {
            throw new AppUpdateException("Windows Package Manager is not available on this PC. It comes with App Installer from the Microsoft Store.", ex);
        }
        catch (Exception ex) when (Unwrap(ex) is COMException or InvalidCastException)
        {
            throw new AppUpdateException("WinGet reported a problem: " + Unwrap(ex).Message.Trim(), ex);
        }
    }

    private static Exception Unwrap(Exception ex) => ex is AggregateException { InnerException: { } inner } ? inner : ex;
}
