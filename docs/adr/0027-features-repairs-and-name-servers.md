# 27. Windows features, repairs and DNS servers, without commands

Accepted, December 2026. It replaces the part of [record 13](0013-no-elevated-helper-for-system-files.md) that says SystemLens repairs nothing, and the rule that network settings are only read. There is still no helper and no command line.

## Context

Record 13 left the repair of Windows to the user, because it needed a helper with administrator rights and a program that writes text for people. [Record 22](0022-administrator-rights-by-starting-again.md) has since given SystemLens the rights in another way. Part of the work also has functions that programs may call. People look for these repairs, and find scripts that reset more than needed and cannot go back.

## Decision

**Three new kinds of step.** Each names an entry of a list that comes with SystemLens: a feature, one of four repairs, or a choice of DNS servers. All go through the review, and none can carry a command, a path or an address. They need the rights of record 22, apart from the repair of WinGet.

**Windows features** go through the functions of DISM (`DismEnableFeature`, `DismDisableFeature`). Without the rights, the state comes from `Win32_OptionalFeature`. Undo turns exactly those parts back that the step changed, so what another program had turned on stays. SystemLens never restarts Windows. It says when a restart is needed.

**Repairs**

| Repair | How | Undo |
|---|---|---|
| Network | Automatic address, gateway and DNS for connected adapters made of hardware, proxy off, lookups cleared, lease renewed. Through Windows' management interface and network functions. | Yes, the earlier values |
| Windows Update | Its services stop, three folders get another name, the services start. This is what Microsoft describes for doing it by hand. Refused while an update waits for a restart. | Yes, the old folders get their names back |
| Windows files | `DismCheckImageHealth`, and `DismRestoreImageHealth` only if something is damaged. | No, and the review says so |
| WinGet | App Installer is registered again from the copy on the PC. | Not needed |

**DNS servers** are set for one adapter, for IPv4 and IPv6, with `SetInterfaceDnsSettings`. SystemLens then asks the new servers for one name of Microsoft. If none answers, it puts the earlier ones back by itself. It leaves the adapter alone if a policy sets the servers, or if Windows Settings holds servers for one Wi-Fi network or encrypted DNS, because a change would have no effect or lose something. It warns about a VPN.

## What is left out

- **`sfc /scannow`.** The function that checks a system file is gone from Windows 11, so only the command is left. The page explains it, as before.
- **The Winsock catalogue and `netsh int ip reset`.** There is no function for them. The page leads to Windows' own network reset.
- **Registering dozens of old libraries again, removing update policies and changing the rights of services.** Scripts do that for Windows Update. It can break a managed PC and cannot be undone.
- **Encrypted DNS.** Windows Settings has a switch for it.
- **The Windows ISO tool of WinUtil, automatic sign-in and an SSH server.** They are a different kind of tool or weaken security.

## Consequences

- An unsigned program with administrator rights can now do more. Record 22 describes that risk, and it stays the user's choice each time.
- The old folders of Windows Update use space until the next reset.
- DNS servers of a stranger learn which names are looked up. The page says who that is for every choice.
- Temporary machines test one feature, DNS, the network with DNS and a proxy, Windows Update and WinGet for real. They do not test a fixed address, a damaged store, Hyper-V, a VPN or Wi-Fi.
- Older versions of SystemLens cannot read these entries in the history.
