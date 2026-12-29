# Known limits

Everything SystemLens cannot do, cannot know or has not been tried with. The [feature matrix](FEATURE_MATRIX.md) says what is verified, and [Before 1.0](BEFORE_1.0.md) says which of these have to go first.

"GitHub's machines" are temporary Windows computers that are thrown away after each test. Every kind of change was tested there. A person also tried the main ones once each on a personal Windows 11 PC.

## Files

- **Keep a backup of files you cannot replace.** Moving between drives was tested with disk images, and by a person with a USB stick, also pulling it out. Hard disks and power loss have not been tried by hand.
- When you move something to another drive, the original does not go to the Recycle Bin. It is removed after the copy was compared with it.
- If the PC loses power during such a move, an item named "SystemLens unfinished copy" can stay behind. The original is then still complete, and SystemLens does not delete the leftover by itself.
- Drives with FAT32 or exFAT cannot keep Windows permissions or the mark that a file came from the internet, and round the time of each file by less than 2 seconds. Undo does not bring these details back. The review tells you when that applies.
- FAT32 stores local time. After the clocks change for summer or winter, undoing an older move from such a drive can refuse because the times look different. You can then move the item back from Storage yourself.
- Alternate streams of files are copied to another drive, but not those attached to a folder itself. They are very rare.
- Many small files are slow to move to another drive. 3,000 of them took about 11 seconds on one PC.
- What you delete permanently is gone. SystemLens offers that only where Windows has no Recycle Bin, such as on a USB stick. It was tested on a disk image and once by a person on a real stick.
- Undo from the Recycle Bin works until the bin is emptied, by you or by Windows. If SystemLens is cut off at the very moment an item goes there, put it back from the Recycle Bin yourself.
- Files in a synced folder are also removed from your other devices.
- An app that does not tell Windows where it is installed cannot be recognised, so moving or recycling its folder is not refused.
- Between the last check and a move there is a very short time in which another program could swap the target. The move uses the reviewed path, not a locked file.

## Windows settings and tweaks

- Some settings are marked as not described by Microsoft. Windows may ignore them today or after an update.
- SystemLens reads back what it stored. That does not prove that Windows follows it.
- Settings for the whole PC need administrator rights. Many of them are policies, and Windows then says that an organisation manages the PC.
- No tweak here is known to make programs or games run faster. [What is left out](TWEAKS.md) has a list with the reasons.

## Repairs, Windows features and DNS

- The repair of Windows files works on the store of originals. Windows offers programs no way to compare the files in use, so `sfc` stays a step by hand.
- The network reset does not touch Winsock, IPv6 addresses entered by hand, or adapters that are not connected. Windows' own network reset does more and cannot be undone.
- Without administrator rights, SystemLens cannot see that a feature waits for a restart.
- DNS that Windows Settings stored for one Wi-Fi network or with encryption can only be changed there.

## Apps

- Uninstalling an app cannot be undone, except for the preinstalled apps that Windows can bring back. It needs WinGet, and what the uninstaller leaves behind is up to its publisher.
- Installing or updating an app cannot be undone. Large installers and long lists of large apps have not been tried.
- The list of apps to browse is made by hand. Being on it is no recommendation, and "Installed" there goes by the name Windows shows, so a renamed app can be missed. WinGet looks again before anything is installed.
- With several installers, Windows asks for approval once for each one that needs it.
- An app list does not move settings, files, accounts or licence keys, and it installs current versions, not the ones you had.
- WinGet decides which catalogue entry an installed app belongs to. If it misses one, an app on a list can be offered although it is already here.
- A removed app comes back as new, without its earlier data, and can be older than the one you had. Undo works while Windows keeps a copy. After that only the Microsoft Store can bring it back, and whether it still offers the app is Microsoft's decision.
- Windows may add a removed app again, when you sign in or after a large update. Preventing that needs administrator rights.
- Removing an app often frees little space, because Windows keeps its copy for other accounts.
- Windows does not say who installed an app, so one you installed yourself looks the same as one that came with the PC.
- What stops working without an app was worked out from Microsoft's documentation and by looking. Another program may use an app without telling Windows, and nothing would show that.

