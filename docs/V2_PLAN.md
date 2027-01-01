# SystemLens 2.0 plan

This file is the memory of the 2.0 work. It says what 2.0 is, what was decided, what is done and what is left. Update it when a part lands. The branch is `systemlens-2.0`.

Understand. Control. Optimise. SystemLens 2.0 explains a whole Windows PC from evidence that was collected on that PC.

## Status

| Part | State | Verified |
|---|---|---|
| Foundation: navigation, load history, relation graph, page walks | Done | Tests and demo screens |
| A. Hardware and Advisor | In progress | |
| B. Flight recorder and incidents | In progress | |
| C. Security and privacy | In progress | |
| D. Developer Studio: overview, projects, environments, PATH, storage | In progress | |
| E. Developer Studio: containers, WSL, ports, databases, local AI | In progress | |
| F. Experiments | Built, in this branch | Rules, page and demo tested. No real measurement was run yet |
| G. Scheduled tasks and boot | Not started | |
| H. Snapshots and moving to a new PC | Built, in this branch (tabs of History) | Rules, page and demo tested. Putting back was not tried on a real PC |
| I. Automation and own profiles | Core rules only, in this branch. No page, no background part yet | Rules tested with a made-up Windows |
| J. Storage trends, battery, report export and other additions | Not started | |
| Documents, version and release candidate | Not started | |

"Verified" names what was really checked. Nothing is called verified on real hardware unless somebody ran it there.

## Where work paused on 1 January 2027

The user asked for a pause because usage was running out. Work goes on in the branch `systemlens-2.0`.

Parts A to E were being built side by side and were stopped halfway. What exists is saved in one commit on each local branch, which is not pushed. None of it was built as a whole, reviewed or merged.

| Branch | What is there | What is missing |
|---|---|---|
| `v2-hardware` | Core inventory, Advisor and rules, Windows readers, two test files | Page, demo, explanations |
| `v2-recorder` | Core recorder, incidents and reports, Windows readers, background part, demo data, explanations, tests | Page |
| `v2-security` | Core rules, signatures, scheduled task reader, most Windows readers | Setting entries to check, explanations, page, demo, tests |
| `v2-developer` | Core and Windows code for projects, tools, the PATH, branches and storage, two test files | Page, demo, explanations |
| `v2-runtime` | Core and Windows code for containers, WSL, ports, databases and local AI, one test file | Pages, demo, explanations |

Next, in this order:

1. Finish, review and merge each branch. `v2-security` and `v2-runtime` both add `Core/Network/Listener.cs` and `Windows/Network/Listeners.cs` in the same agreed shape, so keep one. The notes of `v2-runtime` have to reach the Developer overview.
2. Part I: an editor for own profiles, rules with a review before the first use, the automation history on the page Profiles, and a call to `Automation.LookAsync` and `FinishAsync` from `BackgroundHost`. `v2-recorder` changes that file too, so merge it first. Write an ADR, because a rule skips the review after the first yes.
3. Part G, on the scheduled task reader of `v2-security`. Add a boot measurement to the experiments.
4. Part J, then the overview page.
5. ADRs for experiments, snapshots and setup files. Then the documents, the version, demo pictures, one full test run and a pull request. No stable release before that.

The page History keeps its name. Snapshots and Another PC are tabs there, and the search finds them under "recovery".

## Navigation

The sidebar has one list with headings. Every page stays visible, because a hidden page is not found.

| Heading | Pages |
|---|---|
| | Overview |
| Watch | Activity, Incidents, What changed? |
| This PC | Hardware, Storage, Apps, Startup, Connection |
| Look after | Security, Maintenance, History |
| Improve | Windows settings, Profiles, Experiments |
| Made for | Gaming, Developer |

There is room for 17 pages at the smallest window. A new idea becomes a tab of a page that exists, not an eighteenth page.

## Shared parts

- `LoadRecord` and `HistoryStore.Loads` hold one detailed minute of load. The window and the background part both write it. The Advisor and the incidents read it. They must not collect their own.
- `Basis` says whether a value is measured, reported by Windows, worked out or unknown. Show it wherever a reader could mistake one for another.
- `RelationGraph` draws what belongs to what. `Breakdown` splits one whole into parts. `LineChart` draws a value over time.
- `PageViewModel.Places` and `SearchWords` make a page and its tabs findable. `PageViewModel.WalkAsync` visits each state of a page. The screen tests and the capture tool both use it, so a page that describes its states is tested and drawn without more code.
- Explanations live in `Knowledge/topics*.json`. Each part has its own file.
- `HistoryStore` is a partial class. Each part adds its tables in its own file with `CREATE TABLE IF NOT EXISTS`, so an older version can still open the file.

## How a part is built

1. Core holds the types, the rules and the explanations. It makes no Windows calls. Tests cover the rules, missing values and broken input.
2. Windows reads. Each reading can fail alone, and the page then says what is unknown and why.
3. The App page shows the answer first and the evidence on request. It has an empty, a loading and a failed state.
4. The demo PC gets made-up data that shows every state worth seeing.
5. A change to the PC is a typed step with a handler, a plan, a check and an undo where one is possible.
6. Search finds it in ordinary words. Technical terms open an explanation.

## Decisions

| | |
|---|---|
| [ADR 29](adr/0029-grouped-navigation.md) | One sidebar with headings |
| [ADR 30](adr/0030-load-history.md) | One load history for advice and incidents |
