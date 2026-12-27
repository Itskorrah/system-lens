# 9. Show what changed from what Windows records, and remember the rest

Accepted, December 2026.

## Context

"What changed?" sets changes beside crashes, unexpected shutdowns and slow periods. Before that, it had to be clear which records a normal user can read, how far back they reach, how exact their times are, and which changes Windows does not record at all. The answers come from Microsoft's documentation. Where it is silent, one real Windows 11 PC was read as a normal user, counting only.

**Sources that are used**

| Source | What it shows | Time | How far back |
|---|---|---|---|
| System log, Windows Update event 19 | Windows updates, drivers and Store apps that were installed | Exact | Until the log is full |
| Application log, [Windows Installer events](https://learn.microsoft.com/windows/win32/msi/event-logging) 1033, 1034 and 1036 | Apps installed, removed or patched by an .msi file | Exact | Until the log is full |
| [Uninstall keys](https://learn.microsoft.com/windows/win32/msi/uninstall-registry-key), `InstallDate` | When an app was last installed, patched or repaired | Date only | Only the latest change |
| [`Package.InstalledDate`](https://learn.microsoft.com/uwp/api/windows.applicationmodel.package.installeddate) | When a Store app was installed or last updated | Exact | Only the latest change |
| [`DEVPKEY_Device_InstallDate`](https://learn.microsoft.com/windows-hardware/drivers/install/devpkey-device-installdate) | When a device got its current driver | Exact | Only the latest change |
| Application Error, Application Hang and Kernel-Power 41 | Crashes, hangs and unexpected shutdowns | Exact. A shutdown is recorded at the next start | Until the log is full |
| System log, Kernel-General 1 | Times when the clock was set | Exact | Until the log is full |
| SystemLens itself | What it changed, and one-minute activity | Exact | Everything, and 30 days |

- Event logs have a [maximum size and overwrite the oldest entries](https://learn.microsoft.com/windows/win32/eventlog/eventlog-key). There is no promised number of days. On the PC that was read, both logs hold 20 MB and reached back 37 days. The page states the real reach for each log.
- [Times in event logs are UTC](https://learn.microsoft.com/windows/win32/wes/eventschema-timecreated-systempropertiestype-element). `InstallDate` is a local date without a time.
- The driver date that most tools show comes from the driver's maker. It says nothing about when the driver was installed, so it is not used.

**Sources that are not used**

| Source | Reason |
|---|---|
| [Reliability Monitor data](https://learn.microsoft.com/previous-versions/windows/desktop/racwmiprov/win32-reliabilityrecords) | Needs a policy that is normally off, and copies the same log entries |
| [Windows Update history](https://learn.microsoft.com/windows/win32/api/wuapi/nf-wuapi-iupdatesearcher-queryhistory) through its programming interface | Held fewer entries than event 19 |
| List of installed Windows fixes | Five entries, date only, all in event 19 as well |
| Windows Installer event 1035 | Also written when Windows only checks an app |
| Failed updates, event 20 | Nothing changed |
| New services, event 7045 | More than 500 entries in a month, nearly all routine |
| App deployment log | Reached back 12 days |
| Startup performance log | Needs administrator rights |
| Write times of registry keys | Belong to a whole key, and other programs touch them |

**What only a comparison can show.** Windows keeps no record of when a startup entry or a setting changed, or when an app without Windows Installer was removed. Its records of apps give the date, but not the version before.

## Decision

- **SystemLens remembers how the PC looked.** It keeps the latest list of apps with versions, startup entries with on or off, and the settings on the Windows settings page. That was 15 KB on a real PC. It compares at most once an hour while it is open, or when the page opens, and keeps the differences for 30 days. Settings says so, and it can be turned off and erased. The first look reports nothing. A part that could not be read is not compared.
- **Such a change happened between two looks**, and the page says so instead of naming a moment.
- **Every source reports itself.** It is read, missing or turned off, with its reach, exactness and limits. A missing source is named beside the counts and never counts as "nothing changed".
- **"Happened before", never "caused by".** For a problem, the page looks at the three days before it first happened. It tells apart "the same app" from "only the timing fits". If the order is not certain, for example because only a date is known, it says that. If the problem is older than the change, it says that too.
- **The headline stays quiet** unless a problem happened more than once, was absent for at least seven recorded days before, and began after a change to the same app or a rare kind of change. Otherwise the page says that nothing stands out.
- **A slow period is unusual for this PC.** For at least ten minutes, the average must be at least 10 points above what 95% of the minutes on earlier days stayed under, and above a floor: 85% for the processor, 90% for memory and the disk. Judging starts after 300 recorded minutes on three days. Graphics is not judged, because a game is supposed to use all of it.
- **Routine entries are folded away**, such as virus definitions and parts that apps share. One box shows them.
- **It only reads.** A button leads to the page that can change or undo something. There is no new kind of step.

## Consequences

- A PC whose memory is nearly always full gets no report about memory, because that is usual there. A fixed limit would have reported the PC that was measured all day.
- An update that Windows Update did not install and that left no date is not seen until SystemLens has looked twice.
- Slow periods exist only for the time when SystemLens was open. The page says so.
- The limits for slow periods rest on made-up series and a short measurement on one PC, which stayed quiet also during a full build with all tests. What testers report may move them.
- The history file has two new tables. Alpha.8 opens it, ignores them and keeps them. This was tried in both directions.
