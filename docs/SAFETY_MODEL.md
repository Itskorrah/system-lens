# Safety model

SystemLens changes things on people's PCs. This page says how it keeps those changes honest, and where the limits are.

## The path of every change

1. **Discover and explain.** The page shows the item and what it is for.
2. **Preview.** `PlanFactory` reads the current state of each target and builds an `ActionPlan`. Targets that must not be touched are left out, with the reason shown.
3. **Confirm.** The review lists every target, its state before and after, benefits, side effects, rights needed and how to undo it. Cancel has the focus first.
4. **Execute.** Approving creates an `ApprovedPlan` tied to a SHA-256 fingerprint of everything in the plan. The executor accepts nothing else. For each step it reads the state again. If the target changed since the review, or is gone, the step is skipped and says so.
5. **Verify.** The state is read once more. A step counts as done only when the result is what the plan promised.
6. **Record.** Each step is written to disk as "started" before it happens and updated after, so a crash leaves a trace. For settings the earlier value is written down first as well, so even then it can be put back. If a record cannot be saved, the run stops there, says so, and offers undo on the spot.
7. **Restore.** Data needed to undo is saved with the step. Undo runs through the same checks.

One failure does not stop the other steps, and the summary never hides it. Stopping takes effect after the current item.

## What limits a change

- **Typed steps only.** There are seven today: move an item to the Recycle Bin, move or rename an item, turn a startup entry on or off, update one app to one exact version through WinGet, install one exact version of an app that is not there yet, remove one known preinstalled app for the current user, and switch one known Windows setting of the current user to one known choice. There is no step that runs a command, a script or an arbitrary registry write, and none will be added.
- **No administrator rights.** The app runs as the user and never asks for elevation. Changes that need it are left to Windows Settings. An app's own installer may ask Windows for approval during an update, and those rights go to the installer, not to SystemLens.
- **App updates.** Only the public WinGet catalogue is used, through its programming interface. WinGet checks each download against the hash in the catalogue. A package that needs an agreement is left out, because SystemLens never accepts one for you. The installed version is read again afterwards, so an installer that only claims success is reported as unconfirmed. An update cannot be undone, and the review says so. Stopping works during the download. Once an installer has started, it is left to finish.
- **New apps.** The same rules apply as for updates. The review shows the publisher, package name, version and licence. An app that is already installed is left out, also when it arrived between the review and the change. WinGet installs packages and turns on Windows features that an app lists as required, and its programming interface does not name them beforehand, so the review can only say that this may happen.
- **App lists.** An opened list is treated as if a stranger wrote it. The file must be the known format, at most 1 MB and at most 1,000 apps. Only package IDs are taken from it, and each must follow the catalogue's rules, without invisible characters. Names, publishers, versions and licences come from the catalogue. Versions, sources and installer options in the file are ignored. The apps then go through the same review as any new app. Saving a list writes only the file you pick, so it needs no review.
- **Preinstalled apps.** Only apps on a list that comes with SystemLens can be removed, and only if the list says what stops working, what is lost and where to get the app again. An app that is not on it is shown as unknown and never offered. Parts of Windows, parts that apps share, and apps that another app needs are refused. All of this is checked for the review and again just before the change. Nothing is preselected, and other accounts keep the app. Undo sets the app up from the copy that Windows kept, as new. The data it had is gone, and the review says so for each app. [ADR 7](adr/0007-remove-apps-for-one-user.md) gives the reasons.
- **Windows settings.** Only settings on a list that comes with SystemLens can be changed, and only to a choice on that list. Each one is documented by Microsoft, belongs to the current user and needs no administrator rights. None of them weakens security. A step names the setting, never a place in the registry, and the list is checked again just before the change. A setting that a policy decides, or that holds a value SystemLens does not know, is left alone. Undo puts back the exact earlier value, or removes it if there was none, and refuses if the setting was changed since. [ADR 8](adr/0008-change-listed-settings-for-one-user.md) gives the reasons.
- **Profiles.** A profile can only name settings and choices from that list, and switching it on is one ordinary change with one review. One profile is on at a time, and the first ends completely before another starts. Ending puts each setting back by itself: a newer choice stays, and what a new policy holds is kept for another try. Nothing switches by itself. [ADR 11](adr/0011-profiles-are-reviewed-setting-changes.md) gives the reasons.
- **Protected places.** `PathGuard` refuses the Windows, Program Files and ProgramData folders, everything Windows owns at the top of any drive, whole drives, network and device paths, and disguised names such as alternate streams or trailing dots. Profile folders themselves are refused, while items inside them are allowed. It runs when planning and again just before each move.
- **Moving and renaming.** Both ends are checked against the protected places, and app data in the profile counts as protected too. A folder that is, holds or belongs to an installed app is refused, using the places that apps register with Windows. Nothing is ever replaced: a taken name gets a number, and Windows is asked to fail if a name is taken at the last moment. Online-only files and network drives are refused.
- **Moving to another drive.** Free space is checked for the whole plan, and again before each item. The item is copied under a temporary name, written to disk and compared byte by byte. Then it gets its real name, and only after that the original is removed. A file that is in use stops the item before anything changed. An original that changed after it was copied is kept, and the result says so. The original does not go to the Recycle Bin, because that would free no space.
- **Links.** The handler refuses a target that is a link, or that is reached through one. A folder with links inside can move within a drive, but is not copied to another one.
- **Recycle Bin only.** The move aborts if Windows would delete the item permanently, for example because it is too large for the bin.
- **Duplicates.** One copy must always stay. Both files are read in full and compared again just before the move.
- **Errors.** If a step reports an error, SystemLens looks at the target again before it says that nothing changed.

