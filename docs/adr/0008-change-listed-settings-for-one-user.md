# 8. Change Windows settings for one user, from a list of documented settings

Accepted, December 2026. [Record 26](0026-more-settings-and-tweaks.md) later allowed settings for the whole PC, undocumented values with a mark, and tweaks in the groups "Recommended" and "Advanced".

## Context

SystemLens lets people see and change settings of the taskbar, File Explorer, privacy, notifications and power. Before that, these questions had to be answered from Microsoft's documentation. Where the documentation is silent, a temporary Windows 11 machine at GitHub (version 25H2) was asked.

**Which settings are documented for one user.** Microsoft lists registry values in its references for [Windows 11](https://learn.microsoft.com/windows/apps/develop/settings/settings-windows-11) and for [Windows 10 and 11](https://learn.microsoft.com/windows/apps/develop/settings/settings-common). The [folder options](https://learn.microsoft.com/openspecs/windows_protocols/ms-gppref/3c837e92-016e-4148-86e5-b4f0381a757f) are in the Group Policy reference, and four privacy values in the guide to [connections from Windows to Microsoft](https://learn.microsoft.com/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services). The numbers for search on the taskbar come from [Microsoft's own configuration module](https://github.com/microsoft/winget-dsc/blob/main/resources/Microsoft.Windows.Developer/Microsoft.Windows.Developer.psm1).

- The Windows 11 reference shows taskbar values as if each had a key of its own, with names that start with `SystemSettings_`. Those names belong to backup. The value itself is a number directly under `Explorer\Advanced`, as Microsoft's module writes it and the test machine confirmed.
- [`SHGetSetSettings`](https://learn.microsoft.com/windows/win32/api/shlobj_core/nf-shlobj_core-shgetsetsettings) can change some folder options, but it cannot put "not set" back. So the values are written directly.

**What only Windows Settings can change.**

| Setting | Reason |
|---|---|
| Widgets button | The value is documented, but Windows refuses other programs that write it |
| Hiding the taskbar automatically | Kept in a block of data that is not documented |
| Advertising ID | Documented only for the whole PC and as a policy |
| Diagnostic data, power mode | For the whole PC |
| Screen and sleep times | There is [one active power plan](https://learn.microsoft.com/windows/win32/power/power-policy-settings) for the PC, not one for each user. The times and their defaults are read and shown |
| Notifications from apps, do not disturb | No documented way to change them |
| Turning online speech recognition on | It means agreeing that voice data goes to Microsoft. Turning it off is offered |

**What "not set" means.** Most values do not exist until someone chooses. The default comes from the documentation and was compared with the switch in Windows Settings on the test machine.

**How a policy shows.** Group Policy writes to known values under `Policies` keys, for the PC or the user. Each has a number that leaves the choice to the user. Device management writes to [`PolicyManager\current`](https://learn.microsoft.com/troubleshoot/mem/intune/device-protection/troubleshoot-update-rings), for the device or the user's ID. For power, `PowerSettingAccessCheck` answers.

**When a change shows.** Measured by writing one value and looking:

| Setting | What it takes |
|---|---|
| Alignment, search, task view button | Nothing more |
| Taskbar button labels | [`WM_SETTINGCHANGE`](https://learn.microsoft.com/windows/win32/winmsg/wm-settingchange) with the text `TraySettings` |
| File name extensions, hidden files | The same message with `ShellState`, for windows that are already open |
| Most others | The switch in Windows Settings follows. When Windows acts on it was not measured |
| Colour for compressed files, slow charging message | Not seen. The first needs such a file on screen, the second a PC that charges over USB |

Restarting Explorer was never needed.

## Decision

- **A step names a setting and a choice from `windows-settings.json`.** It never names a place in the registry. The list is looked up again when the step runs, so an edited plan cannot write anything else. A test spells out every value that can ever be written.
- **A setting gets on the list as changeable** only if Microsoft documents where it is kept for one user, it needs no administrator rights, and it does not weaken security. Windows was seen to follow all but the two named above, which rest on the documentation alone. SmartScreen and the display of protected system files are left out for that last reason. Settings whose documentation contradicts itself are left out as well.
- **SystemLens changes nothing it does not fully understand.** A policy that decides, a policy that cannot be read, another type of data, an unknown number or an older Windows all lead to "leave it alone", with the reason. This is checked for the review and again just before the change.
- **Undo puts back the exact earlier number, or removes the value if there was none.** Keys that were made for it are removed too, if nothing else uses them by then. Undo refuses if someone changed the setting in between or a policy has taken over.
- **There is no "recommended" and nothing is preselected.** The page shows what each choice changes, and for privacy what it stops and what it does not.
- SystemLens tells the taskbar or File Explorer about a change where they need it. It never restarts them.

## Consequences

- The value that the policy for search on the taskbar writes is not in Microsoft's documentation. SystemLens looks for `SearchOnTaskbarMode` and for the documented device management policy. If the first name is wrong, a PC managed only through Group Policy could show the setting as free. A change there would have no effect, and nothing else would break.
- Someone may manage a PC by writing a user's values directly, for example with a script. Nothing marks such a value, so SystemLens shows it as chosen.
- Windows Backup can carry some of these settings to other PCs with the same account. The review says so.
- Values and defaults can change with Windows. Look through the list with each yearly version. The test on Windows 11 sets, checks and undoes every choice.
- The step type is new, so versions before alpha.8 cannot read a history that contains it.