## Services and network use

- Only administrators can start and stop services, and see what each app does on the network. SystemLens says so and offers to start again with the rights.
- SystemLens does not change how a service starts with Windows. The Services window of Windows does.
- Which services are never stopped is a list of names. Stopping another one can still make something stop working until it runs again.
- A service without an explanation from SystemLens shows the words of its maker, and some makers write none.
- A program can hand its network work to a service of Windows, such as one that downloads updates. That use is then counted for the service.
- The cost of counting network use has not been measured on a personal PC.

## Compared with Task Manager

- SystemLens cannot sign somebody else out or end their sign-in. That loses work, and it could not be tested on a real PC with several people. Windows does it.
- App history has no network use. Counting that would need administrator rights and a trace that runs all the time.
- App history counts only while SystemLens is open. Task Manager gets its numbers for Store apps from Windows, also from before.
- Realtime priority is left out, because it can stop the mouse and the keyboard.
- Memory dumps, debugging and the wait chain are for developers and are left out.
- The processors of an app cannot be chosen on a PC with more than 64 threads.
- Priority, efficiency mode and processors last until the app ends. SystemLens does not set them again by itself.
- A process that ends between two readings takes its last seconds with it. In the background, readings are one minute apart.

## Ending tasks

- An ended task cannot be brought back, and work that was not saved in it is lost.
- An app gets 1.5 seconds to close by itself. One that takes longer is shown as still open, although it may close a moment later.
- An app that keeps running beside the clock after its window was closed is ended.
- Whether Windows needs a process is what Windows says about it, plus a short list of names. Ending another part of Windows can still stop something until you restart the PC.
- Real names come from the maker of each program. Some state none or an odd one, and then the file name helps.
- Virus protection and some games protect their processes even from administrators.

## Administrator rights

