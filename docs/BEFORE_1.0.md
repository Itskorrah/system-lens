# Before 1.0

What stands between the current alpha and a version that strangers can rely on, sorted by the harm it could do to someone's files or settings. Last looked at for 0.1.0-alpha.14, on 28 December 2026.

## Still open

| | What | What could happen | What it needs |
|---|---|---|---|
| 1 | Moving to another drive has never met a real USB drive, hard disk or power cut | A file is lost or incomplete. The copy is compared before the original goes, so this is unlikely, but nobody has seen it. | A person with a spare drive and files that do not matter |
| 2 | No change has been made on a personal PC by hand | A PC that has been used for years differs from GitHub's fresh ones. A review could be wrong, or an undo could fail. | A few people who try every kind of change and its undo |
| 3 | The build is not signed | Someone could pass on a changed copy, and nothing would show it. Every user has to click past a warning. | A decision, see below |
| 4 | Started with another person's administrator account, SystemLens changes that account | A setting or startup app changes for the wrong person. Undo works. | A notice in the app |
| 5 | Only the newest 100 changes are listed | After that many, an older change cannot be undone from the app. Its record is kept. | Paging in History |
| 6 | The connection test, the game recording and the battery profile have not met the real thing | Wrong advice. Nothing is damaged. | A person with Wi-Fi, a VPN, a game and a laptop |
| 7 | Windows 10 has never been tried | Something may not work or look wrong | A person, or a virtual machine |
| 8 | Nobody has used it with a screen reader, and contrast themes are ignored | Some people cannot use it | A person who uses one every day, and work on the theme |
| 9 | No installer, and no word of a new version | People stay on an old version with known faults | A decision, see below |

Numbers 1 to 3 should be closed before 1.0. The others can be named in the release notes if they are still open then.

## Fixed in 0.1.0-alpha.14

- If the PC or SystemLens stopped in the middle of a move, a startup change or the removal of an app, History could not undo it.
- Signing out or shutting down Windows cut a running change off.
- The Recycle Bin step, which duplicates and the storage page use, accepted the folder of an installed app. It did not see through a drive letter that stands for a protected folder either.
- One record that could not be read hid the whole history and every undo in it.
- A damaged history file kept SystemLens from starting, with no way out.
- SystemLens closed with an error if a copy with administrator rights was open already, or if Windows lacks the part that manages Store apps.
- On a small or strongly enlarged screen the title bar could open out of reach.
- Screen readers were not told about results and problems, and read out technical names for the rows of tables.
- Text below the edge of a page or review could not be reached from the keyboard.

A history from each released alpha, from alpha.2 to alpha.13, is now opened, read and undone in the tests. Alpha.1 was never released.

## Decisions

### Signing

A certificate does two things: Windows shows who made the program, and a changed copy no longer passes. It does not end the SmartScreen warning at once. That goes only after enough people have downloaded a version.

| Way | Cost | Name shown | Catch |
|---|---|---|---|
| [SignPath Foundation](https://signpath.org/terms) | Free for open source | SignPath Foundation | Wants a project with a reputation it can check, and may say no. Signs from GitHub. |
| [Microsoft Artifact Signing](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart) | A monthly fee. See the [price page](https://azure.microsoft.com/en-us/pricing/details/artifact-signing/), because it depends on country and contract. | Your legal name | Individuals only in the United States and Canada. Needs a paid Azure subscription and an identity check. Signs from GitHub. |
| [Certum Open Source](https://shop.certum.eu/open-source-code-signing-on-simplysign.html) | €49 in their shop on 28 December 2026 | "Open Source Developer" and your name | Needs an identity check and a phone app for signing, so a person signs each release. A certificate lasts at most 459 days. |

Recommended: apply to SignPath first, since a no costs nothing. If they refuse, take Microsoft's service in the United States or Canada, and Certum elsewhere. All but the first put a real name in every copy.

### Installer

Recommended: none for 1.0. Unzipping works, needs no rights and leaves nothing behind. Once the build is signed, publish the same zip in the WinGet catalogue. That brings `winget install` and `winget upgrade` without an installer to write and maintain. An unsigned installer would only add a second warning.

## What only a person can test

Use files that do not matter, and write down what the review said and what happened.

1. **A real USB drive or second hard disk.** Move a folder there and back. Then pull the drive out during a move of a large file, and look at both places.
2. **Every kind of change with its undo, on a personal PC:** a file to the Recycle Bin, a rename, a startup app, a Windows setting, a profile.
3. **Signing out during a change.** Start moving something large to another drive, sign out, and see if Windows waits and what History says afterwards.
4. **A screen reader.** Turn on Narrator with Ctrl+Windows+Enter. Go through Overview, Storage and one review without looking.
5. **Windows 10**, and a laptop with a small screen.
6. **Connection** on Wi-Fi near and far from the router, with a VPN and in a hotel.
7. **A real game** compared with its own frame counter.
