# Testing

```powershell
dotnet test
```

| Project | Covers |
|---|---|
| `SystemLens.Core.Tests` | Scanning, duplicates, clean-up, plans, execution, undo, rules, history and explanations, with fake disks and handlers |
| `SystemLens.Windows.Tests` | The real Windows calls. Reads this PC, and writes only inside its own temporary folder |
| `SystemLens.App.Tests` | View models and every screen, on the demo PC. Fails on binding errors, controls without an accessible name and low contrast |

The repository tests need Git, version 2.45 or later, on the `PATH`. They make their own repositories in a temporary folder and give Git its own settings, so yours are neither used nor changed. Some build random repositories and compare every answer with Git. Set `SYSTEMLENS_TEST_SEED` to a number to try others.

## Tests that change a real system

Some behaviour can only be proven by doing it: moving a file to the real Recycle Bin and back, deleting files for good, meeting a locked file, switching a real registry value, removing a real app, changing a Windows setting, and writing entries to an event log. Those tests use `[DisposableMachineFact]`. They are skipped unless `SYSTEMLENS_DISPOSABLE_MACHINE=1` is set, and the CI workflow sets it on GitHub's temporary machines.

Most of them run on Windows Server, which comes with almost no apps. The tests that remove preinstalled apps and put them back, those that change Windows settings, those that switch every profile on and off, those that read what changed, those that record frames, and those that test a connection and read devices, also run on a Windows 11 machine with an Arm processor.

Tests that need a second drive make one with `DiskImage`: a small virtual disk with its own letter and file system. A disk image does have a Recycle Bin, unlike a USB stick, so the deletion test switches it off for that one drive.

`RealStartTests` starts the finished program there and uses it as a person would, through what Windows tells a screen reader: Windows wants to close during a move, the history file is damaged, a copy with administrator rights is open already, another person's administrator account runs it, and a contrast theme is switched on and off.

Do not set that variable on a PC you care about.

## Frames

`FrameTraceTests` opens a small Direct3D 11 window far off the screen, hands over frames and counts them through real event tracing. Reading frames changes nothing, so these tests run everywhere. On an account without the right they check that Windows refuses and that the reason is given. That refusal is also tested on accounts that have the right. The graphics are drawn by the processor, because GitHub's machines have no graphics card.

`ScreenWatchTests` plays the events about the way to the screen in the order in which a real PC wrote them, because a window outside the screen is never shown. `SessionMetricsTests` checks each figure against a series with a known answer, and opens a session in the format of version 1.0. `StutterReportTests` checks what is said about a stutter against series in which the answer is known.

## Connections

`ConnectionProbeTests` starts a small server on this PC and talks only to that, so it needs no network. One test asks the real router, name server and test page, and runs only on temporary machines. Every kind of fault is tested in `ConnectionTests` with made-up answers. Each run there also checks that nobody was contacted who is not on the list that the user sees.

## Histories of older versions

`tests/SystemLens.Core.Tests/Histories` holds one history for each released alpha, as SQL text. Each was written by the code of that version, with made-up content and every kind of change it knew. `HistoryUpgradeTests` opens them with the current code, reads every record and undoes the settings and app changes. When a release changes what the history holds, add a file for it: build `SystemLens.Core` at its tag, let it write such runs with fake handlers, and save the tables as SQL.

## Keyboard and screen reader

`AccessTests` listens to the window through Windows, as a screen reader does, and checks that a new message arrives. `ScreenTests` fails if a control or row on any screen has no name, or has the name of a type.

## What tests do not cover

- Real Wi-Fi, VPNs, proxies, networks with a sign-in page and lines with a fault. GitHub's machines have a cable and a working connection.
- Devices with a fault or without a driver. They are tested with made-up ones, because no machine here has any.
- Whether each part of Windows acts on a changed setting. Tests check what is stored. Before a setting got on the list, it was tried once on a temporary machine, on the desktop or with the matching switch in Windows Settings. [ADR 8](adr/0008-change-listed-settings-for-one-user.md) names the two where that was not possible.
- Automatic recording with a real game, and over a whole day. `AutoRecorderTests` plays both with a made-up PC.
- Real games. A person recorded one with version 1.0. Frame statistics use made-up series and the small test window. Vulkan and OpenGL, real frame generation, a variable refresh rate, NVIDIA and Intel graphics cards, HDR and anti-cheat software have not been tried.
- What a profile gains. Neither of GitHub's machines has a battery, and nobody has compared a game with and without the gaming profile.
- Whether a slow period feels slow. Tests use made-up series, and the limits were compared with one real PC.
- Windows on Arm beyond the removal of apps, the settings, reading what changed and recording frames, Windows 10, laptops with batteries, several graphics cards, and drives that report problems. The code handles them, but nobody has checked it on real hardware.
- A real screen reader. Tests check names, roles and announcements, not whether they make sense to someone who listens.
- Full disks and power loss during a change. The journal is designed for the second, and tests imitate it by reopening the database.
