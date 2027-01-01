using SystemLens.Core.Profiles;

namespace SystemLens.Core.History;

public sealed partial class HistoryStore
{
    private const int AutomationEventsKept = 300;
    private const string AutomationTable = "CREATE TABLE IF NOT EXISTS automation(id INTEGER PRIMARY KEY AUTOINCREMENT, at INTEGER NOT NULL, problem INTEGER NOT NULL, text TEXT NOT NULL);";

    public void AddAutomationEvent(AutomationEvent happened)
    {
        Execute("INSERT INTO automation(at, problem, text) VALUES($a, $b, $c)", happened.At.ToUnixTimeSeconds(), happened.IsProblem ? 1 : 0, happened.Text);
        Execute("DELETE FROM automation WHERE id <= (SELECT MAX(id) FROM automation) - $a", AutomationEventsKept);
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<AutomationEvent> AutomationEvents(int most) =>
        Query("SELECT at, text, problem FROM automation ORDER BY id DESC LIMIT $a", r => new AutomationEvent(DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)), r.GetString(1), r.GetInt64(2) != 0), most);
}
