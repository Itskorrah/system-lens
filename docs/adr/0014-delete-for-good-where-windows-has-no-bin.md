# 14. Delete for good where Windows has no Recycle Bin

Accepted, December 2026. Decided by the owner of the project. It replaces the rule "Recycle Bin only".

## Context

Until 0.1.0-alpha.14, SystemLens removed files only through the Recycle Bin. Where Windows has none, it refused: "Windows would delete this permanently instead of using the Recycle Bin, so it was left alone." That is the normal case on USB sticks and memory cards, and it also happens to an item that is larger than the bin of its drive. The refusal came after the review had been confirmed, and it left people with no way to tidy a stick.

Sending them to File Explorer protects nobody. Explorer deletes the same files after one short question.

## Decision

SystemLens can delete such items for good, as a change of its own kind.

- **Windows decides what counts.** Before the review, SystemLens starts a recycling operation, reads what Windows would do with the item and always aborts it. Only a clear "no bin" allows a deletion. If Windows does not answer, the item is left alone.
- **It is said first.** Items without a bin are named before anything is confirmed, not after a failed attempt.
- **It is a second decision.** The review of the Recycle Bin offers another review. That one shows a warning sign, "This cannot be undone", the number of files and their size. Cancel has the focus, and the button says "Delete permanently". Nothing leads there without choosing the items first.
- **It is not a shortcut.** An item that fits in the bin is refused. Clean-up, duplicates and developer folders never offer it, because SystemLens suggested those items. Here only the user did.
- **Everything else stays refused:** protected places, installed apps, links, network drives, files that are only online, folders that could not be read in full, and items that changed since the review.
- **It is a typed step.** `DeleteStep` goes through `ActionPlan` and `ActionExecutor` like any other. Every file is first checked for being in use, and then deleted one at a time. A file that changed or arrived after the review stays.
- **The result is exact.** If it stops halfway, SystemLens looks at the drive again and says how many files are gone, how many are left and with which name they begin. A drive that was pulled out is never counted as deleted.
- **History shows it without an undo.** There is nothing to undo it with.

**Not chosen**

- *A setting that always deletes for good.* One forgotten switch would remove the safety of every later change.
- *A folder of our own as a replacement for the bin.* It would fill the stick with hidden files, free no space, and lose them when the stick is formatted.
- *Letting Windows delete the folder in one go.* It would also delete what arrived after the review, and could not say what is gone after a stop.

## Consequences

- The promise is now "undo, or a warning before". The [safety model](../SAFETY_MODEL.md) says where undo is missing.
- Deleting many small files takes longer than in File Explorer, because each is checked first.
- Version 0.1.0-alpha.14 and older cannot read a record with this step. They list it as unreadable and keep it.
- Real deletion is tested only on GitHub's temporary machines, on a disk image that is set to have no bin. A real USB stick has not been tried.
