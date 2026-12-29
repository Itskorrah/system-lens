# Safety model

SystemLens changes things on people's PCs. This page says how it keeps those changes honest, and where the limits are.

## The path of every change

1. **Discover and explain.** The page shows the item and what it is for.
2. **Preview.** `PlanFactory` reads the current state of each target and builds an `ActionPlan`. Targets that must not be touched are left out, with the reason shown.
3. **Confirm.** The review lists every target, its state before and after, benefits, side effects, rights needed and how to undo it. Cancel has the focus first. Two kinds of change can go without it: ending a task, and installing or updating apps if you switched that on.
4. **Execute.** Approving creates an `ApprovedPlan` tied to a SHA-256 fingerprint of everything in the plan. The executor accepts nothing else. For each step it reads the state again. If the target changed since the review, or is gone, the step is skipped and says so.
5. **Verify.** The state is read once more. A step counts as done only when the result is what the plan promised.
6. **Record.** Each step is written to disk as "started" before it happens and updated after, so a crash leaves a trace. Except for the Recycle Bin, updates, installations and permanent deletion, what undo needs is written down first as well, so even then the change can be put back. If a record cannot be saved, the run stops there, says so, and offers undo on the spot.
7. **Restore.** Data needed to undo is saved with the step. Undo runs through the same checks. Updates, installations and permanent deletion have no undo, and their review says so.

One failure does not stop the other steps, and the summary never hides it. Stopping takes effect after the current item. If you sign out or shut down during a change, SystemLens asks Windows to wait and stops the same way.

The records are in one file, and a version of SystemLens may meet one it cannot read. Such a record is listed as unreadable, stays in the file and hides no other. A damaged file is never deleted. SystemLens asks first, sets it aside under another name and starts a new one.

## What limits a change

