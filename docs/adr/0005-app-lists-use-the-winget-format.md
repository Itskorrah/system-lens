# 5. App lists use the WinGet format

Accepted, December 2026.

## Context

A list of apps has to survive a move to another PC and should stay useful without SystemLens. It can also come from someone else, so a file must not be able to decide what runs.

## Decision

Lists use version 2.0 of the format that `winget export` writes. SystemLens writes package IDs and the date, and leaves out versions. When reading, it takes package IDs only and gets everything else from the public WinGet catalogue.

WinGet's format can also carry versions, scopes and options for the installer. SystemLens ignores them. An option such as `InitialOverrideArguments` replaces the arguments an installer is started with, which would let a file change what an installer does.

## Consequences

- `winget import` reads our files, and we read files from `winget export`.
- Apps that WinGet does not know, and those it takes from the Microsoft Store, cannot be on a list from SystemLens.
- A list installs the current versions. Someone who needs an exact older version has to use WinGet itself.
- If Microsoft publishes a new version of the format, reading it needs a change here. Until then such a file is refused with a clear message.
