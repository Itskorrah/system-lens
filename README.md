# SystemLens

SystemLens shows you what your Windows PC is doing, explains it in plain language, and lets you change things with a preview first and an undo after. Where there is no undo, it says so before you confirm.

It runs entirely on your PC. There is no account and no telemetry. It uses the internet only when you look for apps or updates, use an app list, install something, or test your connection.

> It is new software that can move your files, so keep a backup of anything you cannot replace. [What is verified](docs/FEATURE_MATRIX.md) and [what it cannot do](docs/KNOWN_LIMITS.md). The builds are not digitally signed.

![The overview page, with findings, live readings, the busiest apps and drives](docs/images/overview-light.png)

*Every screenshot shows the built-in demo, which is a made-up PC.*

## What it does today

- **Overview.** Runs 12 checks on real evidence, such as crashes, drive health, memory pressure and a display running below its best refresh rate. Each finding shows what was seen, how sure it is, and how to check it yourself. A finding you do not want to see can be hidden, and shown again. There is no health score.
- **Activity.** Processor, memory, disk, graphics and network, live and for the last 24 hours, and each processor thread, drive and graphics card by itself. Processes are grouped by app, tell where they come from, and one key ends what hangs. Services are explained in plain words and can be started and stopped. You can also change the priority of an app, and see who is signed in.
- **Storage.** Scans a drive and shows it as a map and a table. Counts hard links once, separates online-only files, finds the largest files, and finds duplicates by comparing full content. You can rename items or move them to another folder or drive. Names and free space are checked first, and nothing is ever replaced. Deleting uses the Recycle Bin. Where Windows has none, as on USB sticks, you can delete permanently after a separate warning.
- **For developers.** Shows which Git repositories hold work that exists only on this PC, what `node_modules`, build output and Python environments cost, and which projects use the npm, pip, NuGet and similar caches. Repositories are only read, and Git is never started.
- **Clean up.** Measures known leftovers and says what you lose by removing them. Nothing is preselected. Items go to the Recycle Bin.
- **Startup apps.** Turns startup entries on or off, the same way Task Manager does.
- **Apps.** What is installed, with a way to uninstall it, and which apps have a newer version in the WinGet catalogue. You choose which to update and review them first. You can also browse 234 apps by category, search the whole catalogue, see who publishes an app, and install several at once. An app list saves which apps you have and installs them on another PC.
- **Preinstalled apps.** Says what each one does, who made it and what stops working without it. You remove the ones you do not want for your account only, and can put them back. Apps that Windows or other apps need are left out, with the reason.
- **Windows settings and tweaks.** Settings of the taskbar, Start, File Explorer, privacy, notifications, mouse, keyboard, power and colours, each with what it does, how it is set now and what Windows uses by default. Tweaks also say what you lose and whether a gain in speed is proven. You change the ones you choose, and undo brings back exactly what was there. Nothing is chosen for you. What an employer or school manages is left alone.
- **This PC.** The hardware as Windows reports it.
- **What changed?** One timeline of apps, updates, drivers, startup entries and settings that changed, beside crashes, unexpected shutdowns and slow periods. For a problem it shows what happened shortly before, how well that fits and how to check it yourself. It says "before", not "because", and names what cannot be known.
- **Gaming.** Records a game or any other app from the outside: average frame rate, the slowest frames, every stutter with its time, what really reached the screen, and the speed, heat and memory of the PC meanwhile. Each number is explained. It can also record your games by itself, once you switch that on. It says what probably limited the game, why it thinks so and how to check it. It compares each session with your usual, over time and around a change, and calls a difference better or worse only if it is larger than runs normally differ by. Nothing is loaded into the game. Frame rates need administrator rights or the Windows group Performance Log Users.
- **Profiles.** Gaming, work, battery and quiet each change a few settings together. You see what you gain and what it costs, take out what you do not want, and get back exactly what was there when you end one. A choice you made in the meantime stays. Nothing switches by itself. The profiles are small, because they use only documented settings of your own account, and each page says what only Windows Settings can change.
- **Connection.** Follows the way from this PC to your router, name lookup and the internet, and says where it stops or slows down, how sure that is and how to check it. If everything works, it says so. The test runs only when you press the button, and the page first lists who is contacted and what they get to see. You can also choose the DNS servers of an adapter. SystemLens checks that they answer.
- **Maintenance.** Shows devices that report a problem, and the version, maker and date of each driver. It leads to Windows Update and the maker, and an old date alone is never called a problem. It can reset the network or Windows Update, repair the store of Windows files and WinGet, and turn features such as WSL, Hyper-V and Windows Sandbox on or off. Each says beforehand what is lost.
- **History.** Every change SystemLens made, with undo. Also crashes from the Windows event log, and free space over time.

Any term with a dotted underline opens an explanation that uses the readings from your own PC.

![The storage page in dark mode, with a folder table and a map of the drive](docs/images/storage-dark.png)

![The review step, listing each item, what you gain, what to expect and how to undo it](docs/images/review-light.png)

![The connection page, showing that the Wi-Fi to the router is slow, with the evidence and what to try](docs/images/connection-light.png)

## What it will not do

It does not clean the registry, "free" memory, switch off services in bulk or apply gaming tweaks without evidence. It does not offer drivers or "network boosters", and it does not weaken security settings. The [safety model](docs/SAFETY_MODEL.md) explains how changes are controlled.

## Install

You need 64-bit Windows 11, or Windows 10 version 2004 or later. Administrator rights are not needed. A few things, such as ending tasks of other users, work only with them, and SystemLens can ask Windows for them.

1. Download the zip from [Releases](https://github.com/Itskorrah/system-lens/releases).
2. Check it against `SHA256SUMS.txt`:

   ```powershell
   Get-FileHash .\SystemLens-*-win-x64.zip
   ```

3. Unzip it anywhere and run `SystemLens.exe`.

The build is unsigned. Windows may show "Windows protected your PC": press **More info**, then **Run anyway**, but only after the checksum matched. Where Smart App Control is on, Windows may block the program without that choice. Do not switch protection off for it. If you would rather not trust a download, build it yourself. [Code signing policy](#code-signing-policy) says what is planned.

To look around without reading anything from your PC, run `SystemLens.exe --demo`.

To remove it, end a profile that is on, then delete the folder you unzipped and `%LOCALAPPDATA%\SystemLens`, which holds its history and what undo needs.

## Build

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then:

```powershell
dotnet build
dotnet test
dotnet run --project src/SystemLens.App -- --demo
```

[CONTRIBUTING.md](CONTRIBUTING.md) has the details, and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) explains how the parts fit together.

## Code signing policy

No release is signed, and version 1.0 is planned without a signature. [SignPath Foundation](https://signpath.org/), which signs open-source programs for free, declined for now because the project is not widely known yet. It may apply again later. The [code signing policy](docs/CODE_SIGNING_POLICY.md) says who may approve a release and what would be signed.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. The [privacy page](docs/PRIVACY.md) names each case, and what stays on your PC.

## Licence

[Apache 2.0](LICENSE). Third-party components are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
