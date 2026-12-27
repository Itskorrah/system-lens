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

Some behaviour can only be proven by doing it: moving a file to the real Recycle Bin and back, meeting a locked file, switching a real registry value, removing a real app, and changing a Windows setting. Those tests use `[DisposableMachineFact]`. They are skipped unless `SYSTEMLENS_DISPOSABLE_MACHINE=1` is set, and the CI workflow sets it on GitHub's temporary machines.

Most of them run on Windows Server, which comes with almost no apps. The tests that remove preinstalled apps and put them back, and those that change Windows settings, also run on a Windows 11 machine with an Arm processor.

Do not set that variable on a PC you care about.

## What tests do not cover

- Whether each part of Windows acts on a changed setting. Tests check what is stored. Before a setting got on the list, it was tried once on a temporary machine, on the desktop or with the matching switch in Windows Settings. [ADR 8](adr/0008-change-listed-settings-for-one-user.md) names the two where that was not possible.
- Windows on Arm beyond the removal of apps and the settings, Windows 10, laptops with batteries, several graphics cards, and drives that report problems. The code handles them, but nobody has checked it on real hardware.
- A real screen reader. Tests check names and roles only.
- Full disks and power loss during a change. The journal is designed for the second, and tests imitate it by reopening the database.
