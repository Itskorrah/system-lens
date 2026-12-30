# Changelog

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [1.3.0] - 2026-12-30

### Added

- The apps in Get apps show their real icons. They come with SystemLens, so nothing is downloaded while you look around. The 3 of 234 apps without a good icon show the sign of their category, as before.

## [1.2.0] - 2026-12-30

Also contains what 1.2.0-alpha.1 brought: uninstalling apps on the page Apps.

### Added

- Browse 234 apps by category in Get apps, each with a short description, without searching and without internet. The search through the whole WinGet catalogue is still there.
- Starter sets for gaming, school and work, coding and media. Untick what you do not want.
- Tick several apps and install, update or uninstall them in one go. Uninstallers run one after another.
- Install and update apps in one click, a new switch in Settings. It leaves out the review and ends with one summary. Off until you want it.
- Accept publishers' agreements for me, a second switch. History keeps which agreements were accepted. Off until you want it.
- 24 more Windows settings, such as mouse acceleration, Sticky Keys, snapping, Num Lock, End task on the taskbar, battery percentage, seconds in the clock, Bing in Start, suggestions in Start, the full right-click menu, Home and Gallery in File Explorer, long paths and details on the crash screen.
- Tweaks in two groups, Recommended and Advanced. Each says what it does, what you lose and whether a gain in speed is proven. Nothing is chosen for you, and every tweak can be undone. [What is left out](docs/TWEAKS.md) lists the rest with the reasons.
- Settings for the whole PC, if SystemLens has administrator rights. Version 1.2.0-alpha.1 and older cannot undo these changes.
- Turn Windows features on or off on the page Maintenance: WSL, Hyper-V, Windows Sandbox, .NET Framework 3.5, Windows Media Player Legacy, DirectPlay and the client for NFS. It shows what your Windows has and whether a restart is needed, and never restarts by itself.
- Fixes on the page Maintenance: reset the network, reset Windows Update, check and repair Windows files, and repair WinGet. Each says beforehand what is lost and whether it can be undone.
- Choose the DNS servers of a network adapter on the page Connection: automatic, Google, Cloudflare, Quad9, OpenDNS or AdGuard. SystemLens checks that they answer, and undo restores what was there.
- Older versions cannot read these new changes in History.

### Changed

- Apps that ask for administrator approval are installed first, so you do not have to wait for the questions.

## [1.2.0-alpha.1] - 2026-12-30

### Added

- Uninstall apps on the page Apps, without going through Windows Settings. Select an app, press Uninstall and read the review. The app's own uninstaller does the work, and SystemLens checks afterwards that the app is gone. Version 1.1.0 and older cannot read the history entry of such a change.

## [1.1.0] - 2026-12-29

The same program as 1.1.0-alpha.10. The sections from alpha.1 to alpha.10 list everything that is new since 1.0.0.

## [1.1.0-alpha.10] - 2026-12-29

### Added

- Priority, efficiency mode and the processor threads an app may use, after a review and with undo. Realtime priority is not offered, and what Windows needs stays as it is.
- Users, a view on the Activity page: who is signed in, and what their programs use.
- App history, a view on the Activity page: processor time and data read and written for each app, by day. Off until you want it, because it keeps the names of your apps on this PC.

## [1.1.0-alpha.9] - 2026-12-29

### Added

- Services, a view on the Activity page: what each service of Windows does, what is missing without it, what it needs and what needs it.
- Start, stop and restart a service after a review, with administrator rights. Services that Windows needs, or that protect the PC, cannot be stopped.
- Network use of each app, with administrator rights.
- The details of a process name the services in it.

## [1.1.0-alpha.8] - 2026-12-29

### Added

- Performance, a view on the Activity page with every part of the PC by itself: each processor thread, memory, each drive, each network adapter and each graphics card, with charts and facts.
- Details of a running process: its program, command line, account, rights, what started it, priority, and what it has used. Double-click it or press Alt+Enter.
- Search finds each of these views.

## [1.1.0-alpha.7] - 2026-12-29

### Added

