# Safety model

SystemLens changes things on people's PCs. This page says how it keeps those changes honest, and where the limits are.

## The path of every change

1. **Discover and explain.** The page shows the item and what it is for.
2. **Preview.** `PlanFactory` reads the current state of each target and builds an `ActionPlan`. Targets that must not be touched are left out, with the reason shown.
3. **Confirm.** The review lists every target, its state before and after, benefits, side effects, rights needed and how to undo it. Cancel has the focus first.
4. **Execute.** Approving creates an `ApprovedPlan` tied to a SHA-256 fingerprint of everything in the plan. The executor accepts nothing else. For each step it reads the state again. If the target changed since the review, or is gone, the step is skipped and says so.
5. **Verify.** The state is read once more. A step counts as done only when the result is what the plan promised.
6. **Record.** Each step is written to disk as "started" before it happens and updated after, so a crash leaves a trace. If a record cannot be saved, the run stops there, says so, and offers undo on the spot.
7. **Restore.** Data needed to undo is saved with the step. Undo runs through the same checks.

One failure does not stop the other steps, and the summary never hides it. Stopping takes effect after the current item.

## What limits a change

- **Typed steps only.** There are three today: move an item to the Recycle Bin, turn a startup entry on or off, and update one app to one exact version through WinGet. There is no step that runs a command, a script or an arbitrary registry write, and none will be added.
- **No administrator rights.** The app runs as the user and never asks for elevation. Changes that need it are left to Windows Settings. An app's own installer may ask Windows for approval during an update, and those rights go to the installer, not to SystemLens.
- **App updates.** Only the public WinGet catalogue is used, through its programming interface. WinGet checks each download against the hash in the catalogue. A package that needs an agreement is left out, because SystemLens never accepts one for you. The installed version is read again afterwards, so an installer that only claims success is reported as unconfirmed. An update cannot be undone, and the review says so. Stopping works during the download. Once an installer has started, it is left to finish.
- **Protected places.** `PathGuard` refuses the Windows, Program Files and ProgramData folders, everything Windows owns at the top of any drive, whole drives, network and device paths, and disguised names such as alternate streams or trailing dots. Profile folders themselves are refused, while items inside them are allowed. It runs when planning and again just before each move.
- **Links.** The handler refuses a target that is a link, or that is reached through one.
- **Recycle Bin only.** The move aborts if Windows would delete the item permanently, for example because it is too large for the bin.
- **Duplicates.** One copy must always stay. Both files are read in full and compared again just before the move.
- **Errors.** If a step reports an error, SystemLens looks at the target again before it says that nothing changed.

## Privacy

SystemLens reads names, sizes and states. It opens files in two cases: when you ask it to find duplicates, and to read the publisher name from the programs that start with Windows. It does not read serial numbers, network addresses, window titles or web history. It uses the internet for one thing, app updates, and only after you press the button for it. WinGet then downloads its catalogue from Microsoft and the details of the apps that match, so Microsoft can see which of those details your PC asked for. Installers come from the address their publisher gave. Links to websites and Windows Settings open in your browser or in Settings, and only when you click them.

## Known limits

- Undo from the Recycle Bin works until the bin is emptied, by you or by Windows.
- Files in a synced folder are also removed from your other devices.
- Between the last check and the move there is a very short time in which another program could swap the target. The move uses the reviewed path, not a locked file.
- Software running as the same user can edit the history database. SystemLens does not defend against that. When restoring, it still checks paths and refuses to overwrite.

## How it is tested

Core tests cover changed plans, changed targets, refusals, failures, cancellation, crashes and undo with fake handlers. Tests that move real files and write the real registry run only on GitHub's disposable machines. They have never been run on a developer's PC. [Testing](TESTING.md) has the details.
