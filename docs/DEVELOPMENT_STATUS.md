# Development status

For whoever picks this up next. Update it when you stop.

**Version:** 0.1.0-alpha, first milestone.

## Done

The app, action pipeline, storage tools, findings, explanations, history, demo, tests, CI and release workflow. The [feature matrix](FEATURE_MATRIX.md) says what is verified.

## Next

1. App updates through WinGet. Use the `Microsoft.WindowsPackageManager.ComInterop` package. Calls fail in elevated unpackaged processes ([winget-cli issue 4377](https://github.com/microsoft/winget-cli/issues/4377)), which is one more reason to stay unelevated. It needs a new step type and a clear notice that it uses the internet.
2. Moving and renaming files, as new step types.
3. Developer space: WSL disks, Docker and `node_modules` by project.

## Good to know

- `--demo` and `--capture` are the quickest way to see a change. Never commit a capture made without `--demo`.
- WPF allows one `Application` per process, so app tests share one interface thread. See `Ui.cs`.
- A stock WPF `ListBox` or `TextBox` template brings its own disabled colours and padding. The theme replaces them.
- `StartupApproved` values are 12 bytes. The lowest bit of the first byte means "off". Undo writes back the exact earlier bytes.
- Reading a Recycle Bin item back means moving its `$R` file and deleting the matching `$I` file.
