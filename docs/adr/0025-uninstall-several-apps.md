# 25. Uninstall several apps, one after another

Accepted, December 2026. It replaces one line of [record 23](0023-uninstall-through-winget.md), "one app at a time". Everything else there stays.

## Context

Record 23 allowed one app for each review, because an uninstaller may ask questions. Clearing out a PC then means the same review again and again.

## Decision

- **One review can hold several apps.** It lists every one, and says which come back with undo and which do not.
- **They run strictly one after another.** The next uninstaller starts only when the entry of the last app is gone, or after the three minutes of record 23. Two uninstallers never ask at the same time.
- **Each app is its own step.** A preinstalled app that may be removed keeps the step of record 7 with its undo. All others get the step of record 23. One that fails or is refused does not stop the rest.
- **It always keeps its review**, also with the switch of [record 24](0024-install-in-one-click.md).

## Consequences

- An uninstaller that waits for an answer holds up the others for up to three minutes.
- Undo of such a record brings back only the preinstalled apps, and the record says so.
