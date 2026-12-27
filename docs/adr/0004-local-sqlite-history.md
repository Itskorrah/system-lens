# 4. Keep history in local SQLite

Accepted, December 2026.

## Context

Undo has to survive a crash, trends need weeks of readings, and nothing may leave the PC.

## Decision

Use one SQLite database in the user's local app data folder, with `synchronous=FULL`. Readings are summarised per minute, and old rows are removed on a fixed schedule.

## Consequences

- Each step costs a few milliseconds more, because its record reaches the disk before the change happens.
- The native SQLite library is a dependency.
- History starts when SystemLens is first opened. The interface says so and never fills gaps with invented values.
