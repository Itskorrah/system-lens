# Before 1.0

What stands between the current alpha and a version that strangers can rely on, sorted by the harm it could do to someone's files or settings. Last looked at for 0.1.0-alpha.15, on 29 December 2026.

## Is it ready?

**Not yet.** No fault that could cost someone a file or a setting is known and open. One thing is missing, and code cannot supply it: **an hour with a real PC.** Most kinds of change have only ever been made on GitHub's fresh machines. Someone has to make each one on a PC that has been used for years, and undo it. The list is [below](#what-only-a-person-can-test), and points 1 to 3 are the ones that count.

A signature is no longer awaited. SignPath Foundation declined for now, so 1.0 is planned [without one](#signing), with the checksum and a clear word about the warning.

## Still open

| | What | What could happen | What it needs |
|---|---|---|---|
| 1 | Most kinds of change have never been made on a personal PC by hand | A PC that has been used for years differs from GitHub's fresh ones. A review could be wrong, or an undo could fail. | A person who tries every kind of change and its undo |
| 2 | Moving to another drive has not met a hard disk, a pulled-out drive or a power cut by hand | A file is lost or incomplete. The copy is compared before the original goes, so this is unlikely. | A person with a spare drive and files that do not matter |
| 3 | Permanent deletion has not met a real USB stick | It refuses, or names a wrong count. What it deletes is what the review listed. | The same person |
| 4 | The build is not signed | Someone could pass on a changed copy, and nothing would show it. Every user has to click past a warning. | A project that is better known, and then a new application to SignPath. Accepted for 1.0, and named in its release notes. |
| 5 | The connection test, the game recording and the battery profile have not met the real thing | Wrong advice. Nothing is damaged. | A person with Wi-Fi, a VPN, a game and a laptop |
| 6 | Windows 10 has never been tried | Something may not work or look wrong | A person, or a virtual machine |
| 7 | Nobody has used it with a screen reader | Some people cannot use it | A person who uses one every day |
| 8 | No word of a new version | People stay on an old version with known faults | The WinGet catalogue, once the build is signed |

Numbers 1 to 3 should be closed before 1.0. The others can be named in the release notes if they are still open then.

## Tried by a person

On a personal Windows 11 PC with alpha.14: a folder of 222 files went to a real FAT32 USB stick and came back by undo. Every file had the same content, also read-only ones and those with special characters, and nothing stayed on the stick. "System Volume Information" and "bootmgr" were refused, as they should be. File times came back up to 1.85 seconds different, because FAT32 rounds them.

## Fixed in 0.1.0-alpha.15

- After a crash during a move to a FAT32 or exFAT drive, undo refused, because it took the rounded file times for a change.
- Items that cannot go to the Recycle Bin failed only after the review. They are now named before, and can be deleted for good after a review of their own.
- Nothing said that SystemLens runs with another person's administrator account.
- A change older than the newest 100 could not be undone from the app.
- The contrast themes of Windows were ignored.

These situations were also acted out with the finished program on GitHub's machines: Windows wants to close during a move, the history file is damaged, a copy with administrator rights is open already, and another person's administrator account runs it. Windows was asked to close the program as it does when someone signs out. A real sign-out has not been tried.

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

**Decided:** 1.0 comes out unsigned. SignPath Foundation declined on 29 December 2026, because the project does not have enough public visibility yet. They look for stars, forks, contributors, articles and independent discussions, and welcome a new application once there are more. Before a first signed release, the accounts on GitHub and SignPath need multi-factor authentication.

A certificate does two things: Windows shows who made the program, and a changed copy no longer passes. It does not end the SmartScreen warning at once. That goes only after enough people have downloaded a version.

| Way | Cost | Name shown | Catch |
|---|---|---|---|
| [SignPath Foundation](https://signpath.org/terms) | Free for open source | SignPath Foundation | Declined for now. Wants a project that is widely known. Signs from GitHub. |
| [Microsoft Artifact Signing](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart) | A monthly fee. See the [price page](https://azure.microsoft.com/en-us/pricing/details/artifact-signing/), because it depends on country and contract. | Your legal name | Individuals only in the United States and Canada. Needs a paid Azure subscription and an identity check. Signs from GitHub. |
| [Certum Open Source](https://shop.certum.eu/open-source-code-signing-on-simplysign.html) | €49 in their shop on 28 December 2026 | "Open Source Developer" and your name | Needs an identity check and a phone app for signing, so a person signs each release. A certificate lasts at most 459 days. |

If a signature is wanted sooner, take Microsoft's service in the United States or Canada, and Certum elsewhere. Both cost money and put a real name in every copy.

### Installer

**Decided:** none. Unzipping works, needs no rights and leaves nothing behind. Once the build is signed, publish the same zip in the WinGet catalogue. That brings `winget install` and `winget upgrade` without an installer to write and maintain. An unsigned installer would only add a second warning.

## What only a person can test

Use files that do not matter, and write down what the review said and what happened.

1. **Every kind of change with its undo, on a personal PC:** a file to the Recycle Bin, a rename, a startup app, a Windows setting, a profile.
2. **A real USB stick or second hard disk.** Pull the drive out during a move of a large file, and look at both places. Then delete something on the stick permanently.
3. **Signing out during a change.** Start moving something large to another drive, sign out, and see if Windows waits and what History says afterwards.
4. **A screen reader.** Turn on Narrator with Ctrl+Windows+Enter. Go through Overview, Storage and one review without looking.
5. **Windows 10**, and a laptop with a small screen.
6. **Connection** on Wi-Fi near and far from the router, with a VPN and in a hotel.
7. **A real game** compared with its own frame counter.
