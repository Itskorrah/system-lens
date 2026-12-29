namespace SystemLens.Core.Apps;

public enum ListedState { CanInstall, NeedsAgreement, DoesNotFit, NotFound, OtherSource, NotRead, Installed }

/// <summary>One app from a list, compared with this PC and the catalogue.</summary>
/// <param name="Name">From this PC or the catalogue. For an app that neither knows, the ID in the list.</param>
/// <param name="Reason">Why it cannot be installed, or null.</param>
public sealed record ListedApp(string PackageId, string Name, ListedState State, string? Reason)
{
    public string? InstalledVersion { get; init; }
    public AppOffer? Offer { get; init; }
}

public readonly record struct LookedUp(int Done, int Total);

public static class AppListCheck
{
    private const int AtOnce = 4;

    /// <summary>Uses the internet. Reads details only for apps that are not here yet, and one that fails does not stop the others.</summary>
    public static IReadOnlyList<ListedApp> Compare(AppList list, IAppSource source, IProgress<LookedUp>? progress, CancellationToken cancellation, bool acceptsAgreements = false)
    {
        Dictionary<string, InstalledPackage> installed = source.Installed(cancellation)
            .Where(p => p.IsInCatalogue)
            .DistinctBy(p => p.PackageId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(p => p.PackageId, StringComparer.OrdinalIgnoreCase);
        var apps = new ListedApp[list.PackageIds.Count];
        int finished = 0;
        Parallel.For(0, apps.Length, new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = cancellation }, i =>
        {
            string id = list.PackageIds[i];
            apps[i] = installed.TryGetValue(id, out InstalledPackage? here)
                ? new ListedApp(here.PackageId, here.Name, ListedState.Installed, null) { InstalledVersion = here.Version }
                : Look(id, source, acceptsAgreements, cancellation);
            progress?.Report(new LookedUp(Interlocked.Increment(ref finished), apps.Length));
        });
        return
        [
            .. apps.Concat(list.FromElsewhere.Select(id => new ListedApp(id, id, ListedState.OtherSource, "The list takes it from another source, such as the Microsoft Store. SystemLens installs from the public WinGet catalogue only.")))
                .OrderBy(a => a.State switch { ListedState.CanInstall => 0, ListedState.Installed => 2, _ => 1 })
                .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
        ];
    }

    private static ListedApp Look(string id, IAppSource source, bool acceptsAgreements, CancellationToken cancellation)
    {
        try
        {
            AppOffer offer = source.Describe(id, cancellation);
            ListedState state = offer.NeedsAgreement && !acceptsAgreements ? ListedState.NeedsAgreement : offer.FitsThisPc ? ListedState.CanInstall : ListedState.DoesNotFit;
            return new ListedApp(offer.PackageId, offer.Name, state, offer.Obstacle(acceptsAgreements)) { Offer = offer };
        }
        catch (AppSourceException ex)
        {
            return new ListedApp(id, id, ex.IsNotFound ? ListedState.NotFound : ListedState.NotRead, ex.Message);
        }
    }
}
