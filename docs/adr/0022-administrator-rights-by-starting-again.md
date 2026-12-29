# 22. Administrator rights only by starting again, and only through Windows' own question

Date: 2026-12-29. Status: accepted. Changes the line "SystemLens stays a program without administrator rights" of [ADR 13](0013-no-elevated-helper-for-system-files.md). The rest of it stands.

## The question

Task Manager can end tasks of other users and switch startup apps of all users. Without administrator rights SystemLens cannot, and people would need both programs. The owner wants the rights to be offered at the beginning. How, without weakening Windows?

## Decision

- **The whole program starts again with the rights, or it does not have them.** Windows asks its normal question. SystemLens never answers it, never avoids it and changes nothing about it.
- **Without the rights everything works as before.** They are offered once, when SystemLens is first opened, and later only in the settings and where Windows refused something for want of them.
- **A switch asks Windows at every start.** It is off as delivered. When the question is declined, SystemLens simply opens without the rights.
- **Only an administrator gets the offer.** With any other account Windows would ask for the password of somebody else, and SystemLens would then show and change what belongs to that person. The settings say so, and the notice about another account stays for those who do it anyway.
- **What SystemLens opens does not get the rights.** Links, folders and settings are opened by the desktop of Windows, which has none. The part that records games in the background is not started at all from a window with the rights.
- **The rights end with the window.** No service, task or helper is left behind.

## The risk

SystemLens is not signed and lies in a folder that every program of the same user can write to. A harmful program could change its files and wait for someone to say yes. That is why ADR 13 rejected a helper, and it is still true. It is the same risk as with "Run as administrator" on any program that was unzipped. The page says that the publisher is shown as unknown, and to agree only right after pressing the button or opening SystemLens. Someone who does not want the risk loses only what needs the rights.

## Alternatives

- **A small helper that keeps the rights.** Better in theory, but it needs signing and a protected folder first. ADR 13 lists the conditions.
- **A task or service that skips the question.** That would weaken Windows and was never considered further.
- **Demanding the rights in the program's manifest.** Then nobody could use it without them.

## Consequences

- The names through which copies of SystemLens find each other must be open to copies without the rights. Windows is told so when they are created. All that can be done with them is to wake the window.
- WinGet has a known fault in programs with administrator rights, so finding and updating apps may fail there.
- This was built and tested without ever agreeing to the question on a personal PC. GitHub's machines always have the rights and never ask.