## Repositories are not trusted

A scan can find a repository that came from anywhere. The Git repositories view only reads, and there is no step that commits, pushes, fetches or cleans.

- **Nothing in a repository is run.** SystemLens reads the files in `.git` itself and never starts Git or another program. Hooks, filters, `core.fsmonitor`, credential helpers and included settings files are not used. [ADR 6](adr/0006-read-git-repositories-as-files.md) gives the reasons.
- **No contact with a server.** A remote address is shown by its host name only. It is never opened, and a password in it is never shown. A path that would lead to another computer is not followed.
- **No way out of the folder.** Links and online-only files are not opened, and names in the index are only compared with a folder listing.
- **Limits.** Sizes, counts and depth are limited, one by one and in total, and one repository may take at most 60 seconds.
- **Unknown stays unknown.** What is damaged, too large or in a format that SystemLens does not read is shown as unknown with the reason, and never as safe.

## Games are left alone

Recording a session reads what Windows reports and nothing else. [ADR 10](adr/0010-frame-rates-from-windows-event-tracing.md) gives the reasons.

- **Nothing enters the game.** SystemLens does not open its process, load anything into it, draw over it or install a driver.
- **No new rights.** Windows shows frames only to administrators and members of Performance Log Users. Without that, frame rates are missing and the page says so. SystemLens never asks for elevation and never changes a group.
- **One trace session, only while you record.** It is named "SystemLens frames". If SystemLens crashed, the leftover session is ended before the next recording. Sessions of other programs are not touched.
- **No tweaks.** The page measures and compares. If a setting may help, it opens the place in Windows that has it.

## Connections, drivers and system files are only read

[ADR 12](adr/0012-what-a-normal-user-may-read-and-test.md) and [ADR 13](adr/0013-no-elevated-helper-for-system-files.md) give the reasons.

- **Nothing is changed.** SystemLens does not reset adapters, change name servers, the firewall or Wi-Fi, install or remove drivers, or repair system files. All of that needs administrator rights. It opens the right place in Windows instead.
- **The connection test waits for the button.** The page first lists who is contacted and what each gets to see: your router, your name servers, Windows' own test page at Microsoft, a proxy if one is set, and one public server of Cloudflare only if a step fails. The connection is read again at that moment. If the list would be different, nothing is sent and the new list is shown first. Leaving the page stops the test.
- **Little is sent.** Short pings, questions for two names, and requests for one small page without cookies, account or the name of the program. A proxy that asks who you are gets no answer.
- **What comes back is not trusted.** The page is compared with a known text and never shown. A sign-in page opens in your browser, and only when you click.
- **No drivers are offered.** The page names the maker and opens Windows Update. It has no link to a driver.
- **Commands are copied, not run.** For system files the page copies Microsoft's own commands. You decide whether to run them.

## Privacy

