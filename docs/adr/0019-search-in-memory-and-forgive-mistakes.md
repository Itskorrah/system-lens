# 19. Search in memory, by everyday words, and forgive small mistakes

Date: 2026-12-29. Status: accepted.

## The question

SystemLens has 13 pages, and many of them have tabs. People do not know what a thing is called here, type "blue screen" or "bloatware", and make typing mistakes. How does search lead them to the right place, also among their own games and apps?

## Decision

- **Everything with a place of its own has an entry**: each page, tab, view and part of the settings, each Windows setting and each explanation. A test opens all entries and fails when a tab or a part of the settings is not reached, so a new one cannot be forgotten.
- **Everyday words are written by hand** beside each entry. A second test holds queries that people type, with the place each must lead to.
- **The place of a word counts first**: in the name, then in the everyday words, then in the longer text. How well it fits counts second: the whole word, its beginning, a part of it, and last a word with a typing mistake.
- **Mistakes** are a wrong, missing, extra or swapped letter. One is allowed from four letters on and two from seven on. Shorter words are too much alike. Longer texts are not searched for mistakes.
- **All words must fit.** Only when nothing has them all, the entries with the most of them are shown, if that is at least half. Words such as "why", "my" and "how" are left out.
- **Games, sessions and apps of the PC** are read again each time the search opens, beside it, so typing never waits. They are held in memory only. At most three of each kind are shown while something else fits as well, so that they do not push out the pages.
- **A search result only opens a place.** It never changes a setting.

## Alternatives

- **A search library or the full text search of SQLite.** Both are made for many long documents. Here are a few hundred short names, and SQLite finds no typing mistakes.
- **Windows Search.** It does not know the parts of SystemLens, and it can be switched off.
- **Matching letters in order**, as editors for programmers do. It finds something for nearly every input, which is confusing when the right answer is that there is nothing.
- **Files.** They are found with a scan on the Storage page. Reading all names each time the search opens would take too long.

## Consequences

- The everyday words are English, like the rest of the app.
- What SystemLens calls a thing and what people call it can still differ. The remedy is one more word in the list and one more line in the test.