- End tasks on the Activity page, with the Delete key, a button or a right-click. A small question comes first, and "Don't ask again" makes ending immediate. What Windows needs to run cannot be ended.
- An app with a window is asked to close first. If it seems to ask about unsaved work, it stays open until you press again.
- End an app with everything it started, restart Windows Explorer, open the folder or the properties of a program, search for it online, and run a new task.
- Real names and icons for running apps, and a choice of all, apps, background or Windows.
- Administrator rights, if you want them: SystemLens offers once to start again with them, through the normal question of Windows. Settings has a switch that asks at every start.
- With administrator rights, startup apps of all users can be switched on and off.

## [1.1.0-alpha.6] - 2026-12-29

### Added

- Custom, a third look beside light and dark: an accent, a background, a text colour and a text size of your own. Every change shows at once. A warning says when text becomes hard to read, and one button resets it. Contrast themes of Windows still come first.

## [1.1.0-alpha.5] - 2026-12-29

### Added

- Search finds every page, tab and setting of SystemLens, also by everyday words and with small typing mistakes. It also finds your games, recorded sessions and installed apps.

### Changed

- A setting of SystemLens that you open from the search is scrolled into view.

### Fixed

- After a pause, such as when the PC slept while a game was recorded, SystemLens took all missed readings at once, and their values said nothing. What was missed is now left out and shown as unknown.

## [1.1.0-alpha.4] - 2026-12-29

### Added

- What else happened at a stutter: other busy apps, much reading from drives, full memory or graphics memory, and a slower processor or graphics card, for each stutter and against the rest of the session. It says "at the same time" and never "because of".
- The page lists which names of other apps are kept with a session. Only those that were busy during a stutter are, and for 30 days.

## [1.1.0-alpha.3] - 2026-12-29

### Added

- "This session against your usual": from the fourth session of a game on, every number is set against what is normal for that game on your PC.
- Over time: a chart of any number over all sessions of a game, with the graphics driver, Windows and game updates marked in it.
- Around a change: how a game ran before and after something that What changed knows about, and what else changed at the same time.
- Benchmark: SystemLens leads you through three runs before a change and three after it, and then says whether the difference is larger than chance. It remembers where you are, also after a restart.
- Notes on a session: resolution, graphics settings and your own words.
- Two sessions of different games can be shown side by side, without a verdict.

### Changed

- Pictures drawn with `--capture` stop with a reason when a screen fails.

## [1.1.0-alpha.2] - 2026-12-29

### Added

- **Record my games automatically**, a switch on the Gaming page and in Settings. It is off as delivered. When it is on, SystemLens starts with Windows without a window, waits for a game and saves a session when the game ends. An icon beside the clock opens SystemLens, pauses and quits.
- A tab Games: every game with its play time, and what is recorded of it. Games of Steam, Epic Games, GOG, Ubisoft, Xbox and Riot Games are recognised. SystemLens asks once about other programs that fill the screen, and you can add games yourself.
- For games with strict anti-cheat, such as League of Legends, only the play time is recorded until you choose otherwise.
- Filters for the sessions by game and by time.
- How to allow frame rates once, step by step, and what that also allows.

### Changed

- The limit of 100 sessions is gone. After 30 days a session keeps only its results, about 2 KB, unless you choose "Keep in full". Settings says how much space all of them take up.
- Starting SystemLens a second time brings the open window to the front.

## [1.1.0-alpha.1] - 2026-12-29

### Added

- Gaming shows much more about a session, in groups that open. Each number has a plain explanation.
  - Frames: the slowest 5% and 0.1%, percentiles, a chart of how long frames took, the change from frame to frame, and the time under 30, under 60, under the display and under a frame rate you choose.
  - Stutters and pauses: each one with its time and length, the time lost, and when they happened.
  - What reached the screen: frames that were never shown, the delay to the screen, and whether frames went straight to the display or could tear.
  - Graphics card: speed, temperature, fan, power, what held it back, and its memory. AMD and NVIDIA cards show the most.
  - Processor, memory, drives and network, and the setup: window, display, HDR, driver, game and Windows version, power mode and Game Mode.
