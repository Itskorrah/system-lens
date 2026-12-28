# 11. A profile is one reviewed change of listed settings

Accepted, December 2026.

## Context

Gaming, work, battery and quiet profiles should switch a few settings together and restore the earlier state when they end. Two questions came first: which useful settings may a normal user change and restore through documented means, and where is it kept that a profile is on.

**What a profile can use.** Documented by Microsoft, for one account, without administrator rights:

| Setting | Source |
|---|---|
| Taskbar button labels, flashing, badges, tips in Start, file name extensions | Already on the list of [ADR 8](0008-change-listed-settings-for-one-user.md) |
| Game Mode (`AutoGameModeEnabled`) | [Registry settings of Windows 11](https://learn.microsoft.com/windows/apps/develop/settings/settings-windows-11). What it does is in [Microsoft's training for games](https://learn.microsoft.com/training/modules/optimize-windows-gaming/4-performance-gaming-features): Windows gives less to background work such as Windows Update and holds back its messages. It is on by default |
| Colours of apps and of Windows, transparency | [Registry settings that Windows 10 and 11 share](https://learn.microsoft.com/windows/apps/develop/settings/settings-common) |

**What stays in Windows Settings, and why.**

| Setting | Reason |
|---|---|
| Screen and sleep times | Documented, and a normal user [may change them by default](https://learn.microsoft.com/windows/win32/power/power-policy-settings). But a PC has one active power plan for everybody, so they are not settings of one account. Changing them would also need a new kind of step |
| Power mode | For the whole PC. Documented for manufacturers only, with no interface to choose one |
| Energy saver | [Described by Microsoft](https://learn.microsoft.com/windows-hardware/design/component-guidelines/energy-saver), but without a way for other programs to turn it on |
| Do not disturb, focus, notifications from apps | No documented way to change them |
| Animation effects | One switch in Windows covers several settings. Parts have a documented interface, but not the switch as a whole, so undo could not be exact |
| Sounds, brightness, refresh rate | No simple documented switch for one account, or they belong to the display |

**What was measured** on a temporary Windows 11 machine at GitHub (version 25H2). If nothing is stored for the colours, Windows treats transparency as off, apps as light and Windows itself as dark. A new account has all three stored, as on, light and light. So "not set" and "as delivered" differ here, and the list names both. The switches in Windows Settings follow the values. The taskbar follows only after `WM_SETTINGCHANGE` with the text `ImmersiveColorSet`. Game Mode is not stored on a new account. Windows' own gaming page of Windows Settings names the same value, but that page does not open on GitHub's edition of Windows, so nobody has seen its switch follow yet.

## Decision

- **A profile is data.** `profiles.json` names settings and choices from `windows-settings.json`, each with what you gain and what it costs. It cannot name anything else, so the limits of ADR 8 hold for profiles too. Four settings were added to that list for this, and can be changed one by one as well.
- **Switching on is one ordinary change**, with one review, one entry in History and one in What changed?. There is no new kind of step.
- **The record of that change is the truth.** Beside it there is only a small mark that says which change belongs to the profile, written before the first setting changes. A profile is on when the mark exists and that change can still be undone. So a crash at any moment, a restart or an update leaves nothing that contradicts itself.
- **What undo needs is written down before each step.** Until now it was saved after it. A crash in between would have lost the original state.
- **Ending looks at each setting by itself.** It puts back exactly what was stored, or removes the value if there was none. A setting that somebody changed since keeps the newer choice, and SystemLens says so. A setting that cannot be put back now, for example because of a new policy, is kept for another try, and the rest still goes back. You can also leave it as it is.
- **One profile at a time.** Going from one to another ends the first completely, which restores your own settings, and only then starts the second. The review shows both. If the first cannot end, the second does not start. Undoing the second does not bring the first back.
- **Undo in History ends the profile**, because it is the same act.
- **Nothing switches by itself.** Reacting to a game or a charger works only while SystemLens is open. A profile that starts but does not end because the app was closed is worse than none. This needs a design of its own.
- **A profile with little to offer says so.** Gaming changes one or two settings on most PCs, and battery saves little. They lead to the places in Windows that do more, and gaming offers to record a session before and after.

## Consequences

- Profiles are small. Without administrator rights and settings for the whole PC, that is honest rather than unfinished.
- The history file has no new table and no new kind of step. Alpha.10 opens it, shows the change and can undo it, except for the four settings it does not know. This was tried. After a crash halfway through switching on, only this version can undo.
- If you choose for yourself exactly what the profile had set, SystemLens cannot see that and puts the earlier state back.
- A mark without a change, or with one that is settled, means nothing and is removed.
- Neither of GitHub's machines has a battery. What the battery profile saves has not been measured.
