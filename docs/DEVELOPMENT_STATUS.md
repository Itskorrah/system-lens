# Development status

For whoever picks this up next. Update it when you stop.

**Version:** 0.1.0-alpha.3, with new apps through WinGet and the developer view. Moving and renaming files are on `main` and not released yet.

## Done

The app, action pipeline, storage tools, findings, explanations, history, demo, tests, CI and release workflow. The [feature matrix](FEATURE_MATRIX.md) says what is verified.

## Next

1. Saving an app list and installing it on another PC. `PlanFactory.Install` already takes several apps.
2. More of the developer view: Git repositories with unpushed work, and package caches next to the projects that use them.

## Good to know

- `--demo` and `--capture` are the quickest way to see a change. Never commit a capture made without `--demo`.
- Tests marked `DisposableMachineFact` are skipped on your PC, so a local pass says nothing about them. After changing a step handler, read the CI result before you build on it.
- WPF allows one `Application` per process, so app tests share one interface thread. See `Ui.cs`.
- A stock WPF `ListBox` or `TextBox` template brings its own disabled colours and padding. The theme replaces them.
- `StartupApproved` values are 12 bytes. The lowest bit of the first byte means "off". Undo writes back the exact earlier bytes.
- WinGet's COM interface can fail in elevated unpackaged processes ([winget-cli issue 4377](https://github.com/microsoft/winget-cli/issues/4377)). Its lists support indexing but not `foreach`, and reading properties one by one is slow, so `WinGetSource` uses a few threads.
- A WinGet search result holds only a name and an ID. Asking it for a version or publisher downloads a file for each app, which took 40 seconds for 300 matches. `SystemLens.Bench -- --find firefox git` times real searches and installs nothing.
- `SystemLens.Bench -- --updates` checks for updates on a real PC and prints counts only. Run it after touching packaging. WinGet needs `Microsoft.Management.Deployment.winmd` beside the program, and nothing else fails when that file is missing.
- `MoveStep` covers both moving and renaming. `MoveStepHandler` moves within a drive, and `DriveCopy` does the copy, compare and remove for another one. Tests on a PC with one drive pass `isOtherDrive` to take that path.
- `DriveCopy` flushes every file before its original may go. That costs about 3 milliseconds a file and is why many small files are slow.
- History written after this change contains "move" steps, which alpha.3 and older cannot read. Say so in the release notes.
- Reading a Recycle Bin item back means moving its `$R` file and deleting the matching `$I` file.
