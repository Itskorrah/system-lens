# Architecture

```
SystemLens.App       WPF interface, view models, demo PC
      |
SystemLens.Windows   reads Windows and carries out changes
      |
SystemLens.Core      rules, scanning, plans, history, explanations (no Windows calls)
```

References only point downward. Core defines interfaces such as `IDirectoryReader`, `ITelemetrySource`, `IStepHandler` and `IActionJournal`. The Windows project implements them. The demo and the tests implement them too, which is why both run without touching a real PC. `AppServices` is the one place where everything is wired together.

## How data flows

**Monitoring.** `MonitorService` reads a `SystemSample` every second while the window is visible and every five seconds when it is minimised. Processes are read every second sample. When minimised they are read once a minute if the user wants an app history, and otherwise not at all. Samples stay in memory. One summary per minute goes to the history database.

**Slow facts.** `SystemState` loads hardware, stability events and startup entries once, in the background, and tells the pages when they change.

**Findings.** `DiagnosticEngine` gives a `SystemFacts` snapshot to each rule in `Rules.cs`. A rule returns a `Finding` with evidence, a basis (measured, reported by Windows, or inferred), limits, actions and a way to check. A rule that lacks data returns nothing.

**Scanning.** `StorageScanner` walks folders in parallel through `IDirectoryReader`, then adds up totals in one ordered pass so the result does not depend on timing. The Windows reader uses `GetFileInformationByHandleEx`, which returns names, sizes, allocation and file IDs in batches without opening files. That is how hard links are counted once without administrator rights. Links and junctions are listed but not followed. See [ADR 3](adr/0003-scan-through-documented-apis.md).

**Repositories and caches.** `RepositoryFinder` picks folders with a `.git` from a finished scan. `RepositoryReader` reads each one through `PlainFiles`, which reaches a file only by way of folder listings and so never follows a link or opens an online-only file. `GitObjects` reads loose objects and packs, `GitHistory` walks commits, and `WorkingFolder` compares the index with the disk. Each answer is a `Tally`: a count, a lowest count with a reason, or unknown with a reason. No Git program is involved. See [ADR 6](adr/0006-read-git-repositories-as-files.md). `PackageCaches` measures the caches in `cleanup-catalog.json` and sets them beside projects that hold one of the tool's files. Both start only when their view opens.

**Changes.** See the [safety model](SAFETY_MODEL.md). `PlanFactory` observes the current state and builds an `ActionPlan`. The user approves that exact plan. `ActionExecutor` runs it through the `IStepHandler` for each step type.

**Performance.** `WindowsPerformanceSource` reads each processor thread, drive, adapter and graphics card by itself. It is opened the first time somebody looks at the Performance view, and read once a second only while that view is on screen. The overall readings stay in `WindowsTelemetrySource`, which is always on.

**Live trace sessions.** `LiveTrace` starts a session of Windows' own event tracing, listens, and ends it. `FrameTrace` uses it for frames and `NetworkTrace` for the size of each packet by process. The second one runs only while the list of apps is on screen and SystemLens has administrator rights.

**Services.** `WindowsServices` asks the service manager of Windows. `ServiceRules` decides what may be stopped, and `ServiceStep` is one start or stop. Stopping a service that others need becomes several steps, in the right order.

**App history.** `AppUseCounter` compares the processor time and the bytes of each process with the reading before. Once a minute the sums for each program go to the table `app_use`, one row for each day and program. It runs only after the user turned it on.

**Users.** `UserSessions` asks Windows who is signed in. Each process carries the number of its sign-in, so the view adds up the readings that are there already.

**Running tasks.** `WindowsTasks` says what each process is and ends it. The Activity page runs its two kinds of steps through a second `ActionExecutor`, so that ending never waits. See [ADR 21](adr/0021-end-a-task-without-a-review.md).

**What changed.** `ChangeReader` reads the event logs, installer records and driver dates side by side. `ChangeMemory` compares apps, startup entries and settings with the last look, because Windows does not record when those change. `TimelineBuilder` turns both into one `Timeline` of changes and problems and joins entries that describe the same thing. `SlowPeriods` judges the recorded minutes against earlier days, and `HappenedBefore` finds what came shortly before a problem and how well it fits. Each source reports whether it was read, how far back it reaches and what it cannot show. `ChangeState` does this in the background, at most once an hour or when the page opens. See [ADR 9](adr/0009-what-changed-from-what-windows-records.md).

