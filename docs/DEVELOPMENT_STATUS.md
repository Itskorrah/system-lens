# Development status

For whoever picks this up next. Update it when you stop.

**Version:** 1.1.0 is [published](https://github.com/Itskorrah/system-lens/releases/tag/v1.1.0) as a normal release, unsigned. No person had tried its new parts by then.

The owner tried the main changes and their undo by hand with alpha.15, and all worked. [Before 1.0](BEFORE_1.0.md) says what is still untried.

1.2.0-alpha.1 adds uninstalling apps on the page Apps. No person has tried it yet.

## Done

The app, action pipeline, storage tools, findings, explanations, history, demo, tests, CI and release workflow. The [feature matrix](FEATURE_MATRIX.md) says what is verified.

## In progress

Taking over the useful parts of WinUtil, in one run, each part merged by itself. No release until the owner has looked at it.

- [x] A1. Browse apps, starter sets, install, update and uninstall several
- [x] A2. One click, and accepting agreements
- [x] B3. Preferences
- [x] B4. Tweaks, recommended and advanced
- [x] C5. Windows features
- [x] C6. Fixes on the page Maintenance
- [x] C7. DNS on the page Connection

Next in this work: the owner tries it by hand, above all on a PC with Wi-Fi, a VPN or a fixed address, and then decides about a release.

All 34 Windows apps that WinUtil can remove were already on the list of preinstalled apps, so nothing was added there.

## Next

Do these one at a time and in this order. A feature is finished when it is merged with green checks, this file is up to date, and a small alpha release is out. The [roadmap](ROADMAP.md) says more about each.

1. Have a person try what is new in 1.1, first of all recording a real game, automatic recording and ending tasks. The [feature matrix](FEATURE_MATRIX.md) says what is only tested by machines.
2. Fix what testers find.
3. Signing, once the project is better known and SignPath Foundation accepts it, and then the WinGet catalogue. The [code signing policy](CODE_SIGNING_POLICY.md) says how. They declined on 29 December 2026.

Scheduled tasks have no place in this order yet.

## Good to know

- `app-catalogue.json` holds the apps to browse. `SystemLens.Bench -- --catalogue` asks WinGet whether each ID still exists and fails when one is gone. GitHub does it every week and when the file changes.
- `SystemLens.Bench -- --uninstall` compares the desktop apps of a real PC with what WinGet could uninstall and prints counts only. Run it after touching `InstalledAppsReader` or `WinGetSource`. [ADR 23](adr/0023-uninstall-through-winget.md) says how uninstalling works.
- Task Manager can also do a few things that SystemLens leaves out on purpose. [Known limits](KNOWN_LIMITS.md#compared-with-task-manager) lists them with the reasons.
- `DemoMachine` fills its history inside one `HistoryStore.Batch`. A second batch inside it fails, and the program then stops with a message before its window opens.
- `services.json` holds what each service does in plain words. Which services are never stopped is in `ServiceRules`. Windows gives the network events of `NetworkTrace` to administrators only, so its test is skipped without those rights and runs on GitHub's machines.
- `SystemLens.exe --background --demo` shows the icon beside the clock with a made-up game, and `SystemLens.Bench -- --watch` measures what looking for games costs. Neither changes anything. Windows remembers every program that ever showed an icon there.
- A new page, tab or part of the settings needs an entry in `SearchViewModel`, with the words people use for it. `SearchTests` fails when a tab is not reached. `SystemLens.Bench -- --search` measures the search with the apps of a real PC and prints counts only.
- `--demo` and `--capture` are the quickest way to see a change. Never commit a capture made without `--demo`.
- Tests marked `DisposableMachineFact` are skipped on your PC, so a local pass says nothing about them. After changing a step handler, read the CI result before you build on it.
- WPF allows one `Application` per process, so app tests share one interface thread. See `Ui.cs`.
- A stock WPF `ListBox` or `TextBox` template brings its own disabled colours and padding. The theme replaces them.
- `StartupApproved` values are 12 bytes. The lowest bit of the first byte means "off". Undo writes back the exact earlier bytes.
- WinGet's COM interface can fail in elevated unpackaged processes ([winget-cli issue 4377](https://github.com/microsoft/winget-cli/issues/4377)). Its lists support indexing but not `foreach`, and reading properties one by one is slow, so `WinGetSource` uses a few threads.
- A WinGet search result holds only a name and an ID. Asking it for a version or publisher downloads a file for each app, which took 40 seconds for 300 matches. `SystemLens.Bench -- --find firefox git` times real searches and installs nothing.
- `SystemLens.Bench -- --updates` checks for updates on a real PC and prints counts only. Run it after touching packaging. WinGet needs `Microsoft.Management.Deployment.winmd` beside the program, and nothing else fails when that file is missing.
- `AppListFile` reads and writes the format of `winget export`. WinGet refuses a file whose `$schema` is not exactly the address it knows. [ADR 5](adr/0005-app-lists-use-the-winget-format.md) says what is ignored on purpose.
- `SystemLens.Bench -- --lists [file]` makes a list of the real PC in memory, compares it and prints counts only.
- Repositories are read without Git, as [ADR 6](adr/0006-read-git-repositories-as-files.md) explains. Reach every file through `PlainFiles`, and return an unknown `Tally` with a reason where something cannot be read. Git 3.0 plans to use "reftable" for new repositories, which is unknown today, so reading it will become useful.
- After changing the reader, run its tests with a few values of `SYSTEMLENS_TEST_SEED`. `SystemLens.Bench -- --repositories [folder]` reads the real repositories and caches of a PC and prints counts only.
- `preinstalled-apps.json` decides which apps may be removed. [ADR 7](adr/0007-remove-apps-for-one-user.md) gives the rule for adding one. Check its Store page first, because Microsoft withdraws apps. `SystemLens.Bench -- --preinstalled` reads the real packages of a PC and prints counts only.
- `PackageStatus.VerifyIsOK` says no for nearly every app on a new Windows 11, without a reason. `StorePackages` looks at the named states instead.
- When Windows has no copy of an app to put back, Windows Server answers 0x80073CF1 and Windows 11 the general 0x80073CF9. Do not claim more than that in a message.
- Windows clears the copy of a removed app by itself at a moment of its own choosing. A test that takes the copy away must expect to be refused, or to find it gone.
- The task that `AsTask` or `await` makes from a Windows operation does not hold on to the operation. If .NET clears its memory while Windows works, the answer never arrives, although Windows finishes. Keep the operation with `GC.KeepAlive` until after the answer. Only optimised code shows this, so the Windows tests run without tiered compilation and `EagerMemoryCleanup` clears memory all the time.
- Asking every package what it depends on takes about 0.3 seconds for 130 packages. `IStorePackages.Installed` avoids it, so use that where only the version matters.
- `windows-settings.json` decides which settings may be changed. [ADR 8](adr/0008-change-listed-settings-for-one-user.md) and [ADR 26](adr/0026-more-settings-and-tweaks.md) give the rules for adding one, and a test lists every registry value that can be written. `SystemLens.Bench -- --settings` reads the real settings of a PC and prints counts only.
- Most settings are not stored at all until someone chooses. "Not set" is a state of its own that undo must bring back, not a missing reading.
- Taskbar labels and open File Explorer windows follow a change only after a `WM_SETTINGCHANGE` with the text `TraySettings` or `ShellState`. Without a text nothing happens. Explorer never needs a restart.
- To learn whether Windows follows a value, open the page in Windows Settings on a `windows-11-arm` machine, read its switches through UI Automation, write the value, and read them again. A first-run page covers the desktop there until its `WWAHost` process ends.
- GitHub's `windows-latest` is Windows Server and comes with almost no apps. The `windows-11-arm` machine is a real Windows 11, so the CI job for removing apps and changing settings runs there.
- "What changed?" reads the sources named in [ADR 9](adr/0009-what-changed-from-what-windows-records.md). `SystemLens.Bench -- --changes` reads the real records of a PC, looks twice and prints counts only. The second look must notice nothing. Run it after touching a reader, because the demo hides faults there.
- Never write "caused by" on that page. `HappenedBefore` decides how well a change fits, and `Standout` when the headline may name one.
- Kernel-General event 1 with reason 2 is the hardware clock after sleep, not a change by a person or program. There are dozens a month.
- The tables `seen`, `noticed` and `session` came without a new database version, so that older versions can still open the file. Try the previous release against the new file whenever a table is added.
- `--capture <folder>` takes `light`, `dark`, `small`, `large`, `highdpi` or `contrast` and then draws only that part, so several processes can draw at the same time. `small:find` draws only the small pictures with "find" in their name. If it fails, `failed.txt` in the folder says why.
- `RealStartTests` starts the real program on GitHub's machines and uses it through UI Automation. To act out signing out, it lets Restart Manager ask the program to close, which sends the same messages.
- Frames come from the providers named in [ADR 10](adr/0010-frame-rates-from-windows-event-tracing.md). `SystemLens.Bench -- --frames` listens on a real PC and prints counts and costs, without names. Run it after touching `FrameTrace`, because the demo hides faults there.
- [ADR 15](adr/0015-follow-frames-to-the-screen-and-read-sensors.md) says in which order Windows writes the events that `ScreenWatch` follows. A new metric goes into `SessionMetrics`, and nothing else needs to change for the page to show it.
- Turning on a provider takes effect a moment later, so the first frames of a program can be missed. Tests wait until frames arrive and count from there.
- `profiles.json` may name only entries of `windows-settings.json`. [ADR 11](adr/0011-profiles-are-reviewed-setting-changes.md) says how a profile is remembered. `SystemLens.Bench -- --profiles` reads how each would find a real PC and prints counts only.
- Whether a profile is on is worked out from the record of its change. Do not add a second place that says so. The mark `profile.on` only names the change.
- `DeleteStep` is new after alpha.14, so alpha.14 and older list a record with it as unreadable. That is the normal price of a new kind of step: say it in the release notes and add a history file.
- Whether Windows has a Recycle Bin for an item is asked by starting a recycling operation and aborting it in `PreDeleteItem`. See `ShellFileOperation.cs`.
- A step handler can give what undo needs before the change, through `Prepare`. Do that for new handlers, or a crash in the middle loses it.
- For the colours, "not set" is not what Windows is delivered with. `defaultText` in the list says what people have, and `default` what Windows does when nothing is stored.
- WPF stores `AutomationProperties.LiveSetting` but tells nobody when the text changes. Use `LiveText` for any message that a screen reader should say.
- A row of a table or list is called what its view model returns from `ToString()`. Override it for a new row type, or a screen test fails.
- `KeyboardScrolling` makes a scroll area focusable while it has more to show. Leave `Focusable="False"` in the markup.
- `HistoryStore.Recent` lists what it cannot read. `RunOf` throws instead, because "no profile is on" would be a wrong answer.
- To try a crash, let a fake throw `OutOfMemoryException`. The executor does not catch it, so everything stops as it would in a real crash.
- The numbers that decide what limited a game are constants in `LimitReport`, and those for a fair comparison are in `SessionComparison`. Both work on kept sessions, so a change also applies to old ones.
- `RunComparison` judges groups of sessions, for "your usual", "around a change" and the benchmark. [ADR 17](adr/0017-better-or-worse-only-beyond-chance.md) gives the method. A new metric joins by itself, unless it grows with the length of a session: then add it to the list there.
- `StutterReport` works out what else happened at a stutter whenever it is shown. Only the names of other apps are stored for it, in `GameSession.Others`. [ADR 18](adr/0018-say-what-happened-at-the-same-time-as-a-stutter.md) says why it never names a cause.
- The numbers of erased sessions are never given away again (`session.highest`), because a benchmark remembers its runs by number.
- The storage scanner runs its threads below normal priority. On a machine where every core is busy, a tiny scan can take many seconds. Do not give a test a short time limit for it.
- `MoveStep` covers both moving and renaming. `MoveStepHandler` moves within a drive, and `DriveCopy` does the copy, compare and remove for another one. Tests on a PC with one drive pass `isOtherDrive` to take that path.
- `DriveCopy` flushes every file before its original may go. That costs about 3 milliseconds a file and is why many small files are slow.
- [ADR 12](adr/0012-what-a-normal-user-may-read-and-test.md) says what may be read about connections and devices and who the test contacts. `ConnectionCheck.Contacts` is what the user agrees to, so anything new that the test asks must be on that list first. A test compares the two.
- `SystemLens.Bench -- --connection` and `-- --devices` read a real PC without sending anything and print counts only.
- `ConnectionReport` works from readings alone. The limits for "slow" are constants there. Slow needs two signs, because many routers answer pings late or never while they work well.
- Do not ask Windows for the name of a Wi-Fi network. It counts as asking for the location and brings up a question.
- Driver dates are set by the maker. Windows' own are from 2006, and some makers use 1968. Never judge by them.
- [ADR 13](adr/0013-no-elevated-helper-for-system-files.md) says why SystemLens does not run `sfc`. [ADR 27](adr/0027-features-repairs-and-name-servers.md) says how repairs, features and DNS work without commands. `Dism` allows one session at a time and needs administrator rights.
- A new kind of step makes history unreadable for older versions, as "move" did for alpha.3 "remove-app" for alpha.6 and "setting" for alpha.7. Say so in the release notes.
- Ending a task goes through `AppServices.Quick`, an executor of its own, so that it never waits for a long change. [ADR 21](adr/0021-end-a-task-without-a-review.md) says why it needs no review and what it still checks. Tests end only processes that they started themselves.
- In the demo, Photo Studio always asks about unsaved work, and Antimalware Service Executable needs administrator rights.
- [ADR 22](adr/0022-administrator-rights-by-starting-again.md) says how SystemLens gets administrator rights. Open links and folders through `WindowsLinks` or `DesktopShell`, never with `Process.Start`, or what opens has the rights as well. GitHub's machines always have them, so what happens without them is tested on a PC only.
- Reading a Recycle Bin item back means moving its `$R` file and deleting the matching `$I` file.
