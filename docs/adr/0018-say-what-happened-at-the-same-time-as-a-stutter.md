# 18. Say what happened at the same time as a stutter, and not why

Date: 2026-12-29. Status: accepted.

## The question

The first thing people ask about a stutter is what caused it. SystemLens sees the PC once a second and from outside the game. What can it say without guessing, and what does it have to store for that?

## Decision

- **Look at seconds, because that is what there is.** For each stutter the page says what else went on in the same second: other apps that were busy, much reading from drives, nearly full memory or graphics memory, a slower processor or graphics card, and heat.
- **Set it against the rest of the session.** Something that also goes on without stutters is worth little. So the page shows both: at how many stutters it was seen, and in what share of the other seconds.
- **It stands out only beyond chance.** That takes five stutters or more, and a number of hits that would come about by chance less than once in a hundred times. Stutters within five seconds count once, because they come in bursts.
- **"At the same time", never "because of".** A drive can be read because the game loads a new area, which is also why it stutters. A graphics card can run slower because the stutter left it without work. Nothing that is read can tell these apart.
- **Unknown stays unknown.** A second without a reading is neither yes nor no. The counts say for how many stutters there was a reading. With more than 1,000 stutters only the longest are kept, so nothing is set against the rest then.
- **Few names, and not for long.** The name of another app is kept only if it was busy during a stutter, at most 12 for each session. The page lists them. They go after 30 days with the other details, or when the session is erased. How often such an app was busy otherwise is kept as one number.
- **Everything but the apps is worked out when the page is shown**, from readings that sessions have had since alpha.1. So those sessions get this part as well, with other apps shown as unknown.

An app is busy from 5% of the processor, 10% of the graphics card or 30 MB a second. Much reading starts at 30 MB a second, full memory at less than 5% free, full graphics memory at 97%, and slower means 15% below the usual speed in the same session. These limits are a judgement, not a standard.

## Alternatives

- **Following every switch between threads and every access to a file**, as tools for developers do. It would show causes far better. It takes the same right as frame rates, but writes hundreds of thousands of records a second, costs the game time and holds the names of all files that are opened.
- **Looking more often than once a second.** The list of processes is the most expensive reading. Four times as often would cost four times as much and still miss what takes 50 milliseconds.
- **Keeping all apps of all seconds.** It would allow other questions later, and be a record of what someone does on their PC.

## Consequences

- An app that runs for less than a second can be missed. So can anything inside the game, such as preparing effects, which is a common reason for stutter.
- Recording costs almost nothing more: picking the busy apps from 346 processes took 11 microseconds, once a second, and a recording in total 1.2% of one processor thread on one PC. A session with 300 stutters grows by about 4 KB.
- It was tested with made-up series only. In a trial with random events, hardly anything stood out by mistake.