**Gaming.** `GameRecorder` records one app from the outside. `FrameTrace` holds a live event tracing session and collects the time of each frame. `ScreenWatch` follows each one to the screen, and `GraphicsSensors` reads the graphics card. `WindowsTelemetrySource` reads the load once a second, and `WindowNative` says whether the app is in front. `SessionBuilder` turns that into a `GameSession` with results and one line for each second. `SessionMetrics` lists every number a session can give, with its explanation, and `SessionReport` sorts them into the groups of the page. `LimitReport` works out what probably limited it, `StutterReport` what else went on at each stutter, and `SessionComparison` sets two sessions side by side. All three are worked out again whenever they are shown, so better rules also apply to old sessions. See [ADR 10](adr/0010-frame-rates-from-windows-event-tracing.md) and [ADR 15](adr/0015-follow-frames-to-the-screen-and-read-sensors.md).

**Comparing.** `SessionComparison` sets two sessions side by side. `RunComparison` judges a group of sessions against another, `GameHistory` finds the usual sessions of a game and what changed between them, and `Benchmark` holds the state of six guided runs. The Compare tab keeps its larger half in `TrendViewModel`.

**Automatic recording.** `Program.Main` starts either the window or `BackgroundHost`, which never loads WPF. It owns the icon beside the clock (`TrayIcon`) and a thread that calls `AutoRecorder.Look` every five seconds. `GameWatch` says which program is in front, `GameLibraries` reads what launchers have installed, and `GameJudge` decides what is a game and what may be recorded of it. The window and the background part share the history file and notice each other by named events (`Presence`).

**Profiles.** `ProfileCatalog` reads `profiles.json`, and `ProfileItemState` compares a profile with the PC, or with how the PC will be once another profile has ended. `PlanFactory.SwitchOn` turns the chosen items into an ordinary plan of setting steps. `ProfileSwitch` runs it, ends it and works out from the journal whether a profile is on. `ProfileState` tells every page. See [ADR 11](adr/0011-profiles-are-reviewed-setting-changes.md).

**Connection.** `ConnectionProbe` reads adapters, routes and the proxy into `ConnectionFacts` without sending anything. When the user starts the test, `ConnectionCheck` asks the router, the name server and the test page one after the other and collects a `ConnectionTest`. `ConnectionReport` works out from these two where the way stops or slows down. `ConnectionCheck.Contacts` lists who would be asked, and a test checks that nobody else is. See [ADR 12](adr/0012-what-a-normal-user-may-read-and-test.md).

**Search.** `SearchIndex` holds names, everyday words and short texts in memory and ranks them for a query, also with typing mistakes. `SearchViewModel` fills one with every place in the app and, each time it opens, a second one with the sessions and apps of this PC. See [ADR 19](adr/0019-search-in-memory-and-forgive-mistakes.md).

**Devices.** `DeviceReader` reads the connected devices with their problem codes and drivers. `DeviceReport` groups them for the table, and `DeviceProblems` explains a code in plain words. System files are only explained, as [ADR 13](adr/0013-no-elevated-helper-for-system-files.md) decides.

**Explanations.** `KnowledgeBase` loads topics from `topics.json`. Lines for "On this PC" contain placeholders such as `{memory.inUse}`. A line appears only when every value in it is known.

## Storage on disk

`%LOCALAPPDATA%\SystemLens\history.db` is a SQLite database with minute summaries (30 days), daily free space (two years), folder totals (last 20 scans of each place), settings, a mark that names the change of the profile that is on, the last seen list of apps, startup entries and Windows settings with the differences noticed (30 days), recorded gaming sessions (in full for 30 days, then about 2 KB each, at most about 150 KB for half an hour), and the record of changes. It opens with `synchronous=FULL`, because the record of changes is what makes undo possible after a crash. A database written by a newer version is refused rather than changed.

## Threads

View models live on the interface thread. Reading, scanning, hashing and changes run elsewhere and report back through `IProgress` or the dispatcher. Everything long can be cancelled.

## Measured cost

Release build on one desktop PC (20 processor threads, NVMe drive, Windows 11), December 2026. These describe one fast PC, not a promise.

| What | Result |
|---|---|
| First scan of the system drive, 773,572 files | 10.1 s |
| Second scan, with folders cached by Windows | 2.5 s |
| One reading of totals | 1.5 ms |
| One reading with every process | 4.2 ms |
| Reading every record for What changed? | 0.4 to 0.5 s, in the background |
| Recording a session with all readings, beside the window | 1.4% of one processor thread |
| Waiting for a game in the background | 0.1% of one processor core, 11 MB in memory |
| Listening to frames alone, with a test program at 500 frames a second | 0.3 to 0.5% of one processor thread |
| Half an hour at 100 frames a second | 7 MB in memory while recording, at most 160 KB kept |
| App open on Overview | 4.9% of one processor thread, 213 MB working set |
| App minimised | 0.1% of one processor thread |
| Window visible after launch | 2.6 s the first time, 0.7 to 0.8 s after that |

Budgets to stay within: under 8% of one thread while visible, under 0.5% while minimised and not recording, and a window within 1.5 s when files are cached. `tools/SystemLens.Bench` repeats the scan and reading measurements, and with `--frames` those of a recording.
