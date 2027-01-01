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
| F. Experiments | Not started | |
| G. Scheduled tasks and boot | Not started | |
| H. Snapshots and moving to a new PC | Not started | |
| I. Automation and own profiles | Not started | |
| J. Storage trends, battery, report export and other additions | Not started | |
| Documents, version and release candidate | Not started | |

"Verified" names what was really checked. Nothing is called verified on real hardware unless somebody ran it there.

## Navigation

The sidebar has one list with headings. Every page stays visible, because a hidden page is not found.

| Heading | Pages |
|---|---|
| | Overview |
| Watch | Activity, Incidents, What changed? |
| This PC | Hardware, Storage, Apps, Startup, Connection |
| Look after | Security, Maintenance, Recovery |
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
