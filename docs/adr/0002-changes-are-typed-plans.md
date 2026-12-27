# 2. Changes are typed plans, not commands

Accepted, December 2026.

## Context

Many Windows utilities run scripts or command lines. The user cannot see what will happen, and the tool cannot verify or undo it. A general "run this as administrator" helper is also a gift to an attacker.

## Decision

A change is a list of typed steps, such as `RecycleStep`. Each type has one handler that can observe, refuse, execute, verify and restore. The user approves a fingerprint of the whole plan, and the executor runs only that. There is no step that runs a command line or a script.

If elevation is added later, it will be a separate process that accepts only these typed steps and checks them again itself.

## Consequences

- Each new kind of change needs a new step type, a handler and tests. This is slower, on purpose.
- Previews, records and undo work the same way for every feature.
- Some things other tools do with a script will not be possible until there is a proper handler.
