# 20. Three colours of your own, and the app works out the rest

Date: 2026-12-29. Status: accepted.

## The question

Some people want colours of their own, or larger text. The light and dark looks each have about thirty colours that are tuned to each other. How much should people choose, and what happens when a choice cannot be read?

## Decision

- **A third look beside light and dark, called Custom.** The other two stay exactly as they are.
- **Three colours: accent, background and text.** The greys between background and text follow from these two, in the proportions of the light and dark looks. Whether the background counts as light or dark decides which of the two gives the colours for problems and file kinds.
- **What SystemLens works out can always be read, if the chosen text can.** Supporting text, links and warnings move towards the text, or towards black or white, until they reach 4.5 to 1. Text on a button in the accent colour is black or white, whichever reads better.
- **A choice that is hard to read is allowed, with a warning.** It gives the contrast as the Web Content Accessibility Guidelines measure it, at the place where it is lowest. The warning itself has a colour that can be read.
- **Text that cannot be read at all is not shown.** Below 2 to 1 it becomes black or white, and the warning says so. Otherwise nobody could find the way back.
- **Text size enlarges everything**, from 90 to 150 percent. If only the letters grew, they would be cut off in tables and charts.
- **The whole window is the preview.** Every change shows at once, and a small sample beside the controls shows what matters most. A change takes about 14 milliseconds to show on one PC.
- **One reset button.** It goes back to the light or dark look, whichever is closer, and to the usual text size.
- **Contrast themes of Windows still come first.** Only the text size stays then, because they set none.

## Alternatives

- **All thirty colours.** Few people would get them right, and each new colour in the app would be missing from every look that someone made.
- **Only an accent.** Simple, but it does not help people who read better on cream or on dark blue.
- **Forbidding colours that are hard to read.** People see differently, and some know what they want. A warning is enough, except where nothing can be read.
- **The colour window of Windows.** It shows a colour only after it was confirmed.
- **Other fonts.** Widths in tables and charts are tuned to Segoe UI.

## Consequences

- The file kinds in the storage map keep their colours, so that the legend stays the same. On a background of one of these colours, that kind is hard to see.
- At 150 percent, a small window shows less at once and scrolls more.
- One look can be kept, not several.
