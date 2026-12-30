# Feature matrix

What each word means:

- **Verified.** Works, and automated tests or a check on a real PC confirmed it.
- **Partly verified.** Works in tests, but part of it has not been checked on real hardware or by a person.
- **Partial.** Covers some cases and says which.
- **Planned.** Not in the app.

"CI" means the test ran on GitHub's temporary Windows machines, not on a personal PC.

| Feature | State | Notes |
|---|---|---|
| Processor, memory, disk, graphics and network readings | Verified | Compared with Windows on one desktop PC. Graphics shows the busiest engine. |
| Processes grouped by app | Verified | |
| Network use of each app | Verified in CI | A test moves a known amount inside a temporary machine and finds every byte. Needs administrator rights. Not compared with Task Manager on a personal PC. |
| Services: list and explanation | Verified | Read on one real PC and in CI. |
| Start, stop and restart a service | Verified in CI | A real service on a temporary machine. Refusals and services that need each other are tested with made-up ones. No person has tried it yet. |
| Each processor thread, drive, network adapter and graphics card | Verified | Read on one real PC and in CI. Task Manager was not compared side by side. What a driver does not report is left out. |
| Details of a process | Verified | A test reads its own process. Programs of Windows and of other users tell less without administrator rights. |
| End tasks, restart Windows Explorer | Verified in CI | Ending, asking to close, refusing what Windows needs and a window that stays open run with small test programs, Explorer on a temporary machine. No person has tried it yet. |
| Administrator rights | Partly verified | The offer, waiting for the earlier copy and opening links without the rights are tested. Nobody has agreed to the question of Windows yet. |
| Priority, efficiency mode and processors of an app | Partly verified | A test changes a small process that it started and puts it back, on one real PC. No person has tried it, and nothing was measured about what it brings. |
| Who is signed in | Partly verified | Read on one real PC with one person. Several people at once are tested only with made-up ones. |
| App history | Partly verified | Adding up, days and erasing are tested with made-up readings. It has not run for days on a real PC. |
| Activity for the last 24 hours | Verified | Only covers time when SystemLens was open. |
| Temperatures | Unsupported | Needs a kernel driver or administrator rights on most PCs. |
| Hardware and Windows details | Partly verified | Battery, hard disk and Arm paths have not run on such hardware. |
| Findings | Verified | 12 rules, each tested for reporting and for staying quiet. Hiding one and showing it again is tested in the demo, not by a person. |
| Storage scan, map and largest files | Verified | Tested with hard links, junctions, denied folders, long paths and online-only files. |
| Developer folders and virtual disks | Partly verified | Node, .NET, Rust, Maven, Gradle and Python projects, plus Docker and WSL disks. Recognised by project files, tested with made-up folders and counted on one real PC. Moving uses the Recycle Bin step below. Virtual disks are shown only. |
| Git repositories with work that is only here | Partly verified | Compared with real Git on made-up repositories, including random and hostile ones, and on the repositories of one real PC, read-only: of 34, 31 gave the same answers as Git, 3 were not compared and none differed. Reftable, split index and sparse index are shown as unknown. Bare repositories are not listed. |
| Package caches beside their projects | Partly verified | npm, pnpm, Yarn, Bun, pip, uv, NuGet, Cargo, Gradle, Maven and Go. Measured on one real PC. Shown only, never cleared. A cache that a tool's own settings file has moved is shown as not found. |
| Folder growth between scans | Verified | Compares with the previous scan of the same place. |
| Duplicates | Verified | Full SHA-256 match. Hard links and online-only files are excluded. |
| Move to the Recycle Bin and undo | Verified in CI | Real Recycle Bin on a temporary machine, and by a person on a personal Windows 11 PC with alpha.15. |
| Permanent deletion where Windows has no Recycle Bin | Verified in CI | Real files on an exFAT disk image that is set to have no bin, on a temporary machine. Files in use, files that change meanwhile, stopping halfway and a drive that is pulled out are covered. A person also tried it on a real USB stick with alpha.15. |
| Moving and renaming files within a drive, and undo | Verified | Real files in temporary folders, including files in use, taken names and changes after the review. A person tried one and its undo on a personal Windows 11 PC with alpha.15. |
| Moving files to another drive, and undo | Partly verified | CI moves folders to real FAT32 and exFAT disk images and back, also with only the undo data that exists after a crash. Stopping, files in use and changes during the copy are tested with real files on one drive. A person moved 222 files to a FAT32 USB stick and back. A person pulled a real stick out during a move of a large file and signed out during one, with alpha.15. Hard disks and losing power have not been tried by hand. Many small files are slow: 3,000 took about 11 seconds on one PC, and a 1 GB file took 1.2. |
| Clean-up of temporary files, crash dumps and shader cache | Partly verified | Measuring is verified on a real PC. The move uses the same step as above. |
| Clean-up guidance for npm, pip, NuGet and Windows files | Verified | Measures and explains only. |
| Startup apps on and off for the current user | Verified in CI | Real registry on a temporary machine. A person tried one and its undo on a personal Windows 11 PC with alpha.15. |
| Startup apps for all users | Verified in CI | Changing them needs administrator rights. Without them the app opens Windows Settings. |
| Installed apps list | Verified | Desktop and Store apps. Sizes are what each installer stated. |
| Checking for app updates | Verified | Real WinGet catalogue on one PC, read-only. Apps that WinGet does not know are not covered, and the page gives the count. |
| Updating apps | Partly verified | CI installs an old version of one small tool and updates it for real. Large installers and ones that ask for approval have not been tried. Not run on a personal PC by the developers. |
| Finding new apps | Verified | Real WinGet catalogue on one PC, read-only. Searches took 0.3 to 1.2 seconds once WinGet had its catalogue. |
| Browsing apps by category, and starter sets | Verified | 234 apps with a description of our own, 231 of them with their real icon. A weekly check on GitHub asks WinGet whether each still exists. |
| Installing and updating in one click | Partly verified | Off at first, and tested with made-up apps. It uses the same steps as with the review. Nobody has installed a long set with it. |
| Accepting publishers' agreements | Partly verified | Off at first, and tested with made-up apps. Not tried with a real app that has an agreement. |
| Installing new apps | Partly verified | CI finds and installs one small tool for real and reads its version back. Large installers, ones that ask for approval and ones that need other packages have not been tried. Not run on a personal PC by the developers. |
| Saving a list of apps | Verified | Real WinGet catalogue on one PC, read-only. `winget export` found the same apps. Apps that WinGet does not know are shown with the reason. |
| Installing the apps of a list | Partly verified | CI saves a list, opens it, installs one small missing tool for real, and has WinGet import and export the same format. Comparing 40 apps took 6 seconds on one PC. A long list of large apps has not been installed. |
| Listing preinstalled apps, with what each does and why others are left out | Verified | Read on one real PC, read-only, in 0.6 seconds for 130 packages. The list knows 83 apps and offers 30 of them. Each Store page was checked in December 2026. |
| Removing preinstalled apps and putting them back | Verified in CI | Real apps on a temporary Windows 11 machine, including an app of which Windows kept no copy. Windows adding an app again by itself, and opening the Microsoft Store, have not been tried. Not run on a personal PC by the developers. |
| Showing Windows settings, what each does and its default | Verified | 85 settings and tweaks. Read on one real PC, read-only. Nine are explained but not read, because they belong to Windows Settings. |
| Changing Windows settings and undoing it | Verified in CI | 20 settings of the current user. Every choice is made, checked and undone on a temporary Windows 11 machine, also from "not set". Settings under a real employer's or school's management have not been tried, only the policy values themselves. A person tried one and its undo on a personal Windows 11 PC with alpha.15. |
| More settings and tweaks, also for the whole PC | Verified in CI | 54 more settings of the taskbar, Start, File Explorer, search, mouse, keyboard, privacy, Edge, power and services. Every choice is stored, read back and undone on temporary machines. Whether Windows follows each one was not watched. Hibernation cannot be tried on a virtual machine. Not run on a personal PC by the developers. |
| Uninstalling apps | Verified in CI | One small real app, an uninstaller that finishes late and one that does nothing, on a temporary machine. On one real PC, read-only, WinGet found all 40 desktop apps of the list. Several apps in one review are tested with made-up ones. Uninstallers with a window of their own, ones that ask for approval and Store apps outside the preinstalled list have not been tried for real. |
| Crash and shutdown history | Verified | Last 30 days of the Windows event log. |
| What changed? Timeline of apps, updates, drivers, startup entries and settings | Verified | Read on one real PC, read-only, in 0.5 seconds. The counts agreed with the event logs. Two looks in a row noticed nothing. Reading Windows Installer entries is also tested in CI with written entries. Apps with a setup program of their own show only the date of their latest change. |
| What happened before a problem | Partly verified | Tested with made-up records, including entries with only a date, a changed clock and daylight saving. On the one real PC nothing stood out. It shows the order in time, not the cause. |
| Slow periods | Partly verified | Processor, memory and disk against this PC's own usual values, only while SystemLens was open. Tested with made-up series. A short measurement on one real PC stayed quiet, also during a full build. No real slowdown has been caught yet. |
| Gaming: recording frame rate, slowest 1%, frame times and stutter | Partly verified | Real event tracing was tested with a small Direct3D 11 program in CI and on one PC, there also at 500 frames a second. One real game was recorded by a person on a personal Windows 11 PC with 1.0, and it worked. Direct3D 9 and 12, Vulkan, OpenGL and frame generation have not been tried. Frame rates need administrator rights or the group Performance Log Users. Without them they are shown as missing. |
| Gaming: what limited it | Partly verified | Tested with made-up series: steady, uneven, a pause, alt-tab, a frame rate limit, variable refresh rate, frame generation and several windows. The limits have not been checked against several games. |
| Gaming: what reached the screen, and the delay | Partly verified | The order of the events was recorded with a small test program on one Windows 11 PC, in a window and in full screen, with vertical sync and with tearing. Tests play them with made-up numbers. **Not tried with a real game.** Unknown where Windows reports it for fewer than nine in ten frames. |
| Gaming: speed, temperature, fan and power of the graphics card | Partly verified | Read on one PC with an AMD card, where Windows and the driver agreed. **NVIDIA and Intel have not been tried.** What a card does not report is shown as unknown. |
| Gaming: processor, memory, drives, network and setup during a session | Partly verified | Read on one real PC, read-only, and in CI. Laptops with a battery and HDR displays have not been tried. |
| Gaming: automatic recording | Partly verified | Recognising games, play time, asking once, pausing and saving are tested with a made-up PC. The startup entry and the icon are tested on temporary machines, and the package check measures the background part. The files of two launchers were read on one real PC, read-only. **Not tried with a real game**, and never switched on outside the demo. |
| Gaming: keeping sessions for years | Verified in CI | After 30 days a session becomes a summary with the same figures. Sessions of 1.0 are converted, and a marked session stays whole. |
| Gaming: comparing two sessions | Partly verified | Tested with made-up sessions. A difference within the normal variation is never called better or worse. |
| Gaming: against your usual, over time and around a change | Partly verified | Tested with made-up sessions. With differences that are only chance, a verdict came up about once in twenty tries, as intended. How much real games differ from one session to the next has not been checked. |
| Gaming: benchmark with six runs | Partly verified | Tested with made-up runs, with one taken back and with a restart in between. **Not tried with a real game.** |
| Gaming: what else happened at a stutter | Partly verified | Tested with made-up sessions in which the answer is known, and with random ones, in which hardly anything stands out. Finding busy apps was checked on one real PC, read-only. **Not tried with a real game.** |
| Profiles: switching settings together and restoring them | Verified in CI | Gaming, work, battery and quiet go on and off on a temporary Windows 11 machine, also one after another, and leave exactly what was stored before. Crashes, newer choices, new policies and settings that disappear are tested with made-up states. Reading was checked on one real PC, read-only. A person tried one and its undo on a personal Windows 11 PC with alpha.15. |
| Profiles: what they gain | Partly verified | They promise little, and gaming leads to a measurement. The battery profile has not been tried on a battery. The switch for Game Mode in Windows Settings has not been seen to follow the stored value. |
| Profiles that switch by themselves | Not planned yet | It would work only while SystemLens is open. See [ADR 11](adr/0011-profiles-are-reviewed-setting-changes.md). |
| Keeping the history through an update | Verified | A history from each released alpha is opened, read and undone in tests. Damaged records and files are tested too. |
| Free space over time | Verified | One reading for each day the app is opened. |
| Search | Verified | A test opens every page, tab, view and part of the settings from it, and another types everyday words and mistakes. A search takes less than a millisecond with the 179 apps of one real PC, and 4 milliseconds with 5,000 entries. **Not tried by a person yet** |
| Explanations | Verified | 52 topics, checked for sources and valid links between topics. |
| Light and dark themes, scaling, keyboard | Partly verified | Contrast, names, announcements, scrolling and table keys are tested. The four contrast themes of Windows 11 are tested for contrast and followed while the app is open. Nobody has used it with a screen reader or a contrast theme every day. |
| Custom look: colours, text size, warning and reset | Partly verified | 400 random looks are checked for contrast, and every screen is opened and drawn in a custom look at 150%. **Not tried by a person yet** |
| Connection: how this PC is connected | Partly verified | Read on one real PC, read-only, and compared with Windows. Wi-Fi signal, mobile networks and real VPN apps have not been checked on real hardware. |
| Connection: test from this PC to the router, name lookup and the internet | Partly verified | CI runs the real test on temporary machines, which have a cable only. No adapter, several adapters, a VPN, a proxy, IPv6 only, a sign-in page, failing name lookup, a silent router and slow connections are tested with made-up answers and a small local server. **No real Wi-Fi, VPN, proxy, hotel network or fault has been tried yet.** |
| Drivers: devices with a problem, version and date | Partly verified | Read on one real PC, read-only, and compared with Windows. Devices without a driver or with a fault are tested with made-up ones only. Drivers are never installed or changed. |
| System files by hand | Partial | Explains the check, what it takes and changes, and copies Microsoft's commands. SystemLens does not run them. See [ADR 13](adr/0013-no-elevated-helper-for-system-files.md). |
| Windows features on and off | Partly verified | CI turns one small feature on and off again and reads the state of all seven. WSL, Hyper-V, Windows Sandbox and .NET Framework 3.5 were not turned on for real. |
| Repairs: network, Windows Update, WinGet | Partly verified | CI resets DNS, a proxy and Windows Update and puts them back, and sets App Installer up again. A fixed address and a really broken PC were not tested. |
| Repair of the store of Windows files | Partly verified | CI reads the stored result. A full check and the repair of real damage were not tested. |
| DNS servers for an adapter | Partly verified | CI sets, checks and undoes them on a cable connection. Wi-Fi, IPv6 answers and a VPN were not tested. |
| Scheduled tasks | Planned | See the [roadmap](ROADMAP.md). |

Supported systems: 64-bit Windows 11, and Windows 10 version 2004 or later. Development and checks so far used Windows 11. Windows 10 and Arm are untested.
