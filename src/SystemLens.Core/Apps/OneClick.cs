using SystemLens.Core.Actions;

namespace SystemLens.Core.Apps;

/// <summary>What the user allowed for installing and updating apps. Both are off as delivered. See ADR 24.</summary>
/// <param name="StartsAtOnce">Installations and updates start right after the click, without the review.</param>
/// <param name="AcceptsAgreements">SystemLens may accept the agreements that publishers ask for.</param>
public sealed record AppChoices(bool StartsAtOnce, bool AcceptsAgreements)
{
    public const string AtOnceSetting = "apps.at-once";
    public const string AgreementsSetting = "apps.accept-agreements";

    public static AppChoices Read(Func<string, string?> setting) => new(setting(AtOnceSetting) == "on", setting(AgreementsSetting) == "on");

    /// <summary>Only installing and updating may start without a review. Everything else keeps its confirmation, whatever is switched on.</summary>
    public bool MayStart(ActionPlan plan) => StartsAtOnce && plan.Steps.Count > 0 && plan.Steps.All(s => s is InstallStep or UpdateStep);
}

/// <summary>Terms that a publisher wants accepted before its app is installed, as the WinGet catalogue has them.</summary>
public sealed record PublisherAgreement(string Label, string Text, string Url)
{
    private const int MostText = 4000;

    /// <summary>The same from every reading, and short enough for the record.</summary>
    public static PublisherAgreement From(string? label, string? text, string? url) =>
        new(label?.Trim() ?? "", text is { Length: > MostText } ? text[..MostText] : text?.Trim() ?? "", url?.Trim() ?? "");

    public override string ToString() => (Label.Length > 0 ? Label : "Agreement") + (Url.Length > 0 ? " (" + Url + ")" : "");
}
