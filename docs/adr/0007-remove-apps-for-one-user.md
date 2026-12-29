# 7. Remove preinstalled apps for one user, from a list of known apps

Accepted, December 2026.

## Context

SystemLens lets people remove apps that came with Windows or a new PC, and get them back. Four things had to be settled from Microsoft's documentation and by trying it on GitHub's temporary machines.

**Removing.** [`PackageManager.RemovePackageAsync`](https://learn.microsoft.com/uwp/api/windows.management.deployment.packagemanager.removepackageasync) removes a package for the current user and needs no administrator rights. It closes the app, and cannot be stopped once it has started. Removing for everyone, reading which apps Windows gives to new accounts, and stopping it from doing so all need those rights.

**Data.** The app's own data is deleted. The options that keep it are meant for [development packages and virtual desktops](https://learn.microsoft.com/uwp/api/windows.management.deployment.removaloptions).

**Telling packages apart.** Windows says whether a package is a framework, a resource, a bundle or an optional part, and whether it is signed as part of Windows. That is not enough. App Installer and Windows Security cannot be removed, but carry the signature of ordinary Store apps. PowerShell shows a "non-removable" mark, but the documented programming interface has none. Nothing at all says that Print Screen opens the Snipping Tool, or that games sign in through an Xbox app.

**Getting an app back.** There are three ways:

- **The copy that Windows keeps.** Removing an app for one user [does not take it off the drive](https://devblogs.microsoft.com/insidemsix/remove-is-not-uninstall/) while Windows provides it to new accounts or someone else uses it. [`RegisterPackageByFamilyNameAsync`](https://learn.microsoft.com/uwp/api/windows.management.deployment.packagemanager.registerpackagebyfamilynameasync) sets it up again, without the internet, an account or an agreement.
- **The Microsoft Store app**, opened on the page of that app through its [documented address](https://learn.microsoft.com/windows/apps/develop/launch/launch-store-app). It uses the internet, and Microsoft may ask the user to sign in.
- **The Microsoft Store as a source in WinGet.** It works only after accepting Microsoft's terms of transaction, and it sends the region of the PC.

## Decision

- **Only apps on a list are offered.** `preinstalled-apps.json` says for each app who makes it, what it does, what stops working, what data is lost and its Store page. An app that is not on the list is shown as unknown and never offered. The same check runs again when the change is made, so a plan cannot name anything else.
- **An app gets on the list as removable** only if its Store page was checked and still offers it, nothing in Windows or other apps is known to open it, and Microsoft does not advise against removing it. Otherwise the list gives the reason to keep it. Apps that open common files, such as Photos and Notepad, stay for that reason.
- **The list is matched to the PC by what is installed**, not by a table of Windows versions, because versions, regions and PC makers all differ.
- Windows is asked again on the spot. Parts of Windows, shared parts, apps that another app depends on and packages with a problem are left out.
- **Undo uses the copy that Windows kept.** If there is none, SystemLens says so and has a button that opens the app's page in the Microsoft Store.
- **The Store source in WinGet is not used.** SystemLens never accepts an agreement for someone who did not ask for that ([record 24](0024-install-in-one-click.md)), and the kept copy covers the usual case without the internet.
- Administrator rights are not requested, so SystemLens cannot stop Windows from adding an app again. The review says that this can happen.

## Consequences

- Undo brings back the app and not its data. The review says what is lost for each app, and an undone step reads "Installed as new".
- The kept copy can be older than the version that was removed. The Store updates it later.
- Removing an app may free no space.
- Windows does not say who installed an app, so one the user chose looks the same as one that came with the PC. The page says so.
- The list needs care. Store pages disappear, and Windows starts to use apps it did not use before. Look through it before each larger release.
- The step type is new, so versions before alpha.7 cannot read a history that contains it.
