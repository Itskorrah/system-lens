using SystemLens.Core.Actions;

namespace SystemLens.Core.Apps;

/// <summary>A trusted place that knows apps and their versions. Everything except <see cref="InstalledVersion"/> may use the internet.</summary>
public interface IAppSource
{
    UpdateCheck Check(CancellationToken cancellation);

    /// <summary>Everything installed on this PC, with the catalogue's own ID for each app that it knows.</summary>
    IReadOnlyList<InstalledPackage> Installed(CancellationToken cancellation);

    /// <summary>Looks for apps by name, publisher or purpose, best match first.</summary>
    AppSearch Find(string words, CancellationToken cancellation);

    /// <summary>What the publisher says about the version that would be installed on this PC.</summary>
    AppOffer Describe(string packageId, CancellationToken cancellation);

    /// <summary>Null when the app is not installed.</summary>
    string? InstalledVersion(string packageId);

    /// <summary>
    /// Replaces an installed app with exactly this version and returns a note for the user, or null.
    /// Throws <see cref="OperationCanceledException"/> only while nothing has been changed, which means during the download.
    /// </summary>
    /// <param name="agreed">The agreements that the user allowed SystemLens to accept. If the publisher asks for others, nothing is installed.</param>
    string? Update(string packageId, string version, IReadOnlyList<PublisherAgreement> agreed, IProgress<string> activity, CancellationToken cancellation);

    /// <summary>Installs exactly this version of an app that is not there yet. Otherwise the same as <see cref="Update"/>.</summary>
    string? Install(string packageId, string version, IReadOnlyList<PublisherAgreement> agreed, IProgress<string> activity, CancellationToken cancellation);
}

/// <param name="PackageId">For an app that the catalogue does not know, an ID that only means something on this PC.</param>
public sealed record InstalledPackage(string PackageId, string Name, string Version, bool IsInCatalogue);

/// <summary>An expected failure whose message can be shown as it is.</summary>
public sealed class AppSourceException : InvalidOperationException
{
    public AppSourceException() { }
    public AppSourceException(string message) : base(message) { }
    public AppSourceException(string message, Exception inner) : base(message, inner) { }

    /// <summary>The source answered, and it does not have this app.</summary>
    public bool IsNotFound { get; init; }
}

internal static class AppState
{
    public const string Missing = "missing";

    public static StepState Observe(this IAppSource source, string packageId) => source.InstalledVersion(packageId) is { } version
        ? new StepState(version, version)
        : new StepState(Missing, "Not installed");
}
