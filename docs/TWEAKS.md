# Tweaks that are left out

SystemLens looked at every tweak of [WinUtil](https://github.com/ChrisTitusTech/winutil), as of December 2026. Most are on the page Windows settings, some under another name. This is the rest, with the reason. [ADR 26](adr/0026-more-settings-and-tweaks.md) gives the rules.

**Cannot be read back or undone reliably**

| Tweak | Reason |
|---|---|
| Recommended results from the Store in search | Works by denying access to a database of the Store. Nothing says which state is normal. |
| Removing Edge or OneDrive by force, removing parts of Windows AI, removing Widgets for everyone | Windows cannot be brought back to exactly what it was. OneDrive can be uninstalled on the page Apps. |
| Clearing what File Explorer remembers about folders | The saved views are gone for good. The setting "Guessing what a folder holds" does the rest without deleting anything. |
| The earlier layout of Start | Uses a hidden test switch of Windows that changes with every version. |
| Tailored experiences, inking and typing personalisation | Nothing says what "not set" means, or several values must fit together. Windows Settings has a switch for each. |
| The new Outlook | Outlook changes the values itself. The switch is in Outlook. |

**Weakens security or stability**

| Tweak | Reason |
|---|---|
| No warning for unsigned remote desktop files | The warning protects against a common attack. |
| Turning BitLocker or Windows Update off | SystemLens only opens the page in Windows Settings. |
| Grouping the services of Windows into fewer processes | Microsoft separated them so that one fault does not take others with it. No gain is proven. |
| Turning IPv6 off completely | Microsoft advises against it. Preferring IPv4 and leaving out tunnels are offered. |
| Sleep state S3 instead of modern standby | Many PCs do not wake up any more. |
| Reserved storage | Windows needs it to install updates on a full drive. |

**Works by blocking or downloading something**

| Tweak | Reason |
|---|---|
| Blocking the servers of Adobe | Works through a list of addresses from a stranger. |
| Blocking the installers of Razer and Logitech | Denies access to folders and stops the drivers of other devices too. "Apps that come with a device" is the clean way. |
| Starting O&O ShutUp10++ | Downloads another tweak program. |

**Does nothing here, or is better elsewhere**

| Tweak | Reason |
|---|---|
| "Consumer features" | Only the editions Enterprise and Education follow it. |
| No lock screen | Only the editions Enterprise and Education follow it. |
| Many services on "manual" | Windows already starts most of them only when needed. No gain is proven. |
| Settings for Brave | Brave has them in its own settings. |
| Ultimate Performance power plan | Hidden on most PCs, and "Best performance" in Windows Settings does nearly the same. No gain outside special workloads is proven. |
| Hiding the clock's calendar and all notifications | Do not disturb in Windows Settings does it without breaking the calendar. |
| Deleting temporary files, Disk Cleanup | On the page Storage, with a review. |
| A restore point before changes | SystemLens keeps the earlier state of each change itself. |
