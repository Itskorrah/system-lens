using System.Runtime.InteropServices;
using SystemLens.Core.Apps;
using Windows.ApplicationModel;
using Windows.Foundation;
using Windows.Management.Deployment;
using PackageStatus = Windows.ApplicationModel.PackageStatus;

namespace SystemLens.Windows.Apps;

/// <summary>
/// The packages of the current user, through the documented deployment API. Every call works without administrator rights,
/// which also means that it cannot see whether Windows would give an app to a new user. See docs/adr/0007.
/// </summary>
public sealed class StorePackages : IStorePackages
{
    private const int NotFound = unchecked((int)0x80073CF1);
    private const int Failed = unchecked((int)0x80073CF9);
    private const int PartOfWindows = unchecked((int)0x80073CFA);
    private const int InUse = unchecked((int)0x80073D02);
    private const int BlockedByPolicy = unchecked((int)0x80073D01);

    private const string StoreHint = Core.Actions.RemoveAppStep.StoreHint;

    /// <summary>Made when it is needed, so that a Windows without this part can still start SystemLens.</summary>
    private readonly Lazy<PackageManager> _manager = new(LazyThreadSafetyMode.PublicationOnly);
    private PackageManager Manager => _manager.Value;

    public IReadOnlyList<StorePackage> Read()
    {
        Package[] packages = [.. Manager.FindPackagesForUser(string.Empty)];
        ILookup<string, string> dependents = Dependents(packages, _ => true);
        return [.. packages.Select(p => Describe(p, dependents)).OfType<StorePackage>()];
    }

    public StorePackage? Find(string familyName) => Manager.FindPackagesForUser(string.Empty, familyName).FirstOrDefault() is { } package
        ? Describe(package, Dependents(Manager.FindPackagesForUser(string.Empty), f => string.Equals(f, familyName, StringComparison.OrdinalIgnoreCase)))
        : null;

    public StoreVersion? Installed(string familyName) => Manager.FindPackagesForUser(string.Empty, familyName).FirstOrDefault()?.Id is { } id
        ? new StoreVersion(id.FullName, Text(id.Version))
        : null;

    public void Remove(string fullName, IProgress<string> activity) =>
        Wait(Manager.RemovePackageAsync(fullName, RemovalOptions.None), "Removing", activity, Explain);

    public void PutBack(string familyName, IProgress<string> activity, bool closeFirst = false) =>
        Wait(Manager.RegisterPackageByFamilyNameAsync(familyName, [], closeFirst ? DeploymentOptions.ForceTargetApplicationShutdown : DeploymentOptions.None, null, []), "Setting up", activity,
            code => code switch
            {
                NotFound => "Windows kept no copy of this app. ",
                Failed => "Windows could not set the app up from its own copy. ", // Also the answer when the copy went missing.
                _ => Explain(code) + " ",
            } + StoreHint);

    private static void Wait(IAsyncOperationWithProgress<DeploymentResult, DeploymentProgress> operation, string doing, IProgress<string> activity, Func<int, string> explain)
    {
        activity.Report(doing);
        try
        {
            operation.AsTask(new Percent(doing, activity)).GetAwaiter().GetResult();
            GC.KeepAlive(operation); // The task does not hold on to it. Without it, the answer never arrives.
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException or ArgumentException or InvalidOperationException)
        {
            throw new AppSourceException(explain(ex.HResult), ex);
        }
    }

    private static string Explain(int code) => code switch
    {
        NotFound => "Windows no longer has this app for your account.",
        PartOfWindows => "Windows does not allow removing this app.",
        InUse => "Windows could not close the app or a part it uses. Close it and try again.",
        BlockedByPolicy => "A rule on this PC, such as one from an employer or school, prevents it.",
        _ => $"Windows reported an error (0x{code:X8}).",
    };

    /// <summary>For each wanted family, the names of the apps that say they need it. This is the slow part, a few milliseconds for each package.</summary>
    private static ILookup<string, string> Dependents(IEnumerable<Package> packages, Func<string, bool> isWanted)
    {
        var pairs = new List<(string Family, string Name)>();
        foreach (Package package in packages)
        {
            try
            {
                if (!package.IsFramework && !package.IsResourcePackage)
                {
                    // An app also names its own language and scale packages, which belong to the same family.
                    string own = package.Id.FamilyName;
                    pairs.AddRange(package.Dependencies.Select(d => d.Id.FamilyName).Where(f => f != own && isWanted(f)).Select(f => (f, NameOf(package))));
                }
            }
            catch (Exception ex) when (IsUnreadable(ex))
            {
                // A damaged package cannot say what it needs. Windows checks this again itself.
            }
        }

        return pairs.Distinct().ToLookup(p => p.Family, p => p.Name, StringComparer.OrdinalIgnoreCase);
    }

    private static StorePackage? Describe(Package package, ILookup<string, string> dependents)
    {
        PackageId id;
        try
        {
            id = package.Id;
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            return null;
        }

        var described = new StorePackage(id.FamilyName, id.FullName, id.Name, null, Text(id.Version), StorePackageKind.App);
        try
        {
            return described with
            {
                Name = NameOf(package),
                Publisher = string.IsNullOrWhiteSpace(package.PublisherDisplayName) ? null : package.PublisherDisplayName,
                Kind = package.IsFramework || package.IsResourcePackage || package.IsBundle || package.IsOptional ? StorePackageKind.SharedPart
                    : package.SignatureKind == PackageSignatureKind.System ? StorePackageKind.WindowsPart
                    : StorePackageKind.App,
                NeededBy = [.. dependents[id.FamilyName].Order(StringComparer.CurrentCultureIgnoreCase)],
                Problem = package.IsDevelopmentMode ? "A developer set it up on this PC from a folder, so it could not be put back."
                    : ProblemOf(package.Status),
            };
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            return described with { Problem = "Windows could not say what state it is in." };
        }
    }

    /// <summary>
    /// Looks at the named states only. On a new PC, VerifyIsOK also says no for nearly every app without giving a reason,
    /// although those apps can be removed and put back.
    /// </summary>
    private static string? ProblemOf(PackageStatus status) =>
        status.DeploymentInProgress || status.Servicing || status.IsPartiallyStaged ? "Windows is installing or updating it. Try again later."
        : status.Modified || status.Tampered || status.NeedsRemediation || status.DependencyIssue || status.LicenseIssue || status.Disabled
            || status.NotAvailable || status.PackageOffline || status.DataOffline ? "Windows reports a problem with it, so it might not come back."
        : null;

    private static string Text(PackageVersion v) => $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";

    private static string NameOf(Package package)
    {
        string name = package.DisplayName;
        return string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase) ? package.Id.Name : name;
    }

    private static bool IsUnreadable(Exception ex) => ex is COMException or IOException or ArgumentException or UnauthorizedAccessException;

    private sealed class Percent(string doing, IProgress<string> activity) : IProgress<DeploymentProgress>
    {
        public void Report(DeploymentProgress value) => activity.Report(value.percentage is > 0 and < 100 ? $"{doing}, {value.percentage}%" : doing);
    }
}
