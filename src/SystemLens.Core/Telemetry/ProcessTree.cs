namespace SystemLens.Core.Telemetry;

public static class ProcessTree
{
    /// <summary>These processes, every one that they started, and so on. Windows uses numbers again, so a child must be younger than its parent.</summary>
    public static IReadOnlyList<ProcessReading> With(IReadOnlyList<ProcessReading> roots, IReadOnlyList<ProcessReading> all)
    {
        ILookup<int, ProcessReading> children = all.Where(p => p.Id != p.ParentId).ToLookup(p => p.ParentId);
        var found = new Dictionary<int, ProcessReading>();
        var next = new Queue<ProcessReading>(roots);
        while (next.TryDequeue(out ProcessReading? process))
        {
            if (!found.TryAdd(process.Id, process))
            {
                continue;
            }

            foreach (ProcessReading child in children[process.Id].Where(c => c.StartedAt >= process.StartedAt))
            {
                next.Enqueue(child);
            }
        }

        return [.. found.Values];
    }
}
