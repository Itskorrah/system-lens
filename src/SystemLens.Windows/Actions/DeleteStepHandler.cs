using SystemLens.Core.Actions;
using SystemLens.Core.Formatting;
using SystemLens.Windows.Native;
using Item = SystemLens.Windows.Actions.MoveStepHandler.Item;
using ItemFile = SystemLens.Windows.Actions.MoveStepHandler.ItemFile;

namespace SystemLens.Windows.Actions;

/// <summary>
/// Deletes files and folders for good, file by file, and only where Windows has no Recycle Bin. It removes exactly
/// what the review counted. Whatever changed or arrived since stays, and so does everything after a problem.
/// </summary>
/// <param name="goesToBin">Whether Windows could put the path in the Recycle Bin. Only a clear no allows a deletion.</param>
public sealed class DeleteStepHandler(PathGuard guard, Func<IReadOnlyList<AppFolder>> apps, Func<string, bool?> goesToBin) : IDeleteHandler
{
    private static readonly StepState Missing = new("missing", "Not there");
    private static readonly StepState Unreadable = new("unreadable", "Some folders in it cannot be read");

    public Type StepType => typeof(DeleteStep);

    public DeleteStep? Look(string path) => MoveStepHandler.Read(path) is { } item
        ? new DeleteStep(path, item.Folders.Count > 0, item.Files.Count, item.Files.Sum(f => f.Bytes)) { Before = StateOf(item) }
        : null;

    public StepState Observe(PlanStep step) => MoveStepHandler.Read(((DeleteStep)step).Path) is { } item ? StateOf(item) : Missing;

    public bool IsSatisfied(PlanStep step, StepState state) => state.Token == Missing.Token;

    public string? Refuse(PlanStep step)
    {
        string path = ((DeleteStep)step).Path;
        string? reason = guard.Check(path)
            ?? (MoveRules.AppAt(path, guard, apps()) is { } app ? $"{app} is installed here and could stop working. Uninstall it in Windows Settings instead." : null)
            ?? Links.Find(path)
            ?? RecycleStepHandler.CheckRealPlace(path, guard)
            ?? (Kernel32.IsNetworkDrive(path) ? "Network drives are not supported." : null);
        return reason is not null ? reason
            : MoveStepHandler.Read(path) is not { } item ? "It is no longer there."
            : item.HasLinks ? "It contains links to other places, so SystemLens does not delete it for good."
            : item.HasOnlineOnly ? "Some of it is only online, so SystemLens does not delete it for good."
            : item.HasUnreadable ? "Some folders in it could not be read, so nobody could say what would be lost."
            : goesToBin(path) switch
            {
                true => "Windows can put this in the Recycle Bin, so SystemLens does not delete it for good.",
                null => "Windows did not say whether it has a Recycle Bin for this, so it was left alone.",
                false => null,
            };
    }

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        var delete = (DeleteStep)step;
        string root = delete.Path;
        Item item = MoveStepHandler.Read(root) ?? throw new IOException("It is no longer there.");
        if (item.Version != step.Before.Token)
        {
            throw new IOException("It changed since you reviewed it, so nothing was deleted.");
        }

        // By name, so that "beginning with" tells people where to look.
        item = item with { Files = [.. item.Files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)] };

        // A file that is open or locked shows up here, while everything is still in place.
        activity.Report("Checking that every file can be deleted");
        foreach (ItemFile file in item.Files)
        {
            cancellation.ThrowIfCancellationRequested();
            Kernel32.HoldForMove(Inside(root, file.Name)).Dispose();
        }

        int gone = 0;
        bool changed = false;
        try
        {
            foreach (ItemFile file in item.Files)
            {
                cancellation.ThrowIfCancellationRequested();
                Removal.RemoveUnchanged(Inside(root, file.Name), file);
                changed = true;
                gone++;
                if (gone % 50 == 0 || item.Files.Count < 50)
                {
                    activity.Report($"Deleting, {Format.Count(gone)} of {Format.Plural(item.Files.Count, "file", "files")}");
                }
            }

            foreach (string folder in item.Folders.Reverse())
            {
                cancellation.ThrowIfCancellationRequested();
                Removal.Remove(new DirectoryInfo(Inside(root, folder)));
                changed = true;
            }

            Removal.RequireFolder(root);
        }
        catch (Exception ex) when (changed && ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            throw new StoppedHalfwayException(Describe(root, item, gone, ex), ex);
        }

        return new StepOutcome(null);
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation) =>
        throw new IOException("It was deleted for good, so it cannot be put back.");

    private static StepState StateOf(Item item) => item.HasUnreadable ? Unreadable : new(item.Version, item.Folders.Count == 0 ? item.Description : $"{Format.Plural(item.Files.Count, "file", "files")}, {Format.Bytes(item.Files.Sum(f => f.Bytes))}");

    /// <summary>Looks at the drive again instead of trusting its own count.</summary>
    private static string Describe(string root, Item item, int removed, Exception problem)
    {
        string why = problem is OperationCanceledException ? "You stopped it. " : problem.Message.TrimEnd() + " ";
        string all = Format.Plural(item.Files.Count, "file", "files");
        if (!Directory.Exists(Path.GetPathRoot(root)))
        {
            return $"{why}{Format.Count(removed)} of {all} had been deleted when the drive was no longer there. What is left on it could not be checked.";
        }

        // What is there now also holds what changed or arrived in the meantime.
        Item? now = MoveStepHandler.Read(root);
        if (now?.HasUnreadable == true)
        {
            return $"{why}{Format.Count(removed)} of {all} had been deleted. Some folders cannot be read any more, so what is left could not be counted.";
        }

        ItemFile[] left = [.. (now?.Files ?? []).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)];
        var names = left.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        ItemFile[] deleted = [.. item.Files.Where(f => !names.Contains(f.Name))];
        string gone = $"{why}Deleted for good: {Format.Count(deleted.Length)} of {all}, {Format.Bytes(deleted.Sum(f => f.Bytes))}. ";
        return now is null ? gone + "Nothing is left."
            : left.Length == 0 ? gone + "Only folders are left in " + root + "."
            : gone + $"Still there: {Format.Plural(left.Length, "file", "files")}, {Format.Bytes(left.Sum(f => f.Bytes))}, beginning with {(left[0].Name.Length == 0 ? Path.GetFileName(root) : left[0].Name)}.";
    }

    private static string Inside(string root, string name) => name.Length == 0 ? root : Path.Combine(root, name);
}
