# Roadmap

This is an order of work, not a set of dates. What testers report can change it. A feature moves to the app when it works from end to end, with explanation, review, verification and tests. Where a change can be measured, the feature measures before and after, as gaming does.

## In the app now

Overview, activity, storage, clean-up, moving and renaming files, developer folders, Git repositories, package caches, startup apps, installed apps, preinstalled apps, app updates, new apps, app lists, Windows settings, hardware, history, what changed before a problem, gaming sessions with frame rates and what limited them, profiles that switch settings together and back, connection troubleshooting, the state of drivers, and a guide to checking system files.

## Next, in this order

1. **Version 1.0.** What is still missing is in [Before 1.0](BEFORE_1.0.md), sorted by the harm it could do. The next step is a round of tests by people, and fixes for what they find.

## Without a place yet

- Services and scheduled tasks: what each one is for and who added it. Shown and explained, not switched off.
- A helper with administrator rights. [ADR 13](adr/0013-no-elevated-helper-for-system-files.md) says why there is none and what has to be true first. Frame rates for people without the right to read them wait for the same thing.
- Containers and images beside the other developer folders.
- Profiles that switch by themselves, for example when a game starts, once something can end them while the window is closed.
- Screen and sleep times in a profile. Windows allows it without administrator rights, but they apply to everyone who uses the PC.
- Temperature sensors, if a safe source exists that does not need a kernel driver.

## Not planned

Registry cleaning, memory or network "boosting", drivers from anywhere but Windows Update and the maker, turning off security features, and anything that sends data from the PC.
