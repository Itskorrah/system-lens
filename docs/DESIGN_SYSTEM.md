# Design system

SystemLens should feel like a well-made instrument: calm, exact and easy to read. It is black and white, with one accent. Colour and type carry meaning, not decoration.

## Tokens

Colours are brushes in `Theme/Light.xaml` and `Theme/Dark.xaml`. Both files define the same keys. Use `DynamicResource`, never a literal colour in a view.

| Key | Use |
|---|---|
| `Window`, `Surface`, `Raised` | Frame, page (#0F0F11 in the dark theme), and fields or dialogs |
| `Note`, `Hover` | The background of a notice, and of what the pointer is on |
| `Ink`, `InkMuted`, `InkFaint` | Main text, supporting text, captions |
| `Line`, `ButtonLine`, `ControlLine` | Dividers, edges of buttons, edges of fields and boxes |
| `Measure` | Charts, bars and progress. Neutral, because a reading is not a selection |
| `Accent`, `OnAccent` | Indigo #606ACC. The main button and what is selected, nothing else |
| `AccentInk` | A shade of the accent for links, small icons and the focus ring. #606ACC is too dark for small text on a dark page |
| `AccentSoft` | The background of a selected row |
| `Attention`, `OnAttention` | Problems and permanent deletion, always with an icon or a word |
| `Opportunity` | A third colour where one is needed: something could be better, or is slow |
| `Done` | The small check mark. Never an area, a button or text. It is the only green |
| `Kind.*` | File kinds in the storage map, always with a legend. None is green |

The greys have no tint. Never show a meaning by colour alone.

**The Custom look** has three chosen colours, and `CustomLook` works out the others from them. A new key needs a line there as well. Its text size is the transform `TextScale` around the whole window, so never set a size in screen pixels. See [ADR 20](adr/0020-three-colours-of-your-own.md).

**Contrast themes of Windows** come before the light, dark or custom choice. `ContrastColors` puts the colours of the theme in place of all of these, and only the file kinds in the storage map keep theirs. There, text has one colour, every edge can be seen, and `SelectedLine`, which is transparent otherwise, draws an outline around what is selected. `Track`, the empty part of a bar, must differ from `Measure`. A new colour has to be added to `ContrastColors` as well, or a test fails.

Tests check all of this in both themes: text contrast of at least 4.5 to 1, or 3 to 1 for captions on highlighted rows, 3 to 1 for marks and edges of fields, greys without a tint, and no green besides `Done`. The seven file kinds and grey were chosen by calculation, so that any two stay apart, also for people who see red and green alike.

## Type

- **Segoe UI** for everything, in Regular, and SemiBold for titles and large readings. It is the font of Windows, so it is not bundled. Use `TextFont`, and `AppFont` in controls that draw their own text.
- **Geist Mono** (`CodeFont`) only for commands and code.
- Geist Mono comes with the app as a plain file, because WPF does not handle variable fonts well. Consolas steps in if it cannot be loaded.
- Numbers in columns and live readings use tabular figures, so nothing jumps. Columns align right.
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
- Corners: 8 pixels for buttons, fields and notices, 12 for dialogs, 6 for rows. Windows are solid, never see-through.
- A reading that has too little room gets smaller, so its unit is never cut off.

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

`--demo --capture <folder>` draws every screen in both themes and at small, large and 200% sizes. Add `light`, `dark`, `custom`, `small`, `large` or `highdpi` after the folder to draw only that part, so that several runs can share the work. Look at the pictures before you commit. Beside each picture, `cut-off-<name>.txt` lists text that did not fit. An empty file is good. Long names that show in full when you point at them are fine.
