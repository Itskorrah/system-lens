# Design system

SystemLens should feel like a well-made instrument: calm, exact and easy to read. Colour and type carry meaning, not decoration.

## Tokens

Colours are brushes in `Theme/Light.xaml` and `Theme/Dark.xaml`. Both files define the same keys. Use `DynamicResource`, never a literal colour in a view.

| Key | Use |
|---|---|
| `Window`, `Surface`, `Raised` | Frame, page, and fields or overlays |
| `Ink`, `InkMuted`, `InkFaint` | Main text, supporting text, captions |
| `Line`, `ControlLine` | Dividers, control borders |
| `Accent`, `OnAccent`, `AccentSoft` | Petrol. Selection, the main action, live readings |
| `Attention`, `Opportunity` | Findings only, always with an icon and a word |
| `Kind.*` | File kinds in the storage map, always with a legend |

A test checks text contrast in both themes: at least 4.5 to 1, or 3 to 1 for captions on highlighted rows.

## Type

- **Bahnschrift** for page titles and readings. It is the DIN-style face that ships with Windows, and it gives numbers the look of an instrument.
- **Segoe UI Variable Text** for everything else.
- Numbers in columns use tabular figures and align right.
- Sentence case everywhere.

## The dotted underline

A dotted underline means "this can be explained". It looks and works the same everywhere and opens the panel on the right. Use the `Term` style with a topic id. Do not use a dotted underline for anything else, and do not use question-mark icons.

## Layout

- Navigation on the left, content in the middle, explanation on the right. Below 1060 pixels the explanation covers the page instead of squeezing it.
- Group with space and hairlines. No cards inside cards.
- Page margin is 28 left and 24 right. Everything aligns to the left edge of the title.
- Tabs of a page are underlined. A choice inside a tab uses `ViewChoice`, which is filled, so the two levels do not look the same.
- Tables for things people compare. Rows are 30 pixels high.
- In a column of counts, use `CellFound`. "None" steps back so that the rest stands out. "Unknown" does not step back.
- One filled button per view, for the main action.

## Behaviour

- Anything that changes the PC opens the review. Its button names the act, such as "Move 7 items to Recycle Bin", never "OK".
- Loading says what is being read. Empty states say why they are empty and what to do. Errors say what happened and what still works.
- Everything works from the keyboard: Ctrl+K searches, Ctrl+1 to Ctrl+9 and Ctrl+0 open the first ten pages, Escape closes the top layer and returns to where you were.
- In a table, the arrow keys move, Tab leaves, and Space or Enter presses the one button or box in a row. Up from the first row reaches the headings, where Space sorts. `TableKeys` does this for every table.
- When a table is too narrow, hide its least useful columns with `TableKeys.HideWhenNarrow`. Do not let values shrink to dots.
- When a selection shows an explanation below a table, use `TableKeys.KeepSelectionInView`, so the row stays visible as the table gets shorter.
- `DayStrip` draws one column for each day, problems above the line and changes below. It works with the arrow keys and always stands above a table with the same entries.
- `FrameChart` draws the average of each second as a line and its longest frame as a bar. Two charts that are compared share one scale.
- A state that lasts, such as a profile that is on, shows above Settings on the left on every page and leads to where it ends.
- A reading that does not exist says "Missing", never 0 and never a dash alone.
- No decorative animation.

## Words

Plain words and short sentences. Name things as people know them. State a cost as clearly as a benefit. Never alarm. A finding says "This PC lost power 3 times in 30 days", not "Critical stability risk".

## Check your work

`--demo --capture <folder>` draws every screen in both themes and at small, large and 200% sizes. Add `light`, `dark`, `small`, `large` or `highdpi` after the folder to draw only that part, so that several runs can share the work. Look at the pictures before you commit.
