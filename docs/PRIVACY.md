# Privacy

SystemLens has no account, no telemetry and no advertising. Its developers receive nothing from your PC.

**This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.**

Last changed on 30 December 2026. The [history of this page](https://github.com/Itskorrah/system-lens/commits/main/docs/PRIVACY.md) shows every earlier version.

## When it uses the internet

Only after you press the button for it. Nothing is repeated in the background, and SystemLens does not look for a new version of itself.

| What you do | Who is contacted | What they can see |
|---|---|---|
| Look for apps or updates, or open an app list | Microsoft, through WinGet, the package manager in Windows. It downloads its catalogue, and details of the apps in question. | Your internet address, and which details were asked for. What you type into the search stays on your PC. |
| Install or update an app | The address that the publisher of the app gave to the catalogue | Your internet address, and that you download this app |
| Put back a removed app | Nobody. Windows uses its own copy. | Nothing |
| Test the connection | Your router, your name servers, Windows' own test page at Microsoft, and your proxy if one is set. Only if a step fails, also a public server of Cloudflare. | Your internet address and the time. The page lists every address and what it gets to see before you start. |
| Choose DNS servers for a network adapter | The servers you chose. SystemLens asks them for one name of Microsoft to see whether they answer. From then on, Windows asks them for every name that your programs open, until you change it back. | Your internet address, and those names. The page says who runs each server. |
| Turn on a Windows feature, or repair Windows files | Microsoft, if Windows needs files that are not on the PC. It downloads them from Windows Update. | Your internet address, and which files were asked for |
| Reset the network | Your router, for a fresh address | That the PC asks for one |
| Search online for a running program | Your browser opens DuckDuckGo | The name of the program |
| Click a link | Your browser, Windows Settings or the Microsoft Store opens it | What they see on any visit |

These services have privacy policies of their own: the [Microsoft privacy statement](https://privacy.microsoft.com/privacystatement) covers WinGet, the Store and the test page, and the [Cloudflare privacy policy](https://www.cloudflare.com/privacypolicy/) the public server. WinGet is part of Windows and can send usage data to Microsoft by itself. An app that you install follows the policy of its publisher, not this one.

## What stays on your PC

Everything SystemLens saves is in `%LOCALAPPDATA%\SystemLens`:

- each change it made, with the names and places of the items and what undo needs. That includes the tasks you ended, which publishers' agreements were accepted for you, and the addresses, DNS servers and proxy switch from before a network reset
- readings of how busy the PC was, and free space over time
- the names and versions of your apps, your startup entries and a list of Windows settings, to show what changed. Changes are kept for 30 days.
- if you switch on app history: the names of the apps that ran each day, with their processor time and how much they read and wrote, for 30 days. It is off until you want it
- game recordings that you started. After 30 days only their results stay, unless you keep one in full
- with a recording, the names of other apps that were busy during a stutter, for 30 days or as long as you keep the session in full. The page lists them
- if you switch on automatic recording: which games you play, when and for how long, and what you answered about a program
- your choices in SystemLens

You can turn off and erase the record of changes on the PC and the app history, and erase recordings, in Settings. Deleting the folder removes everything, including what undo needs.

An app list is saved only where you choose. It holds package names and the date, so it shows which apps you use.

The details of a running process include its command line and account. SystemLens reads them when you open the details, shows them and does not save them. The names of the people who are signed in are shown on the view Users and not saved either.

With administrator rights, SystemLens adds up how much each app sends and receives while you look at the list of apps. It looks at sizes, not at contents, keeps no addresses and saves nothing of it.

SystemLens does not read serial numbers, the name of your Wi-Fi, window titles or web history. The [safety model](SAFETY_MODEL.md#privacy) says in detail what it reads and when it opens a file.

## Questions

Open an [issue](https://github.com/Itskorrah/system-lens/issues), without personal details, because everyone can read it. For something confidential, use the [private form](https://github.com/Itskorrah/system-lens/security/advisories/new).
