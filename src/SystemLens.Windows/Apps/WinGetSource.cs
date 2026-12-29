using System.Runtime.InteropServices;
using Microsoft.Management.Deployment;
using SystemLens.Core.Apps;
using Windows.Foundation;

namespace SystemLens.Windows.Apps;

/// <summary>
/// Windows Package Manager through its own programming interface, limited to Microsoft's community catalogue.
/// No command line is involved, and WinGet checks every download against the hash in the catalogue.
/// </summary>
public sealed class WinGetSource(TimeProvider? time = null) : IAppSource
{
    private const int ClassNotRegistered = unchecked((int)0x80040154);
    private const int MostResults = 300;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public UpdateCheck Check(CancellationToken cancellation) => Guard(() =>
    {
        CatalogPackage[] packages = Packages(Query(Connect(new PackageManager(), CompositeSearchBehavior.LocalCatalogs), new FindPackagesOptions()));
        cancellation.ThrowIfCancellationRequested();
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

    public IReadOnlyList<InstalledPackage> Installed(CancellationToken cancellation) => Guard(() =>
    {
        CatalogPackage[] packages = Packages(Query(Connect(new PackageManager(), CompositeSearchBehavior.LocalCatalogs), new FindPackagesOptions()));
        cancellation.ThrowIfCancellationRequested();
        var installed = new InstalledPackage[packages.Length];
        Parallel.For(0, packages.Length, new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = cancellation }, i =>
            installed[i] = new InstalledPackage(packages[i].Id, packages[i].Name, packages[i].InstalledVersion?.Version ?? "", packages[i].AvailableVersions.Count > 0));
        return installed;
    });

    public AppSearch Find(string words, CancellationToken cancellation) => Guard(() =>
    {
        var options = new FindPackagesOptions { ResultLimit = MostResults };
        options.Selectors.Add(new PackageMatchFilter { Field = PackageMatchField.CatalogDefault, Option = PackageFieldMatchOption.ContainsCaseInsensitive, Value = words });
        var manager = new PackageManager();
        FindPackagesResult found = Query(Connect(manager, CompositeSearchBehavior.RemotePackagesFromRemoteCatalogs), options);
        cancellation.ThrowIfCancellationRequested();

        // The index holds names only. Asking a match for its version or publisher downloads a file, which took
        // 40 seconds for 300 matches. What is installed comes from the list on this PC instead.
        var installed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (CatalogPackage package in Packages(Query(Connect(manager, CompositeSearchBehavior.LocalCatalogs), new FindPackagesOptions())))
        {
            installed[package.Id] = package.InstalledVersion?.Version ?? "Yes";
        }

        cancellation.ThrowIfCancellationRequested();
        IReadOnlyList<MatchResult> matches = found.Matches;
        var apps = new FoundApp[matches.Count];
        for (int i = 0; i < apps.Length; i++)
        {
            CatalogPackage package = matches[i].CatalogPackage;
            apps[i] = new FoundApp(package.Id, package.Name, installed.GetValueOrDefault(package.Id))
            {
                IsKnownAsTyped = matches[i].MatchCriteria is { Field: PackageMatchField.Moniker, Option: PackageFieldMatchOption.Equals or PackageFieldMatchOption.EqualsCaseInsensitive },
            };
        }

        return new AppSearch(AppSearch.Rank(words, apps), found.WasLimitExceeded);
    });

    public AppOffer Describe(string packageId, CancellationToken cancellation) => Guard(() =>
    {
        CatalogPackage package = InCatalogue(new PackageManager(), packageId);
        cancellation.ThrowIfCancellationRequested();
        PackageVersionInfo version = package.DefaultInstallVersion;
        CatalogPackageMetadata? details = Optional(version.GetCatalogPackageMetadata);
        return new AppOffer(package.Id, package.Name, version.Publisher, version.Version)
        {
            Description = NullIfEmpty(details?.ShortDescription) ?? NullIfEmpty(details?.Description),
            License = NullIfEmpty(details?.License),
            HomePage = NullIfEmpty(details?.PackageUrl) ?? NullIfEmpty(details?.PublisherUrl),
            AsksForAdmin = AsksForAdmin(version),
            Agreements = Agreements(details),
            FitsThisPc = version.HasApplicableInstaller(new InstallOptions()),
        };
    });

    public string? InstalledVersion(string packageId) => Guard(() => Installed(new PackageManager(), packageId)?.InstalledVersion?.Version);

    public string? Update(string packageId, string version, IReadOnlyList<PublisherAgreement> agreed, IProgress<string> activity, CancellationToken cancellation) => Guard(() =>
    {
        var manager = new PackageManager();
        activity.Report("Preparing");
        CatalogPackage package = Installed(manager, packageId) ?? throw new AppSourceException("It is no longer installed.");
        return Run(manager.UpgradePackageAsync, package, version, agreed, activity, cancellation);
    });

    public string? Install(string packageId, string version, IReadOnlyList<PublisherAgreement> agreed, IProgress<string> activity, CancellationToken cancellation) => Guard(() =>
    {
        var manager = new PackageManager();
        activity.Report("Preparing");
        return Run(manager.InstallPackageAsync, InCatalogue(manager, packageId), version, agreed, activity, cancellation);
    });

    private static string? Run(Func<CatalogPackage, InstallOptions, IAsyncOperationWithProgress<InstallResult, InstallProgress>> start, CatalogPackage package, string version, IReadOnlyList<PublisherAgreement> agreed, IProgress<string> activity, CancellationToken cancellation)
    {
        PackageVersionId wanted = VersionOf(package, version) ?? throw new AppSourceException($"WinGet no longer offers version {version}. Look again to see the current one.");
        if (agreed.Count > 0 && !Agreements(Optional(package.GetPackageVersionInfo(wanted).GetCatalogPackageMetadata)).SequenceEqual(agreed))
        {
            throw new AppSourceException("Its publisher changed the agreement since you started. Nothing was installed. Look again to see the new one.");
        }

        var options = new InstallOptions { PackageVersionId = wanted, AcceptPackageAgreements = agreed.Count > 0 };

        cancellation.ThrowIfCancellationRequested();
        bool installing = false;
        IAsyncOperationWithProgress<InstallResult, InstallProgress> operation = start(package, options);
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
            GC.KeepAlive(operation); // The task does not hold on to it. Without it, the answer might never arrive.
        }
        catch (OperationCanceledException) when (Volatile.Read(ref installing))
        {
            throw new AppSourceException("It was stopped while the installer was running. Open the app to see whether it still works.");
        }

        return result.Status == InstallResultStatus.Ok
            ? result.RebootRequired ? "Restart Windows to finish." : null
            : throw new AppSourceException(Explain(result));
    }

