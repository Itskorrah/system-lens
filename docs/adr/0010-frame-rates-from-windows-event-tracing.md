# 10. Read frame rates from Windows event tracing, without new rights

Accepted, December 2026.

## Context

Gaming needs the time of every frame that a game hands to Windows. It must not load anything into the game, draw over it or install a driver, because anti-cheat software may object. Before building it, two questions had to be settled: which events show frames, and who may read them live.

**Which events**

| Provider | Events | Shows |
|---|---|---|
| Microsoft-Windows-DXGI | 42 and 43, 55 and 56 | Start and end of handing over a frame in Direct3D 10, 11 and 12, with the window, the sync interval and the result |
| Microsoft-Windows-D3D9 | 1 and 2 | The same for Direct3D 9 |
| Microsoft-Windows-DxgKrnl | 184 | A frame reaching the graphics kernel, whatever the game draws with |

The fields come from the manifests of these providers, which every Windows PC holds. Microsoft does not promise that they stay the same.

**Which rights.** Microsoft's pages on [StartTrace](https://learn.microsoft.com/windows/win32/api/evntrace/nf-evntrace-starttracew), [EnableTraceEx2](https://learn.microsoft.com/windows/win32/api/evntrace/nf-evntrace-enabletraceex2) and [OpenTrace](https://learn.microsoft.com/windows/win32/api/evntrace/nf-evntrace-opentracew) agree. Only administrators, members of the group Performance Log Users, and services running as LocalSystem, LocalService or NetworkService may control a trace session and read its events live. A normal account cannot. A test proves it: with both groups switched off in a copy of its own access token, Windows answers "access denied".

**What else was considered**

| Way | Reason against it |
|---|---|
| Ask for administrator rights, or a small elevated helper | SystemLens never elevates. A helper is a decision of its own, planned for a later feature |
| Add the user to Performance Log Users | Changes an account and needs an administrator. The page names the group, and the decision stays with the user |
| [Private trace session](https://learn.microsoft.com/windows/win32/etw/configuring-and-starting-a-private-logger-session) | Lives inside the game's own process |
| Desktop duplication or Windows.Graphics.Capture | Reads the picture itself, and can change how it gets to the screen |
| D3DKMT statistics | Reserved for Windows and not documented for apps |
| Bundling [PresentMon](https://github.com/GameTechDev/PresentMon) | MIT licence, so it would be allowed. It needs the same rights, and SystemLens needs only a small part of it. It was used to learn which events matter. No code was copied |

## Decision

- **SystemLens listens in a live session of its own**, with a small reader and no new dependency. It asks for the events above only and, where Windows can filter, for the chosen app only. The session exists while you record. One that a crash left behind is ended before the next recording, and no other session is touched.
- **Without the right, everything but the frames still works.** The page says why frame rates are missing and who can change that. A session then holds the use of the graphics card, processor and memory, frame rates are shown as missing, and what limited the game is never called more than possible.
- **The game stays untouched.** Its process is not opened and window titles are not read. Windows lists the processes and tells which window is in front.
- **Only time in front counts**, without the first second after switching to the game. A gap of a second or more is a pause and not a slow frame.
- **One window counts.** If an app draws into several at once, the one with the most frames is used and the page says so. The graphics kernel counts only when DirectX reports nothing or far less.
- **The slowest 1%** is the average of the slowest hundredth of the frames, given as a rate. It takes at least 1,000 frames.
- **A stutter** is a frame that takes at least 1.75 times as long as the slower frames around it, and at least 6 ms more. So an uneven rate or frames in pairs do not count.
- **What limited it is judged second by second** from what was busy: the graphics card at 95%, one thread at 92%, a rate that is often reached and hardly ever passed, or little free memory while Windows fetches data from the drive. The answer needs one reason for at least 40% of the time. It says "probably" from 70% and never "certainly". Otherwise the page says that the data does not show it. The answer comes with a test that the user can do.
- **A difference must be larger than normal.** Normal is the largest of three numbers: 3% for the average and 8% for the slowest frames, what both sessions varied within themselves, and what repeated runs with the same name differed by. Below that the page says "No real difference".
- **Changes between two sessions are listed, never blamed**, using what [ADR 9](0009-what-changed-from-what-windows-records.md) already knows.
- **One line for each second is kept**, not single frames, in the history file. The newest 100 sessions stay.
- **It only reads.** There is no boost button and no new kind of step. A display below its best refresh rate leads to Windows Settings.

## Consequences

- Most people use a normal account or one without elevation, so many will not see frame rates. An administrator's account without elevation counts as a normal one here, too.
- Frames handed over are not frames shown. Dropped frames, delay after input and pictures added by the graphics driver stay invisible.
- Frame generation shows only when its frames come in pairs. If it paces them evenly, the rate includes generated frames and nothing tells.
- Recording took 1.6 to 1.7% of one processor thread on one PC, with few frames. Listening alone took 0.3 to 0.5% while a test program handed over 500 frames a second.
- Nothing was checked with a real game yet. Tests and measurements used a small Direct3D 11 program. Vulkan and OpenGL, real frame generation, a variable refresh rate and the reaction of anti-cheat software are open.
- The limits above rest on made-up series. What testers report may move them.
- The history file has one new table. Alpha.9 opens it, ignores the table and keeps it. This was tried in both directions.