- **Typed steps only.** There are ten today: move an item to the Recycle Bin, delete an item for good where Windows has no Recycle Bin, move or rename an item, turn a startup entry on or off, update one app to one exact version through WinGet, install one exact version of an app that is not there yet, remove one known preinstalled app for the current user, switch one known Windows setting to one known choice, end one app or process, and restart Windows Explorer. There is no step that runs a command, a script or an arbitrary registry write, and none will be added.
- **No administrator rights, unless you want them.** The app runs as the user. It can start again with the rights, only through the normal question of Windows, and everything else works without them. What it opens does not get them. [ADR 22](adr/0022-administrator-rights-by-starting-again.md) gives the reasons and the risk. Other changes that need them are left to Windows Settings.
- **Ending tasks.** The one kind of change without a review screen. A small question takes its place, and you can switch that off. The plan, the checks, the look at the result and the record stay. A process is known by its number and start time, so a newer one is never hit. What Windows needs to run, and SystemLens itself, are always refused. An app with a window is asked to close first, and one that seems to ask about unsaved work stays open until you say it again. [ADR 21](adr/0021-end-a-task-without-a-review.md) gives the reasons. An app's own installer may ask Windows for approval during an update, and those rights go to the installer, not to SystemLens.
- **App updates.** Only the public WinGet catalogue is used, through its programming interface. WinGet checks each download against the hash in the catalogue. A package that needs an agreement is left out, unless you switched on that SystemLens accepts agreements in your name. Then the step and History name each one, and the step is refused if the agreements changed since. [ADR 24](adr/0024-install-in-one-click.md) gives the reasons. The installed version is read again afterwards, so an installer that only claims success is reported as unconfirmed. An update cannot be undone, and the review says so. Stopping works during the download. Once an installer has started, it is left to finish.
- **One click.** A switch in Settings, off at first, starts installations and updates without the review. Everything else keeps its review, also uninstalling several apps, which run one after another. Windows' own question for administrator approval always stays.
- **New apps.** The same rules apply as for updates. The review shows the publisher, package name, version and licence. An app that is already installed is left out, also when it arrived between the review and the change. WinGet installs packages and turns on Windows features that an app lists as required, and its programming interface does not name them beforehand, so the review can only say that this may happen.
- **App lists.** An opened list is treated as if a stranger wrote it. The file must be the known format, at most 1 MB and at most 1,000 apps. Only package IDs are taken from it, and each must follow the catalogue's rules, without invisible characters. Names, publishers, versions and licences come from the catalogue. Versions, sources and installer options in the file are ignored. The apps then go through the same review as any new app. Saving a list writes only the file you pick, so it needs no review.
- **Preinstalled apps.** Only apps on a list that comes with SystemLens can be removed, and only if the list says what stops working, what is lost and where to get the app again. An app that is not on it is shown as unknown and never offered. Parts of Windows, parts that apps share, and apps that another app needs are refused. All of this is checked for the review and again just before the change. Nothing is preselected, and other accounts keep the app. Undo sets the app up from the copy that Windows kept, as new. The data it had is gone, and the review says so for each app. [ADR 7](adr/0007-remove-apps-for-one-user.md) gives the reasons.
- **Windows settings.** Only settings on a list that comes with SystemLens can be changed, and only to a choice on that list. None of them weakens security. Most are documented by Microsoft, and the others are marked. Some apply to the whole PC and can be changed only with administrator rights. A step names the setting, never a place in the registry, and the list is checked again just before the change. A setting that a policy decides, or that holds a value SystemLens does not know, is left alone. Undo puts back the exact earlier value, or removes it if there was none, and refuses if the setting was changed since. [ADR 8](adr/0008-change-listed-settings-for-one-user.md) gives the reasons.
- **Services.** A service is started or stopped after a review, and only until something else changes it. How it starts with Windows is not touched here. Only three services have a tweak for that. What Windows needs to run and what protects the PC is refused, also when another service would have to stop with it. Everything that stops is in the review, and stopping can be undone.
- **Priority, efficiency mode and processors.** These change how Windows runs an app until it ends, after a review. Undo gives each process its own earlier value, and leaves alone what was changed since. Realtime priority is refused, and so is anything Windows needs to run. The review warns about games with cheat protection.
- **Tweaks.** They are entries of the same list. Each states its downside and what is known about speed, and none is chosen in advance. [What is left out](TWEAKS.md) has a list with the reasons, and [ADR 26](adr/0026-more-settings-and-tweaks.md) the rules.
- **Profiles.** A profile can only name settings and choices from that list, and switching it on is one ordinary change with one review. One profile is on at a time, and the first ends completely before another starts. Ending puts each setting back by itself: a newer choice stays, and what a new policy holds is kept for another try. Nothing switches by itself. [ADR 11](adr/0011-profiles-are-reviewed-setting-changes.md) gives the reasons.
- **Protected places.** `PathGuard` refuses the Windows, Program Files and ProgramData folders, everything Windows owns at the top of any drive, whole drives, network and device paths, and disguised names such as alternate streams or trailing dots. Profile folders themselves are refused, while items inside them are allowed. It runs when planning and again just before each move.
- **Moving and renaming.** Both ends are checked against the protected places, and app data in the profile counts as protected too. A folder that is, holds or belongs to an installed app is refused, using the places that apps register with Windows. Nothing is ever replaced: a taken name gets a number, and Windows is asked to fail if a name is taken at the last moment. Online-only files and network drives are refused.
- **Moving to another drive.** Free space is checked for the whole plan, and again before each item. The item is copied under a temporary name, written to disk and compared byte by byte. Then it gets its real name, and only after that the original is removed. A file that is in use stops the item before anything changed. An original that changed after it was copied is kept, and the result says so. The original does not go to the Recycle Bin, because that would free no space.
- **Links.** The handler refuses a target that is a link, or that is reached through one. A folder with links inside can move within a drive, but is not copied to another one.
- **Installed apps stay.** A folder that is, holds or belongs to an installed app is not moved to the Recycle Bin or deleted, using the places that apps register with Windows. The review names the app.
- **Recycle Bin first.** Windows is asked beforehand whether it has a bin for each item, and again during the move, which aborts if Windows would delete the item permanently.
- **Permanent deletion.** It is offered only for items you chose yourself and for which Windows has no Recycle Bin, as on USB sticks, and never for clean-up, duplicates or developer folders. It has a review of its own with a warning, the number of files and their size. The protected places, installed apps, links, network drives, online-only files and folders that could not be read are refused. Every file is checked for being in use before the first one goes. A file that changed or arrived after the review stays. If it stops halfway, SystemLens looks at the drive again and says what is gone and what is left. [ADR 14](adr/0014-delete-for-good-where-windows-has-no-bin.md) gives the reasons.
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
- **Libraries of the graphics driver are only read from.** SystemLens loads the one that AMD or NVIDIA installed, from the system folder of Windows and by its full path. It calls nothing that sets anything. [ADR 15](adr/0015-follow-frames-to-the-screen-and-read-sensors.md) lists what is read and what is left out.
- **No new rights.** Windows shows frames only to administrators and members of Performance Log Users. Without that, frame rates are missing and the page says so. SystemLens never changes a group.
- **Automatic recording is off until you switch it on.** The switch is a reviewed change with undo. It adds one entry to the startup apps of your account and no service, task or driver. While it waits, it only looks at which program is in front. [ADR 16](adr/0016-wait-for-games-in-the-background.md) gives the reasons.
- **Careful with anti-cheat.** For games known to have it, only the play time is kept, and no trace starts, until you choose otherwise for that game.
- **One trace session, only while a game is recorded.** It is named "SystemLens frames". If SystemLens crashed, the leftover session is ended before the next recording. Sessions of other programs are not touched.
- **Few names of other apps.** Only those that were busy during a stutter are kept, for 30 days, and the page lists them. [ADR 18](adr/0018-say-what-happened-at-the-same-time-as-a-stutter.md) gives the reasons.
- **No tweaks.** The page measures and compares. If a setting may help, it opens the place in Windows that has it.

