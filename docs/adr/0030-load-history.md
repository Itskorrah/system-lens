# 30. One load history for advice and incidents

Status: accepted, January 2027

## Context

The hardware advisor needs weeks of load to say whether an upgrade would help. The flight recorder needs the same values around a problem. `MinuteRecord` holds four averages, which hide a single full thread, slow requests and a full graphics card.

## Decision

`LoadRecord` holds one minute in detail. It has averages, peaks, the busiest thread, the share of readings with one full thread, the speed of the processor, the slowest disk reading and the memory of the graphics card. It also says how much of the minute was really watched. The window writes it while it is open. The background part writes it when the user has switched the recorder on. Where both saw a minute, the one that saw more stays. Minutes are kept for 30 days.

The table is added without a new schema version, so an older version can still open the file.

## Consequences

Advice can only speak about minutes that were recorded, and has to say how many there were. Thirty days take about 6 MB. Names of programs are not part of this table.