- An introduction to the Gaming page: what it is for and how to use it.
- Three explanations: how evenly frames come, what reached the screen, and why a graphics card slows down.

### Changed

- Half an hour of recording takes up to 150 KB instead of 50 KB. Sessions from earlier versions open as before.

## [1.0.0] - 2026-12-29

The first version that is not an alpha. The builds are not digitally signed.

### Added

- A finding on Overview can be hidden. It comes back when something newer happens or it gets more serious, and you can show it again yourself. Nothing on the PC changes.

## [0.1.0-alpha.15] - 2026-12-29

### Added

- A [code signing policy](docs/CODE_SIGNING_POLICY.md) and a [privacy page](docs/PRIVACY.md). The project applied for free code signing by SignPath Foundation. No build is signed yet.
- Permanent deletion of items for which Windows has no Recycle Bin, such as on a USB stick. It has its own review with a warning and cannot be undone. It is never offered for anything that fits in the Recycle Bin, or for clean-up and duplicates.
- Storage says when a selected item can never be moved, renamed or deleted, and why.
- A notice on every page and in every review when SystemLens runs with another person's administrator account. It names both accounts and says whose settings would change.
- History can show changes older than the newest 100, and undo them.
- The contrast themes of Windows are followed, also when you switch one on while SystemLens is open.

### Changed

- A new look: black and white with one indigo accent, in a dark and a light version. The green is gone. Text uses Segoe UI, the font of Windows, also for headings and numbers. Commands use Geist Mono, which comes with SystemLens.
- On narrow windows, readings shrink instead of losing their unit, and tables hide a column sooner instead of cutting off values.
- Items that cannot go to the Recycle Bin are named before you confirm. Before, they failed afterwards.
- If the PC or SystemLens stopped in the middle of a change, History looks at the item again and says what is left.
- The review of a move to a FAT32 or exFAT drive says that file times are rounded, by less than 2 seconds.

### Fixed

- A move to a FAT32 or exFAT drive that was cut off by a crash can be undone. Undo took the rounded file times for a change and refused.

## [0.1.0-alpha.14] - 2026-12-28

### Added

- A question at the start if the history file is damaged. SystemLens can begin a new one and keeps the damaged file. Before, it could not start.

### Changed

- The Recycle Bin step refuses the folder of an installed app and everything in it, as moving already did. `inetpub` and `PerfLogs` on the system drive are protected as well.
- The known limits are in one document, and the release notes name only the most important ones.

### Fixed

- What undo needs is saved before a move, a startup change and the removal of an app, so a crash or power cut in between no longer loses it.
- Signing out or shutting down no longer cuts off a running change. Windows waits, and the change stops after its current step.
- A drive letter that stands for a protected folder no longer hides that folder from the Recycle Bin step.
- A change in History that cannot be read no longer hides all others.
- SystemLens no longer closes with an error if a copy with administrator rights is open, or if Windows lacks the part that manages Store apps.
- The window no longer opens larger than a small or strongly enlarged screen.
- Screen readers are told about results, problems and notices, and get readable names for the rows of tables and lists.
- Pages, details and reviews that are longer than the window can be scrolled from the keyboard.
- A problem reported by WinGet always comes with its code. Some had no text at all.

## [0.1.0-alpha.13] - 2026-12-28

### Added

- Connection, a new page. It follows the way from this PC to the router, name lookup and the internet, and says where it stops or slows down, with what was seen, how sure that is and how to check it. If everything works, it says so.
- The connection test starts only with the button. The page first lists who is contacted and what each gets to see. If the connection changed in the meantime, nothing is sent until you have seen the new list.
- Maintenance, a new page. Drivers shows devices that report a problem, and the version, maker and date of each driver. It leads to Windows Update and the maker. An old date alone is never called a problem.
- System files, on the same page, explains how Windows checks and repairs its own files, what that takes and changes, and what speaks for or against it on this PC. SystemLens does not run it.
- A finding on Overview for connected devices that Windows reports as not working.
- Six explanations: the way to the internet, name lookup, response times, proxies and VPNs, drivers, and system files.

