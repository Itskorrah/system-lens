# Roadmap

This is an order of work, not a set of dates. What testers report can change it. A feature moves to the app when it works from end to end, with explanation, review, verification and tests. Where a change can be measured, the feature measures before and after, as gaming does.

## In the app now

Overview, activity, storage, clean-up, moving and renaming files, developer folders, Git repositories, package caches, startup apps, installed apps, preinstalled apps, app updates, new apps, app lists, Windows settings, hardware, history, what changed before a problem, gaming sessions with frame rates and what limited them, profiles that switch settings together and back, connection troubleshooting, the state of drivers, a guide to checking system files, ending tasks, services, app priority, who is signed in, app history, and a search over all of it.

## Version 1.1, done

Version 1.1 is about games. Each part came out as an alpha.

1. More to measure: frames on the screen, the graphics card, and what the PC did meanwhile. Done in alpha.1.
2. Record games automatically, off as delivered. Done in alpha.2.
3. Compare with your usual, over time and around a change. Done in alpha.3.
4. What else happened during a stutter. Done in alpha.4.
5. Search that finds every page and setting, also with small typing mistakes. Done in alpha.5.
6. A look of your own beside light and dark. Done in alpha.6.

Then everything that people open Task Manager for, on the Activity page. The owner added this to 1.1 on 29 December 2026.

7. End tasks quickly, real names and icons, and administrator rights for those who want them. Done in alpha.7.
8. Details of each process, and the full view of processor, memory, drives, network and graphics. Done in alpha.8.
9. Services with an explanation, and network use for each app. Done in alpha.9.
10. Who is signed in, app history, priority, processor choice and efficiency mode. Done in alpha.10.

1.1.0 came out on 29 December 2026, after the owner agreed.

## Version 1.2, done

Browsing, installing and uninstalling several apps, more Windows settings, tweaks that say what they cost, Windows features, repairs and DNS servers. 1.2.0 came out on 30 December 2026, after the owner had tried it.

## Version 1.3, done

Real icons for the apps to browse. 1.3.0 came out on 30 December 2026.

## Without a place yet

- Scheduled tasks: what each one is for and who added it. Shown and explained, not switched off.
- A helper with administrator rights. [ADR 13](adr/0013-no-elevated-helper-for-system-files.md) says why there is none and what has to be true first. Until then the whole program can start again with the rights, as [ADR 22](adr/0022-administrator-rights-by-starting-again.md) describes.
- Containers and images beside the other developer folders.
- Profiles that switch by themselves, for example when a game starts, once something can end them while the window is closed.
- Screen and sleep times in a profile. Windows allows it without administrator rights, but they apply to everyone who uses the PC.
- The temperature of the processor, if a safe source appears that does not need a kernel driver.

## Not planned

Registry cleaning, memory or network "boosting", drivers from anywhere but Windows Update and the maker, turning off security features, and anything that sends data from the PC.