    /// <summary>Looks only at what is installed, so it needs no internet.</summary>
    /// <param name="isGone">Some uninstallers report a problem although they did their work.</param>
    internal static string? Uninstall(string entry, Func<bool> isGone, IProgress<string> activity, CancellationToken cancellation) => Guard(() =>
    {
        activity.Report("Preparing");
        var manager = new PackageManager();
        CatalogPackage package = Array.Find(OnThisPc(manager), p => IsEntry(p.Id, entry))
            ?? throw new AppSourceException("WinGet does not find this app. Uninstall it in Windows Settings.");
        cancellation.ThrowIfCancellationRequested();
        activity.Report("Uninstalling. If its uninstaller opens a window, answer it there");
        IAsyncOperationWithProgress<UninstallResult, UninstallProgress> operation = manager.UninstallPackageAsync(package, new UninstallOptions { PackageUninstallMode = PackageUninstallMode.Default });
        Task<UninstallResult> work = operation.AsTask(CancellationToken.None);
        try
        {
            work.Wait(cancellation);
        }
        catch (OperationCanceledException) when (!work.IsCompleted)
        {
            return null; // The uninstaller goes on by itself. Whoever asked looks at what is there now.
        }

        GC.KeepAlive(operation); // The task does not hold on to it. Without it, the answer might never arrive.
        UninstallResult result = work.Result;
        return result.Status == UninstallResultStatus.Ok || isGone()
            ? result.RebootRequired ? "Restart Windows to finish." : null
            : throw new AppSourceException(Explain(result));
    });

