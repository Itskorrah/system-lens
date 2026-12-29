# 23. Uninstall apps through WinGet, by the entry of the app

Accepted, December 2026. It adds to [record 7](0007-remove-apps-for-one-user.md), which stays as it is for the list of preinstalled apps. [Record 25](0025-uninstall-several-apps.md) allows several apps in one review.

## Context

The page Apps showed what is installed but sent people to Windows Settings to uninstall it. A desktop app tells Windows how to uninstall it with a command line in the registry. SystemLens has no step that runs a command line, and [record 2](0002-changes-are-typed-plans.md) says why.

## Decision

- **WinGet runs the uninstaller**, through the same programming interface that installs and updates. SystemLens never reads the command to run it. Looking up the app uses only WinGet's list of this PC, so it needs no internet.
- **The step names an entry, not a command.** `UninstallStep` holds the place and the name of the app's registry key, or the family name of a Store app. WinGet's entry must be exactly the same one. A similar name is not enough.
- **SystemLens looks for itself whether the app is gone.** Many uninstallers start a copy of themselves and end at once. So SystemLens waits up to three minutes until the entry is gone, and otherwise says that the app is still there.
- **Stopping only ends the waiting.** An uninstaller that is cut off leaves a broken app.
- **One app at a time**, because its uninstaller may ask questions.
- **Store apps** are removed for the current user, as in record 7. An app that SystemLens does not know can be uninstalled here, because the user chose it by name instead of from a list of suggestions. Parts of Windows, apps that others need and apps the list keeps for a reason are still refused. A preinstalled app that may be removed takes the way of record 7, which has an undo.
- **Refused as well:** entries that call themselves a system component, that say they cannot be removed, or that name no uninstaller.

## Consequences

- There is no undo, and the review says so.
- The uninstaller belongs to the publisher. SystemLens cannot say what it deletes or leaves behind.
- Without WinGet, desktop apps cannot be uninstalled here. The button for Windows Settings stays for that.
- Version 1.1.0 and older list a record with this step as unreadable and keep it.
