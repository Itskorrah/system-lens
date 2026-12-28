using System.Text.Json;
using SystemLens.Core.History;

namespace SystemLens.Core.Diagnostics;

/// <summary>
/// The findings the user chose not to see. One comes back when something newer happens, when it gets more
/// serious, or when it is about something else. Nothing about the PC changes.
/// </summary>
public sealed class HiddenFindings(HistoryStore history)
{
    private const string Setting = "findings.hidden";

    /// <summary>The time Windows started is worked out from how long it has run, so it can move by this much.</summary>
    private const long Slack = 60;

    public bool Hides(Finding finding) => Read().TryGetValue(Key(finding), out long seen) && Stamp(finding) <= seen + (finding.TimeIsEstimated ? Slack : 0);

    public void Hide(Finding finding)
    {
        Dictionary<string, long> hidden = Read();
        hidden[Key(finding)] = Stamp(finding);
        Write(hidden);
    }

    public void Show(Finding finding)
    {
        Dictionary<string, long> hidden = Read();
        if (hidden.Remove(Key(finding)))
        {
            Write(hidden);
        }
    }

    private static string Key(Finding finding) => $"{finding.RuleId}|{finding.Level}|{finding.Subject}";

    private static long Stamp(Finding finding) => finding.LatestEvent?.ToUnixTimeSeconds() ?? 0;

    private Dictionary<string, long> Read()
    {
        try
        {
            return history.GetSetting(Setting) is { } text ? JsonSerializer.Deserialize<Dictionary<string, long>>(text) ?? [] : [];
        }
        catch (JsonException)
        {
            return []; // Showing a warning again is the safe side.
        }
    }

    private void Write(Dictionary<string, long> hidden) => history.SetSetting(Setting, JsonSerializer.Serialize(hidden));
}