- **Nobody has agreed to the question of Windows for this version yet.** What happens before and after it was tested, but not the step itself.
- Finding, installing, updating and uninstalling apps may fail while SystemLens has the rights. WinGet has a [known fault](https://github.com/microsoft/winget-cli/issues/4377) there.
- A harmful program that already runs as you could change the files of SystemLens and wait for you to agree. Say yes only right after you pressed the button or opened SystemLens.

## Windows settings and profiles

- Some changes show only later. The taskbar and File Explorer follow at once. For others Windows does not say when it looks at the setting, so sign out and in again if nothing seems to happen. The review says which.
- Turning off recently opened files may empty those lists. Undo turns them on again without the old entries.
- Windows Backup may bring a changed setting to other PCs where you use the same account.
- Settings have not been changed on a PC that is really managed by an employer or school. Someone can manage a PC by writing a user's settings directly, without a policy. Nothing marks that, so such a setting looks as if you had chosen it.
- If you start SystemLens with another person's administrator account, it shows and changes the settings and startup apps of that account. A notice says so. If Windows cannot tell who is signed in, there is no notice.
- If you choose for yourself exactly what a profile had set, SystemLens cannot tell. Ending the profile puts the earlier state back.
- The battery profile has not been tried on a battery. Expect little, and mainly on an OLED display.
- Nobody has seen the Game Mode switch in Windows Settings follow the stored value yet.

## Gaming

- **One real game has been recorded by a person**, by hand on a personal Windows 11 PC with version 1.0, and it worked. Everything that came later was tested only with a small test program and made-up series. Vulkan, OpenGL, frame generation and a variable refresh rate have not been tried.
- No tool can promise how anti-cheat software will judge it. SystemLens stays outside the game, but it has not been tried beside any anti-cheat software.
- Automatic recording has never been tried with a real game or for a whole day. For games known to have strict anti-cheat it keeps only the play time, until you choose otherwise. The list of those games cannot be complete.
- It recognises a game by its folder or when it is in front. A game of a launcher that it does not know is asked about once, and only if it fills the screen.
- Automatic recording never has administrator rights, so its frame rates are missing until an administrator adds your account to the group Performance Log Users. The tab Games shows how.
- Quit it from the icon beside the clock before you replace, move or delete the folder of SystemLens. If you delete the folder without switching it off, an entry stays in the registry that does nothing.
- Version 1.0 can open the history of 1.1, but then keeps only the newest 100 sessions.
- What reached the screen, and when, depends on events that Microsoft does not promise to keep. It is unknown for some games, with displays on two graphics cards, and perhaps on another version of Windows. Pictures added by the graphics driver are not counted.
- The delay to the screen starts when the game has finished a frame. The delay after your mouse or keyboard cannot be seen.
- **NVIDIA and Intel graphics cards have not been tried.** Reading the sensors was checked with one AMD card. On other cards some of them may be missing.
- There is no temperature of the processor, because Windows gives it only to drivers. The time the graphics card spends on a frame is an estimate. Network traffic is that of the whole PC.
- It cannot see the scene, the graphics settings or the inner resolution of a game. A comparison is fair only if they were the same. You can write them into the notes of a session.
- What it shows at a stutter happened in the same second. It is not a proven reason, and what the game does inside itself cannot be seen. An app that ran for less than a second can be missed.
- "Better" and "worse" mean that a difference is larger than chance usually makes it in your own sessions. It takes three earlier sessions, and with so few only a large difference shows. About one verdict in twenty is still chance.
- "Around a change" says what came before and after, never why. A change that Windows does not record cannot be listed.

## Connection and drivers

- **The connection test has not met a real fault yet.** GitHub's machines have a cable and a working connection. Wi-Fi, VPNs, proxies, hotel networks and broken connections were tested with made-up answers.
- It looks at one place on the internet for a few seconds. It does not measure download speed, says nothing about one certain website or game server, and can miss a fault that comes and goes.
- A proxy that Windows finds by itself in a company network is not used by the test.
- Devices with a fault or without a driver were tested with made-up ones only.

## What changed?

- It shows what happened before a problem, not the cause. Most PCs change every few days, so something nearly always happened before.
- Startup entries and settings are noticed only from the second look on. A change is dated between two looks, not to the minute.
- Windows overwrites its oldest log entries, so the timeline can reach back less than 30 days. The page says how far.
- Apps with a setup program of their own show only the date of their latest change.
- No real slowdown has been caught yet. The limits for slow periods were tested with made-up series and a short measurement on one PC.

## Git repositories and package caches

- Files that Git ignores, such as local settings and keys, are not counted as work that would be lost. The same goes for commits that only a tag or Git's own log can reach. Look before you delete a project.
- "Not pushed" is compared with the last time Git spoke to the server. If someone deleted a branch there since then, SystemLens cannot know.
- Repositories that use Git's newer "reftable" storage, a split index or a sparse index are shown as unknown. Bare repositories are not listed.
- A package cache that a tool's own settings file has moved is shown as not found.

## SystemLens itself

- A hidden finding stays hidden while nothing newer happens and it does not get more serious. A full drive that was freed and fills up again stays hidden.

- The build is not digitally signed, so SmartScreen warns you.
- It does not update itself and does not say when a new version is out.
- Most changes that need administrator rights are left to Windows Settings.

- Not tried on Windows 10, on a PC with an Arm processor by a person, on a laptop battery, or by someone who uses a screen reader. Tests check that a screen reader gets names and announcements.
- In a contrast theme, the storage map still shows the kind of a file by colour. The list "Largest files" says it in words.
- Software running as the same user can edit the history file. SystemLens does not defend against that. When restoring, it still checks paths and refuses to overwrite.
