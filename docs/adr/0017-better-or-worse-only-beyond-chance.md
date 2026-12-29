# 17. Say better or worse only beyond chance

Date: 2026-12-29. Status: accepted.

## The question

No two sessions of a game are the same. If SystemLens called every difference better or worse, it would send people after faults that do not exist and credit changes that did nothing.

## Decision

- A verdict needs at least three earlier sessions of the same game on the same PC. Their spread says what is normal.
- The spread within both groups is pooled, and a difference counts when it is larger than Student's t distribution allows by chance. The average, the slowest 1% and the stutters a minute use 95%. These three alone decide the sentence at the top. All other numbers use 99%, because there are dozens of them.
- A difference must also be large enough to matter, however steady the sessions were. A few percent is never a verdict.
- Numbers without a good direction, such as a clock speed, are "higher than normal" or "lower than normal".
- Counts that grow with the length of a session, such as the number of stutters, are not compared.
- Sessions that the display or a frame rate limit held back do not stand beside free ones. Where enough free ones remain, the others are left out, and the page says so. Otherwise there is no verdict.
- Different games are shown side by side and never judged.
- The page says "after", never "because of". It lists what else changed between the sessions.

## Alternatives

- **A fixed limit**, such as 5%. It is too strict for a steady game and too loose for an uneven one.
- **Comparing single sessions only.** Two sessions cannot show how much a game varies by itself.
- **A stricter test for many numbers at once.** With three sessions a side it would find almost nothing. The three deciding numbers and the stricter limit for the rest are the middle way.

## Consequences

- With three sessions, only a large difference shows. The page says so.
- About one deciding number in twenty is outside its range by chance. A trial with random sessions in the tests keeps it near that.
- Sessions are seldom independent. A slow drift, such as a warmer season, can look like the effect of a change.