## Repairs, Windows features and DNS

[ADR 27](adr/0027-features-repairs-and-name-servers.md) gives the reasons.

- **Only entries of fixed lists.** Seven features, four repairs and six choices of DNS servers. No step can carry a command, a path or an address. Each needs a review, and all but the repair of WinGet need administrator rights.
- **What is lost comes first.** Every repair says so on the page and again in the review. The network and Windows Update can be put back. Repaired Windows files cannot, and the review says that.
- **DNS is checked.** After a change SystemLens looks up one name of Microsoft at the new servers. Without an answer, the earlier servers come back by themselves.
- **Not on a managed PC.** If a policy sets the DNS servers, neither they nor the network are changed.
- **No restart by itself.** Windows Update is not reset while an update waits for a restart.

## Connections and drivers


[ADR 12](adr/0012-what-a-normal-user-may-read-and-test.md) and [ADR 13](adr/0013-no-elevated-helper-for-system-files.md) give the reasons.

- **Little is changed.** Apart from the DNS servers and the network reset above, SystemLens does not change adapters, the firewall or Wi-Fi, and it does not install or remove drivers. It opens the right place in Windows instead.
- **The connection test waits for the button.** The page first lists who is contacted and what each gets to see: your router, your name servers, Windows' own test page at Microsoft, a proxy if one is set, and one public server of Cloudflare only if a step fails. The connection is read again at that moment. If the list would be different, nothing is sent and the new list is shown first. Leaving the page stops the test.
- **Little is sent.** Short pings, questions for two names, and requests for one small page without cookies, account or the name of the program. A proxy that asks who you are gets no answer.
- **What comes back is not trusted.** The page is compared with a known text and never shown. A sign-in page opens in your browser, and only when you click.
- **No drivers are offered.** The page names the maker and opens Windows Update. It has no link to a driver.
- **Commands are copied, not run.** For system files the page copies Microsoft's own commands. You decide whether to run them.

## Privacy

The [privacy page](PRIVACY.md) is the short version, with who is contacted and when. This is the detail.

SystemLens reads names, sizes and states. It opens files in six cases: for the name, maker and icon of the programs that run, when you ask it to find duplicates, when you move something to another drive, when you open an app list, when you open the Git repositories view, and to read the publisher name from the programs that start with Windows. For Git repositories it reads the files in `.git`, the lists of files to ignore, and files whose size or date changed, to see if their content did. Nothing of that is saved. The Windows settings page reads the settings on its list and the policies that belong to them, and saves only the earlier value of a setting you change. For What changed? it reads the entries about updates, installations, crashes, shutdowns and the clock in the Windows event logs, and the dates of apps and drivers. Windows does not record when startup entries and settings change, so SystemLens remembers the names and versions of your apps, the names of your startup entries with on or off, and the settings on its list. It keeps the latest state, and what changed for 30 days. All of it stays in the history file on this PC. You can turn this off and erase it in Settings. Gaming records only when you start it. A session holds the file name of the app, the name you gave the session, its frame rates and how busy the PC was in each second. The newest 100 stay in the history file, and you can erase one of them or all. Connection reads your adapters, the signal of the Wi-Fi, the addresses of your router and name servers, and the proxy setting. Maintenance reads the names of your devices and their drivers. Both are shown and kept in memory only, and test results are gone when you close SystemLens. It does not read serial numbers, the name of your Wi-Fi, window titles or web history. It uses the internet for two things, and each only after you press the button for it: testing the connection, as described above, and finding and installing apps and updates. For apps, WinGet downloads its catalogue from Microsoft. What you type is searched in that copy on your PC. Details come from Microsoft for apps that have an update and for a new app you select, and for each app on an opened list that is not here yet, so Microsoft can see which of those details your PC asked for. Installers come from the address their publisher gave. Links to websites, Windows Settings and the Microsoft Store open there, and only when you click them. Removing an app and putting it back does not use the internet.

A saved app list holds package names and the date. It shows which apps you use, so share it with that in mind.

## Known limits

[Known limits](KNOWN_LIMITS.md) lists what undo, the checks and the readings cannot do.

## How it is tested

Core tests cover changed plans, changed targets, refusals, failures, cancellation, crashes and undo with fake handlers. Moves and renames are tested with real files that each test makes in its own temporary folder. Repositories are tested the same way: real Git makes them, and the answers must match its own. Hostile ones name programs in every setting that can, and the test checks that none of them ran. Real preinstalled apps are removed and put back on a temporary Windows 11 machine, and every choice of every setting is made, checked and undone there. Every profile is switched on and off there too. Tests that delete for good, use real apps, the real Recycle Bin, a second drive or the real registry run only on GitHub's disposable machines. They have never been run on a developer's PC. [Testing](TESTING.md) has the details.