    /// <summary>Which of these entries WinGet finds as well. Read-only and without the internet.</summary>
    public static IReadOnlyList<string> Knows(IEnumerable<string> entries) => Guard(() =>
    {
        string[] ids = [.. OnThisPc(new PackageManager()).Select(p => p.Id)];
        return (IReadOnlyList<string>)[.. entries.Where(e => ids.Any(id => IsEntry(id, e)))];
    });

    /// <summary>Fails with the reason if WinGet cannot say what is on this PC. Read-only and without the internet.</summary>
    public static void Ask() => Guard(() => OnThisPc(new PackageManager()));

    private static CatalogPackage[] OnThisPc(PackageManager manager) =>
        manager.GetLocalPackageCatalog(LocalPackageCatalog.InstalledPackages).Connect() is { Status: ConnectResultStatus.Ok } connection
            ? Packages(Query(connection.PackageCatalog, new FindPackagesOptions()))
            : throw new AppSourceException("WinGet could not read the installed apps. Try again in a moment.");

    /// <summary>WinGet writes the same entry as ARP, Machine or User, the kind of processor, and the name of the key.</summary>
    internal static bool IsEntry(string packageId, string entry) =>
        packageId.Split('\\') is ["ARP", var scope, var processor, var id]
        && entry.Split('\\') is [var place, var key]
        && id.Equals(key, StringComparison.OrdinalIgnoreCase)
        && scope.Equals(place == "user" ? "User" : "Machine", StringComparison.OrdinalIgnoreCase)
        && (place == "user" || processor.Equals("X86", StringComparison.OrdinalIgnoreCase) == (place == "machine32"));

    private static string Explain(UninstallResult result) => result.Status switch
    {
        UninstallResultStatus.UninstallError => $"Its uninstaller stopped with code {result.UninstallerErrorCode}. The app may be open, or the uninstaller or the request for administrator approval may have been cancelled.",
        UninstallResultStatus.BlockedByPolicy => "A policy on this PC does not allow it.",
        _ => $"WinGet stopped ({result.Status}).",
    };

    private static AppUpdate Describe(CatalogPackage package)
    {
        PackageVersionInfo version = package.DefaultInstallVersion;
        CatalogPackageMetadata? details = Optional(version.GetCatalogPackageMetadata);
        return new AppUpdate(package.Id, package.Name, version.Publisher, package.InstalledVersion.Version, version.Version)
        {
            AsksForAdmin = AsksForAdmin(version),
            Agreements = Agreements(details),
            License = NullIfEmpty(details?.License),
            ReleaseNotesUrl = NullIfEmpty(details?.ReleaseNotesUrl),
        };
    }

    private static PublisherAgreement[] Agreements(CatalogPackageMetadata? details)
    {
        IReadOnlyList<PackageAgreement>? theirs = details?.Agreements;
        var agreements = new PublisherAgreement[theirs?.Count ?? 0];
        for (int i = 0; i < agreements.Length; i++)
        {
            agreements[i] = PublisherAgreement.From(theirs![i].Label, theirs[i].Text, theirs[i].Url);
        }

        return agreements;
    }

    /// <summary>Which of these IDs the catalogue no longer has. Uses the internet and changes nothing.</summary>
    public static IReadOnlyList<string> Missing(IEnumerable<string> packageIds) => Guard(() =>
    {
        PackageCatalog catalogue = Connect(new PackageManager(), CompositeSearchBehavior.RemotePackagesFromRemoteCatalogs);
        return (IReadOnlyList<string>)[.. packageIds.Where(id =>
        {
            var options = new FindPackagesOptions();
            options.Filters.Add(new PackageMatchFilter { Field = PackageMatchField.Id, Option = PackageFieldMatchOption.Equals, Value = id });
            return Packages(Query(catalogue, options)).Length == 0;
        })];
    });

    private static bool AsksForAdmin(PackageVersionInfo version) =>
        Optional(() => version.GetApplicableInstaller(new InstallOptions())) is not { } installer
        || AsksForAdmin(installer.Scope, installer.ElevationRequirement, installer.NestedInstallerType == PackageInstallerType.Unknown ? installer.InstallerType : installer.NestedInstallerType);

