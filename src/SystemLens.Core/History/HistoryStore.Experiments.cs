using SystemLens.Core.Experiments;

namespace SystemLens.Core.History;

public sealed partial class HistoryStore
{
    /// <summary>More than anybody makes. The oldest finished ones go first.</summary>
    private const int MostExperiments = 300;

    private const string ExperimentTable = "CREATE TABLE IF NOT EXISTS experiment(id INTEGER PRIMARY KEY AUTOINCREMENT, started INTEGER NOT NULL, data TEXT NOT NULL);";

    /// <summary>Returns it with its number. One without a number is new.</summary>
    public Experiment SaveExperiment(Experiment experiment)
    {
        lock (_gate)
        {
            if (experiment.Id == 0)
            {
                Execute("INSERT INTO experiment(started, data) VALUES($a, '')", experiment.Started.ToUnixTimeSeconds());
                experiment = experiment with { Id = Query("SELECT last_insert_rowid()", r => r.GetInt64(0))[0] };
                Execute("DELETE FROM experiment WHERE id <= (SELECT MAX(id) FROM experiment) - $a", MostExperiments);
            }

            Execute("UPDATE experiment SET data = $b WHERE id = $a", experiment.Id, experiment.Write());
            return experiment;
        }
    }

    /// <summary>Newest first. One that cannot be read is left out.</summary>
    public IReadOnlyList<Experiment> Experiments() =>
        [.. Query("SELECT id, data FROM experiment ORDER BY id DESC", r => (Id: r.GetInt64(0), Data: r.GetString(1))).Select(r => Experiment.Read(r.Data) is { } found ? found with { Id = r.Id } : null).OfType<Experiment>()];

    public void DeleteExperiment(long id) => Execute("DELETE FROM experiment WHERE id = $a", id);
}