SystemLens still changes nothing about networks, drivers or system files, because that needs administrator rights.

## [0.1.0-alpha.12] - 2026-12-28

### Fixed

- Removing a preinstalled app or putting it back could go on forever, although Windows had finished. It happened when SystemLens cleared its own memory at that moment. The wait for WinGet to install or update an app has the same protection now.

## [0.1.0-alpha.11] - 2026-12-28

### Added

- Profiles, a new page. Gaming, work, battery and quiet each change a few Windows settings together. You see what would change, how it is set now, what you gain and what it costs, and can take items out before the review.
- Ending a profile puts back exactly what was there before, also if a setting was "not set". If you or another program changed a setting in the meantime, that newer choice stays and SystemLens says so.
- The window always shows which profile is on and since when, also after a crash, a restart or an update. Going from one profile to another ends the first before the second starts.
- For gaming, the page leads to a recording before and after and compares the two.
- Four more Windows settings that can be changed: Game Mode, the colours of apps, the colours of the taskbar and Start, and transparency.
- An explanation of what happens when a profile ends.

Nothing switches by itself. Profiles use only documented settings of your own account, so they are small, and the page says what only Windows Settings can change.

### Changed

- What undo needs is now saved before each settings change instead of after it, so a crash in between no longer loses the earlier state.

## [0.1.0-alpha.10] - 2026-12-28

### Added

- Gaming, a new page. It records a game or any other app that you choose: average frame rate, the slowest 1% of frames, frame times over time and stutter. Only time with the app in front counts.
- What probably limited the game: the graphics card, the processor, memory, a frame rate limit or the display. It shows the evidence, how sure it is, what it does not prove and how to check it yourself. If the data does not show it, it says so.
- Comparing two sessions of the same app. A difference that is not larger than the normal variation between runs is called "No real difference". Drivers, updates and settings that changed in between are listed, but not as the reason.
- Settings can erase the recorded sessions, which stay on your PC.
- Five explanations: frame rate, the slowest frames, stutter, what limits performance, and how frames are recorded.

Windows shows frames only to administrators and members of its group Performance Log Users. SystemLens does not ask for these rights. Without them a session still shows how busy the processor, graphics card and memory were, and frame rates are shown as missing.

## [0.1.0-alpha.9] - 2026-12-28

### Added

- What changed?, a new page. One timeline shows apps, Windows updates, drivers, startup entries and settings that changed, beside crashes, unexpected shutdowns and slow periods of the last 30 days.
- For each problem it shows what happened in the three days before, how well that fits, what is not known and how to check it yourself. If nothing stands out, it says so.
- Slow periods. SystemLens reports ten minutes or more in which the processor, memory or disk was far above what is usual for this PC. It can judge only the time when it was open.
- Where this comes from, a list of every source with how far back it reaches, how exact it is and what it cannot show. A source that cannot be read is shown as missing.
- SystemLens now remembers your apps, startup entries and Windows settings, because Windows does not record when some of them change. This stays on your PC. Settings can turn it off and erase it.
- An explanation of why "before" is not "because".

### Changed

- Crashes in History use the same words as the new page.

## [0.1.0-alpha.8] - 2026-12-28

### Added

- Windows settings, a new page for the taskbar, File Explorer, privacy, notifications and power. It shows what each setting does, how it is set now, what Windows uses by default and what changes if you switch it. For privacy it says what a setting stops and what it does not.
- 16 of these settings can be changed for your account, without administrator rights. Choose several, review them together, and undo them to exactly what was there before, also if nothing was set.
- Settings that a policy from an employer or school decides, or that hold an unknown value, are left alone, with the reason. Settings that belong to the whole PC or that Windows protects open in Windows Settings.
- Search finds each of these settings by name.
- An explanation of what "not set" means.

### Changed

- This PC is now Ctrl+7 and History Ctrl+8, because the new page is Ctrl+6.
- Older versions cannot read the history once this version has changed a setting.

