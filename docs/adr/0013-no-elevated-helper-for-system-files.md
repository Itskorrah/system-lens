# 13. Explain the system file check, and do not run it

Accepted, December 2026. [ADR 22](0022-administrator-rights-by-starting-again.md) later allowed SystemLens to start again with administrator rights. There is still no helper. [Record 27](0027-features-repairs-and-name-servers.md) then added repairs that need no command, among them the one for the store of Windows files.

## Context

Windows can check its own files and replace damaged ones. People look for this when a PC misbehaves, so it belongs beside connections and drivers. The [roadmap](../ROADMAP.md) said that steps with administrator rights need a narrow elevated helper first. This record decides whether that helper gets built for this.

**What Windows offers**

| Way | What it needs | What it changes |
|---|---|---|
| [`sfc /verifyonly`](https://learn.microsoft.com/windows-server/administration/windows-commands/sfc) | Administrator | Nothing, apart from its log |
| [`sfc /scannow`](https://support.microsoft.com/windows/experience/backup-recovery/use-the-system-file-checker-tool-to-repair-missing-or-corrupted-system-files) | Administrator | Replaces damaged files of Windows |
| [`DISM /RestoreHealth`](https://learn.microsoft.com/windows-hardware/manufacture/desktop/repair-a-windows-image) | [Administrator](https://learn.microsoft.com/windows-hardware/manufacture/desktop/what-is-dism) | Repairs the store that `sfc` copies from, and downloads files from Windows Update |
| [DISM as a programming interface](https://learn.microsoft.com/windows-hardware/manufacture/desktop/dism/dismcheckimagehealth-function) | The same work, and Microsoft asks for a development kit on the PC | Reports on the store, not on the files in use |
| [`SfcIsFileProtected`](https://learn.microsoft.com/windows/win32/api/sfc/nf-sfc-sfcisfileprotected) | Normal user | Nothing. It says whether a file is protected, not whether it is intact |
| [Fix problems using Windows Update](https://support.microsoft.com/windows/deployment/install-upgrade/fix-issues-by-reinstalling-the-current-version-of-windows), in Windows Settings | Windows asks for what it needs | Installs the current version of Windows again, and keeps apps, files and settings |

**Is there a narrow and safe way?** A helper would be a second program that Windows starts with administrator rights.

- There is no documented programming interface that checks the files in use. The helper would have to start `sfc.exe` and read its text. That is a step that runs a command line, which [ADR 2](0002-changes-are-typed-plans.md) and `AGENTS.md` rule out, and with the highest rights as well.
- The text of `sfc` is made for people and is translated. Reading a result from it would sometimes be wrong, and a wrong "no damage found" is worse than none.
- SystemLens is unzipped into a folder that every program of the same user can write to, and it is not signed. Another program could swap the helper and wait for the user to say yes to Windows' question. That question would show an unknown publisher. SystemLens would teach people to agree to exactly the thing that they should refuse.
- Replaced system files cannot be put back by SystemLens, so the promise of an undo would not hold.

## Decision

- **No elevated helper is built.** SystemLens stays a program without administrator rights.
- **The page explains instead.** It says what the check does, how long it takes, what it can change, what it needs from the internet and when it makes sense. It says what this PC shows for or against it, and that SystemLens cannot see the state of the files.
- **It leads to two places:** Recovery in Windows Settings, and the commands from Microsoft's own article. A button copies a command. It does not open a terminal and does not run anything.
- **The log of the check is not read.** A normal user can open it, but its format is made for support staff and is not documented as an interface.

A helper can be reconsidered when all of this is true:

1. SystemLens is signed and installed in a place that only administrators can write to.
2. The task has a documented programming interface, so that no command line is needed.
3. The helper accepts only a few named tasks without free text, ends after each one, and checks who is asking.
4. The result can be verified, and the review can say honestly whether it can be undone.

## Consequences

- Someone who wants to run the check still needs a terminal with administrator rights. The page shows each step.
- Frame rates for people without the right to read them stay unavailable too, because they were waiting for the same helper.
- The roadmap no longer promises a helper before version 1.0.
