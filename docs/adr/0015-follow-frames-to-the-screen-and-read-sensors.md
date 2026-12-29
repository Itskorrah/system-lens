# 15. Follow frames to the screen and read sensors, without new rights

Accepted, December 2026. It adds to [ADR 10](0010-frame-rates-from-windows-event-tracing.md), whose rules all stay.

## Context

ADR 10 counts the frames that a game hands to Windows. It left open which of them reach the screen, and it reads no sensors. The owner wants as much as can be read safely and correctly. The rules stay the same: no driver, nothing in the game, nothing drawn over it, no administrator helper, and a missing reading is unknown and never zero.

## What Windows reports about the way to the screen

The manifests on every Windows PC name these events. Their order was then recorded with a small test program in a window, in full screen, with and without vertical sync, and with tearing allowed.

| Provider | Events | Shows |
|---|---|---|
| Microsoft-Windows-Win32k | 201 | A frame gets a token. It is written on the thread that hands the frame over, between DXGI's start and end. |
| Microsoft-Windows-Win32k | 301 | A token changes its state: 3, taken for the next picture, and 6, let go. |
| Microsoft-Windows-DxgKrnl | 116, 259 | A picture is on its way to a display. |
| Microsoft-Windows-DxgKrnl | 17, 273 | A display starts a new picture. Both report the same one a few microseconds apart. |

A frame that is let go without being taken was never seen. A frame that Windows puts together with other windows is seen with the new picture after the next event 259. A frame that goes straight to the display is seen with the next new picture, or at once if the game allows tearing and does not wait.

Microsoft does not promise that these events stay as they are. So SystemLens checks their version, and says "unknown" for a session in which fewer than nine in ten frames have a known end. It also says so when two graphics cards drive displays, because nothing then tells which display an event belongs to.

## Where sensors come from

| Source | Gives | Condition |
|---|---|---|
| Performance counters | Load for each card and app, dedicated and shared memory, cores, drives | None |
| `D3DKMTQueryAdapterInfo`, the source of Task Manager | Clock speeds, temperature, and fan and power on some cards | A zero means "not supplied" and is shown as unknown |
| `atiadlxx.dll` | Hot spot, memory temperature, fan, power and what holds the card back | Installed by AMD's driver |
| `nvml.dll` | Fan, power, power limit and what holds the card back | Installed by NVIDIA's driver. **Not tried on a real card yet.** |
| DisplayConfig functions | HDR and the number of the display | None |
| `PowerRegisterForEffectivePowerModeNotifications` | Power mode | None |

`D3DKMTQueryAdapterInfo` is documented for drivers. ADR 10 turned down another function of the same family, the statistics of presentation, because it is reserved for Windows. This one only describes the card. Windows' values agreed with AMD's on the one card that was tried.

A library is loaded only from the system folder of Windows, by its full path. It is part of the installed driver. Only functions that read are called.

## Decision

- Read all of the above. Reading once a second, and the display events, took 1.4% of one processor thread together on one PC. That is no more than before.
- Keep the way of a frame in the frame itself, in two small fields, so that hours stay small.
- Keep a list of stutters and pauses, how frame times are spread, and one line of readings for each second. Half an hour takes at most about 150 KB.
- Work out every number from a list of metrics in `SessionMetrics`. Each has a plain explanation. The page, and later the comparison, use the same list.
- An older session opens as before. What it lacks is shown as unknown, with the reason.

## Left out, and why

- **Temperature of the processor.** Windows gives it only to drivers.
- **The exact time the graphics card spends on a frame.** Windows writes an event for each piece of work. At high frame rates that is far too many. The page shows an estimate and says so.
- **Delay after a key or mouse button.** It would take a look at the input that the game gets.
- **DirectX 11 or 12.** Telling them apart means looking at what the game has loaded, which means opening it. The page says "DirectX 10, 11 or 12".
- **Names of threads.** They need the same.
- **Network traffic of the game alone.** Windows gives it to administrators only. The page shows the whole PC and says so.
- **Intel's own library.** It lies in a folder that changes with each driver, and there was no card to try it with. Intel cards show what Windows knows.
- **The resolution at which a game draws** before it enlarges the picture. Only the size of the window is visible.

## Consequences

- The delay runs from the finished frame to the start of the picture on the display. It is not the delay a player feels, and the page says so.
- The order of the events was learned on one PC with an AMD card and Windows 11. Another version of Windows may differ, and then the page says unknown.
- Games that use older ways of drawing, Vulkan or OpenGL may give no tokens. The other numbers still work.