SystemLens reads names, sizes and states. It opens files in five cases: when you ask it to find duplicates, when you move something to another drive, when you open an app list, when you open the Git repositories view, and to read the publisher name from the programs that start with Windows. For Git repositories it reads the files in `.git`, the lists of files to ignore, and files whose size or date changed, to see if their content did. Nothing of that is saved. The Windows settings page reads the settings on its list and the policies that belong to them, and saves only the earlier value of a setting you change. For What changed? it reads the entries about updates, installations, crashes, shutdowns and the clock in the Windows event logs, and the dates of apps and drivers. Windows does not record when startup entries and settings change, so SystemLens remembers the names and versions of your apps, the names of your startup entries with on or off, and the settings on its list. It keeps the latest state, and what changed for 30 days. All of it stays in the history file on this PC. You can turn this off and erase it in Settings. Gaming records only when you start it. A session holds the file name of the app, the name you gave the session, its frame rates and how busy the PC was in each second. The newest 100 stay in the history file, and you can erase one of them or all. Connection reads your adapters, the signal of the Wi-Fi, the addresses of your router and name servers, and the proxy setting. Maintenance reads the names of your devices and their drivers. Both are shown and kept in memory only, and test results are gone when you close SystemLens. It does not read serial numbers, the name of your Wi-Fi, window titles or web history. It uses the internet for two things, and each only after you press the button for it: testing the connection, as described above, and finding and installing apps and updates. For apps, WinGet downloads its catalogue from Microsoft. What you type is searched in that copy on your PC. Details come from Microsoft for apps that have an update and for a new app you select, and for each app on an opened list that is not here yet, so Microsoft can see which of those details your PC asked for. Installers come from the address their publisher gave. Links to websites, Windows Settings and the Microsoft Store open there, and only when you click them. Removing an app and putting it back does not use the internet.

A saved app list holds package names and the date. It shows which apps you use, so share it with that in mind.

## Known limits

- Undo from the Recycle Bin works until the bin is emptied, by you or by Windows.
- Undo of a removed app works while Windows keeps a copy of it. After that only the Microsoft Store can bring it back, and whether it still offers the app is Microsoft's decision.
- Windows can add a removed app again by itself, at sign-in or after a large update. Preventing that needs administrator rights.
- What stops working without an app was worked out from Microsoft's documentation and by looking. Another program may use an app without telling Windows, and nothing would show that.
- Someone can manage a PC by writing a user's settings directly, without a policy. Nothing marks that, so such a setting looks as if you had chosen it.
- What changed? shows what happened before a problem. It cannot show the cause, and it only knows what Windows recorded or what SystemLens saw while it was open.
- No tool can promise how anti-cheat software will judge it. SystemLens stays outside the game, but it has not been tried beside any anti-cheat software.
- The connection test looks at one place on the internet for a few seconds. It cannot judge a certain website or the speed of a download, and a fault that comes and goes can be missed.
- If you choose for yourself exactly what a profile had set, SystemLens cannot tell. Ending the profile puts the earlier state back.
- When Windows starts to use some settings is not documented. SystemLens checks that the choice is stored, and the review says that signing out and in again may be needed.
- Files in a synced folder are also removed from your other devices.
- If the PC loses power during a move to another drive, a folder or file named "SystemLens unfinished copy" can stay behind there. The original is then still complete, and SystemLens does not delete the leftover by itself.
- A move to another drive copies files with their alternate streams, but not alternate streams attached to a folder itself. Those are very rare.
- WinGet decides which catalogue entry an installed app belongs to. If it misses one, an app on a list can be offered although it is already here.
- An app that does not tell Windows where it is installed cannot be recognised, so moving its folder is not refused.
- Between the last check and the move there is a very short time in which another program could swap the target. The move uses the reviewed path, not a locked file.
- "Not pushed" is compared with the last time Git spoke to the server. If someone deleted a branch there since then, SystemLens cannot know.
- Files that Git ignores, and commits that only a tag or Git's own log can reach, are not counted as work that would be lost. Bare repositories are not listed.
- Software running as the same user can edit the history database. SystemLens does not defend against that. When restoring, it still checks paths and refuses to overwrite.

## How it is tested

Core tests cover changed plans, changed targets, refusals, failures, cancellation, crashes and undo with fake handlers. Moves and renames are tested with real files that each test makes in its own temporary folder. Repositories are tested the same way: real Git makes them, and the answers must match its own. Hostile ones name programs in every setting that can, and the test checks that none of them ran. Real preinstalled apps are removed and put back on a temporary Windows 11 machine, and every choice of every setting is made, checked and undone there. Every profile is switched on and off there too. Tests that use real apps, the real Recycle Bin, a second drive or the real registry run only on GitHub's disposable machines. They have never been run on a developer's PC. [Testing](TESTING.md) has the details.