## [0.1.0-alpha.7] - 2026-12-28

### Added

- Preinstalled, a new tab in Apps. It shows which apps that often come with Windows or a new PC are here, who made each one, what it does, what stops working without it and which data is lost. Choose the ones you do not want and review them. They are removed for your account only, without administrator rights.
- A way back. Undo sets an app up again from the copy that Windows keeps, without the internet. The tab also lists what SystemLens removed and can open the app's page in the Microsoft Store.
- Apps that Windows or other apps need, that Microsoft no longer offers, or that SystemLens does not know are left out, with the reason.
- An explanation of what comes back with an app and what does not.

### Changed

- After an undo in a review, each line shows the way back instead of the change.
- Older versions cannot read the history once this version has removed an app.

### Fixed

- When an undo fails, the reason is now shown in the review and in History.

## [0.1.0-alpha.6] - 2026-12-28

### Added

- Git repositories, a new view in the Developer tab of Storage. It shows which repositories hold changes that are not committed, commits that are not pushed, stashes, or have no remote at all, and says what would be lost with the folder or the drive. SystemLens only reads, never starts Git and never contacts a server. What it cannot read is shown as unknown.
- Package caches, another new view there. It shows how large the npm, pip, NuGet and similar caches are, which projects in the scan use them, what happens without them, and how to clear each with its own tool.
- Clean-up guidance for the caches of pnpm, Yarn, Bun, uv, Cargo, Gradle, Maven and Go.
- Explanations of work that is only in a repository here, and of package caches.

## [0.1.0-alpha.5] - 2026-12-27

### Added

- App lists, a new tab in Apps. Choose which apps of this PC go in a list, save it as a file, and open it on another PC. SystemLens shows what is already there, what can be installed and what cannot, with the reason. The usual review comes before anything is installed.
- Lists use the file format of `winget export`, so files from WinGet can be opened, and WinGet can import files from SystemLens.
- An explanation of what an app list holds and what it leaves behind.

## [0.1.0-alpha.4] - 2026-12-27

### Added

- Move and Rename in Storage. Taken names and free space are checked before the review, nothing is ever replaced, and both can be undone. A move to another drive is copied, compared with the original and only then removed from the old place, and you can stop it halfway.
- F2 renames and Delete reviews a move to the Recycle Bin for what is selected in Storage.
- An explanation of what happens when files move.

### Changed

- An undo that takes long now shows its progress and can be stopped.
- In a narrow window the buttons for a selection sit below its path, so the path stays readable.

## [0.1.0-alpha.3] - 2026-12-27

### Added

- Get apps, a new tab in Apps. Search the WinGet catalogue, read who publishes an app and under which licence, choose several across searches, and review them before anything is installed. The installed version is read back afterwards.
- An explanation of how to choose a new app safely, and search entries for app updates and new apps.
- A Developer view in Storage. It shows which project owns each `node_modules`, build output and Python environment, when that project last changed, and what happens without them. Docker and Linux virtual disks are listed too, but never offered for removal.

### Fixed

- An app update is no longer said to need approval when its installer refuses administrator rights, and it is now said when the catalogue does not know.
- Screen readers now get a name for the checkbox column in the list of updates.

## [0.1.0-alpha.2] - 2026-12-27

### Added

- Overview with 11 evidence-based checks, live readings and drives.
- Activity for processor, memory, disk, graphics and network, with processes grouped by app.
- Storage scanning with a map, largest files, verified duplicates and folder growth between scans.
- Clean-up of temporary files, crash dumps and the DirectX shader cache through the Recycle Bin, plus guidance for package caches and Windows' own files.
- Startup apps that can be turned on and off for the current user.
- Installed apps, hardware details and a history of changes, crashes and free space.
- App updates through WinGet, chosen one by one and reviewed first.
- 31 explanations with live values and sources. Windows processes that often look alarming, such as Memory Compression, search indexing and Defender, are explained where they are listed.
- Review, verification and a durable record for every change, and undo wherever it is possible.
- A demo mode with a made-up PC.
