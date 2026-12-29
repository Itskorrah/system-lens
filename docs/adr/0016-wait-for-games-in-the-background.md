# 16. Wait for games in the background, without a service or new rights

Date: 2026-12-29. Status: accepted.

## The question

People forget to press "Start recording", and a trend over weeks needs many sessions. How can SystemLens record games by itself without becoming one more heavy program that starts with Windows?

## Decision

- **Off as delivered.** One switch adds one value to the `Run` key of the current account. It goes through `ActionPlan` and `ActionExecutor` as its own typed step, `AutoStartStep`, with review and undo. The step can only write a command that starts a file named `SystemLens.exe` with `--background`, and never overwrites an entry of another program.
- **The same program, without a window.** `Program.Main` decides before WPF is loaded. The background part is an icon made with Windows' own calls and one thread with low priority. The package check on GitHub fails when it uses more than 80 MB, more than 3% of one core, or loads the interface library.
- **Looking, not listening.** Every five seconds it asks Windows which window is in front, and compares the path of that program with known games. The path comes from the system's list of processes, so no game is opened.
- **Games are known by place.** The launchers' own files say where games are installed: Steam, Epic Games, GOG, Ubisoft, Xbox and Riot Games. A program elsewhere is asked about once, when it fills the screen and uses the graphics card. The question waits on the Gaming page.
- **Careful with anti-cheat.** For games on a list, and for games with a known anti-cheat file in their folder, only the play time is kept until the user chooses otherwise. For those, no event tracing starts at all.
- **No new rights.** Frame rates need administrator rights or the group Performance Log Users. A program that starts with Windows has neither. SystemLens shows the one line that an administrator can run, says what else it allows, and never runs it.
- **It ends by itself** when its entry is gone or leads to another folder. So undoing the switch is enough.
- **Full detail for 30 days, then a summary.** A summary holds every figure on the page in about 2 KB. A session can be marked to stay in full. The limit of 100 sessions is gone.

## What we did not choose

- **A Windows service or a scheduled task.** Both need administrator rights to install or run with more rights than a user has, and both are harder to see and remove.
- **Being told about every process start.** That needs administrator rights, or a query that keeps another part of Windows busy.
- **Loading into games**, as overlays do. [ADR 10](0010-frame-rates-from-windows-event-tracing.md) rules that out.

## Consequences

- Windows does not let anyone move or delete the folder while the background part runs. The review says so. After a move, SystemLens notices that the entry leads elsewhere and offers to correct it.
- When the folder is deleted without switching it off first, a value without a program stays in the registry. Windows skips it.
- Version 1.0 opens a history from 1.1, but keeps only its newest 100 sessions.
