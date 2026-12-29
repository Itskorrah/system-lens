# Before 1.0

What was needed before a version that strangers can rely on, and what is still untried. Last looked at on 29 December 2026.

## Is it ready?

**Yes, without a signature.** The three points that had to be closed first were tried by a person, and no fault that could cost someone a file or a setting is known and open.

## Tried by a person

On a personal Windows 11 PC with alpha.15. All of these worked:

- a file to the Recycle Bin, and undo
- renaming, and undo
- a startup app off, and undo
- a Windows setting, and undo
- a profile on, and ended again
- permanent deletion on a real USB stick
- pulling the stick out during a move of a large test file
- signing out during a move

Earlier, with alpha.14, a folder of 222 files went to a FAT32 USB stick and came back by undo, with the same content.

Each was tried once, on one PC. What the reviews and History said was not written down.

## Still untried or missing

None of these has to be closed before 1.0. The release notes name them.

| What | What could happen | What it needs |
|---|---|---|
| A second hard disk, and a power cut during a move | A file is lost or incomplete. The copy is compared before the original goes, so this is unlikely. | A person with a spare drive and files that do not matter |
| The build is not signed | Someone could pass on a changed copy, and nothing would show it. Windows warns or blocks. | A project that is better known, and then a new application to SignPath |
| The connection test on Wi-Fi, with a VPN or behind a proxy, and the battery profile | Wrong advice. Nothing is damaged. | A person with Wi-Fi, a VPN and a laptop |
| More than one real game. One was recorded by a person after 1.0 came out, and it worked. | Wrong numbers or advice. Nothing is damaged. | A person with several games |
| Windows 10, and a laptop with a small screen | Something may not work or look wrong | A person, or a virtual machine |
| A screen reader | Some people cannot use it | A person who uses one every day |
| The Hide button, added after the hand tests | A finding stays or comes back when it should not. Nothing on the PC changes. | A person who uses it for a while |
| No word of a new version | People stay on an old version with known faults | The WinGet catalogue |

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

