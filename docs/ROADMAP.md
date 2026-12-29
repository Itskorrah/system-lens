# Roadmap

This is an order of work, not a set of dates. What testers report can change it. A feature moves to the app when it works from end to end, with explanation, review, verification and tests. Where a change can be measured, the feature measures before and after, as gaming does.

## In the app now

Overview, activity, storage, clean-up, moving and renaming files, developer folders, Git repositories, package caches, startup apps, installed apps, preinstalled apps, app updates, new apps, app lists, Windows settings, hardware, history, what changed before a problem, gaming sessions with frame rates and what limited them, profiles that switch settings together and back, connection troubleshooting, the state of drivers, and a guide to checking system files.

## Next, in this order

Version 1.1 is about games. Each part comes out as an alpha.

1. More to measure: frames on the screen, the graphics card, and what the PC did meanwhile. Done in alpha.1.
2. Record games automatically, off as delivered. Done in alpha.2.
3. Compare with your usual, over time and around a change. Done in alpha.3.
4. What else happened during a stutter. Done in alpha.4.
5. Search that finds every page and setting, also with small typing mistakes. Done in alpha.5.
6. A look of your own beside light and dark. Done in alpha.6.

Then 1.1.0 comes out, once the owner agrees.

## Without a place yet

- Services and scheduled tasks: what each one is for and who added it. Shown and explained, not switched off.
- A helper with administrator rights. [ADR 13](adr/0013-no-elevated-helper-for-system-files.md) says why there is none and what has to be true first. Frame rates for people without the right to read them wait for the same thing.
- Containers and images beside the other developer folders.
- Profiles that switch by themselves, for example when a game starts, once something can end them while the window is closed.
- Screen and sleep times in a profile. Windows allows it without administrator rights, but they apply to everyone who uses the PC.
- The temperature of the processor, if a safe source appears that does not need a kernel driver.

## Not planned

Registry cleaning, memory or network "boosting", drivers from anywhere but Windows Update and the maker, turning off security features, and anything that sends data from the PC.
