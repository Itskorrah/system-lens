# 28. Real icons for the apps to browse, inside SystemLens

Accepted, December 2026. It replaces the earlier choice to show no company logos on the page Get apps.

## Context

Every card showed the sign of its category, so forty cards looked the same. People recognise an app by its icon long before they have read its name.

## Decision

- **The icons come with SystemLens.** They are files inside the program. Nothing is downloaded while you look through the list, so nobody learns what you look at.
- **Only the app's own icon.** The logo of its company, a similar app or a drawing by someone else does not count. An app without a good icon keeps the sign of its category.
- **The icon says which app it is, and nothing more.** Icons belong to their makers, and the page says so. They are not used in the look of SystemLens or to advertise it.
- **Every source is written down** in [the list of sources](../../src/SystemLens.App/Assets/Apps/ICON_SOURCES.md), which is also in the download. A maker who objects gets their icon changed or removed.
- **One size, 64 by 64 pixels.** That is sharp up to a display scale of 250 percent. A dark icon gets a white background instead of a second file for the dark look.

## Consequences

- The program grows by about one megabyte.
- An icon can become outdated when its maker changes it. Nothing checks that.
- A new app on the list needs an icon, or a place among the exceptions in the test.
- Search results from the whole WinGet catalogue have no icons, because they would have to be downloaded.