    /// <summary>When the catalogue does not say, assume the installer asks, unless it is a kind that only copies files for this user.</summary>
    internal static bool AsksForAdmin(PackageInstallerScope scope, ElevationRequirement elevation, PackageInstallerType type) => elevation switch
    {
        ElevationRequirement.ElevationRequired or ElevationRequirement.ElevatesSelf => true,
        ElevationRequirement.ElevationProhibited => false,
        _ => scope == PackageInstallerScope.System || (scope == PackageInstallerScope.Unknown && type is not (PackageInstallerType.Portable or PackageInstallerType.Msix)),
    };

    private static CatalogPackage? Installed(PackageManager manager, string packageId) => ById(manager, CompositeSearchBehavior.LocalCatalogs, packageId);

    private static CatalogPackage InCatalogue(PackageManager manager, string packageId) =>
        ById(manager, CompositeSearchBehavior.RemotePackagesFromRemoteCatalogs, packageId) ?? throw new AppSourceException("It is not in the WinGet catalogue.") { IsNotFound = true };

    private static CatalogPackage? ById(PackageManager manager, CompositeSearchBehavior where, string packageId)
    {
        var options = new FindPackagesOptions();
        options.Filters.Add(new PackageMatchFilter { Field = PackageMatchField.Id, Option = PackageFieldMatchOption.EqualsCaseInsensitive, Value = packageId });
        return Packages(Query(Connect(manager, where), options)) is [var package, ..] ? package : null;
    }

    /// <summary>Installed apps and the catalogue together, so each side knows about the other. <paramref name="where"/> says which side is searched.</summary>
    private static PackageCatalog Connect(PackageManager manager, CompositeSearchBehavior where)
    {
        var both = new CreateCompositePackageCatalogOptions { CompositeSearchBehavior = where };
        both.Catalogs.Add(manager.GetPredefinedPackageCatalog(PredefinedPackageCatalog.OpenWindowsCatalog));
        ConnectResult connection = manager.CreateCompositePackageCatalog(both).Connect();
        return connection.Status == ConnectResultStatus.Ok
            ? connection.PackageCatalog
            : throw new AppSourceException("WinGet could not open its catalogue. Check the internet connection and try again.");
    }

    private static FindPackagesResult Query(PackageCatalog catalogue, FindPackagesOptions options) =>
        catalogue.FindPackages(options) is { Status: FindPackagesResultStatus.Ok } found
            ? found
            : throw new AppSourceException("WinGet could not search its catalogue. Try again in a moment.");

    /// <summary>Lists from WinGet live in another process and support indexing but not foreach.</summary>
    private static CatalogPackage[] Packages(FindPackagesResult found)
    {
        IReadOnlyList<MatchResult> matches = found.Matches;
        var packages = new CatalogPackage[matches.Count];
        for (int i = 0; i < packages.Length; i++)
        {
            packages[i] = matches[i].CatalogPackage;
        }

        return packages;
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
        InstallResultStatus.PackageAgreementsNotAccepted => "Its publisher wants you to accept an agreement first, and you have not let SystemLens do that for you.",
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
            throw new AppSourceException("Windows Package Manager is not available on this PC. It comes with App Installer from the Microsoft Store.", ex);
        }
        catch (Exception ex) when (Unwrap(ex) is not (AppSourceException or OperationCanceledException or OutOfMemoryException))
        {
            // .NET turns some of the codes into exceptions of its own, such as "access denied". All of them come from WinGet here.
            throw new AppSourceException(Reported(Unwrap(ex)), ex);
        }
    }

    /// <summary>Always with the code, because Windows has no text for many of them.</summary>
    internal static string Reported(Exception ex)
    {
        string text = ex.Message.Trim();
        string code = $"0x{ex.HResult:X8}";
        return "WinGet reported a problem" + (text.Length == 0 ? $" without a description ({code}). Try again in a moment."
            : text.Contains(code, StringComparison.OrdinalIgnoreCase) ? ": " + text
            : $" ({code}): " + text);
    }

    private static Exception Unwrap(Exception ex) => ex is AggregateException { InnerException: { } inner } ? inner : ex;
}
