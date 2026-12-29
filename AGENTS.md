# Working on SystemLens

This file is the single source of engineering rules for people and coding agents. `CLAUDE.md` only points here.

SystemLens is a local-first Windows desktop app (C#, .NET 10, WPF) that shows, explains and carefully changes how a PC is set up. Read [docs/DEVELOPMENT_STATUS.md](docs/DEVELOPMENT_STATUS.md) first. It says where work stopped and what comes next.

## Commands

```powershell
dotnet build                 # warnings are errors
dotnet test                  # never changes the PC it runs on
dotnet format --verify-no-changes
dotnet run --project src/SystemLens.App -- --demo
dotnet run --project src/SystemLens.App -- --demo --capture C:\temp\shots   # draws every screen to PNG
dotnet run -c Release --project tools/SystemLens.Bench                      # read-only timings
```

## Rules that must hold

1. **Tests and development never change the developer's PC.** Tests that move real files to the Recycle Bin or write the registry are marked `DisposableMachineFact`. They run only when `SYSTEMLENS_DISPOSABLE_MACHINE=1`, which only CI sets. Never set it on a real PC.
2. **Every change to a PC goes through `ActionPlan` and `ActionExecutor`.** No page or service calls a Windows API that changes something by itself. Only two things may skip the review screen: ending a task (ADR 21), and installing or updating apps when the user switched that on (ADR 24). The plan, checks and history stay.
3. **Steps are typed data.** Do not add a step that runs a command line, a script or an arbitrary registry write. A new setting or tweak is an entry in `windows-settings.json` (ADR 8 and 26), with its downside and what is known about speed. Windows features, repairs and DNS servers are fixed lists too (ADR 27).
4. **Never show made-up data as real.** The demo is a separate environment with a visible label. An unknown reading is shown as unknown, never as zero.
5. **A finding needs evidence, limits and a way to check it.** If Windows behaves normally, do not report it.
6. **No network access** without a visible reason that the user agreed to.
7. **Do not commit** real machine data, personal paths or screenshots of a real PC. Use `--demo`.

## Where things are

| Path | What |
|---|---|
| `src/SystemLens.Core` | Rules, scanning, plans, history and explanations. No Windows calls, so it is fast to test. |
| `src/SystemLens.Windows` | Everything that talks to Windows. |
| `src/SystemLens.App` | The WPF interface, view models and the demo PC. |
| `tests/` | One project per source project. |
| `docs/` | Vision, architecture, design, safety, roadmap and decisions. |

Explanations live in `src/SystemLens.Core/Knowledge/topics.json` and clean-up locations in `src/SystemLens.Core/Storage/cleanup-catalog.json`. Both are data, and tests check them.

## Before you finish a change

- Build, test and format pass.
- If a screen changed, draw it with `--capture` and look at it in light, dark and the small size.
- Update `docs/FEATURE_MATRIX.md` if what is supported or verified changed, `CHANGELOG.md` if a user would notice, and `docs/DEVELOPMENT_STATUS.md` if you stop partway.
- Write interface text in plain words. Say what happens, not how it is built.
