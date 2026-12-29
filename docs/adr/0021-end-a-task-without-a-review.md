# 21. End a task without a review, but never without the checks

Date: 2026-12-29. Status: accepted.

## The question

Every change in SystemLens has a review that lists each target. Someone who wants to end an app that hangs has no time for that, and Task Manager needs one key. The owner wants ending to be immediate, with a small question that can be switched off. How does that fit rule 2 of `AGENTS.md`, that every change goes through `ActionPlan` and `ActionExecutor`?

## Decision

- **The path stays, only the review screen is left out.** Ending is a typed step, `EndTaskStep`. The plan is built, approved by its fingerprint, checked again, run, verified and written to History like any other. What takes the place of the review is a small question, or the switch in the settings that the user turned off.
- **This is for ending tasks and restarting Windows Explorer only.** Both change nothing on the drive. Whatever changes the PC for longer keeps its review.
- **A process is named by its number and its start time.** Windows gives numbers out again. The start time is compared through the same handle that ends the process, so a new process can never be hit instead.
- **What Windows needs is refused, always.** Windows says which processes are critical. A short list of names covers those that do not answer. No setting switches this off.
- **Asked to close first, for a moment.** An app with windows gets the same message as its close button, and 1.5 seconds. If its windows are gone by then, what is left is ended. If a window is still open and answers, it is probably asking about unsaved work, so SystemLens stops and says so. Pressing again ends it. An app that hangs, or has no window, is ended at once.
- **Nothing takes the place of an ended row in the selection.** Otherwise pressing Delete twice would end something else.
- **Ending has a lane of its own.** A second `ActionExecutor` with only these two kinds of steps means that ending never waits for a long update.
- **There is no undo**, and the plan says so.

## Alternatives

- **The usual review.** Safe, but people would go back to Task Manager.
- **Calling Windows directly from the page.** Quick, but without the checks and without a record.
- **Ending at once, always.** That is what the Details tab of Task Manager does. It loses work that one second would have saved.
- **Waiting longer for an app to close.** Most close within a second. A longer wait feels broken.

## Consequences

- An app that takes longer than 1.5 seconds to save, with its window open, is reported as still open although it may close a moment later. The list then shows that it is gone.
- An app that hides its window when it is closed, such as one with an icon beside the clock, is ended.
- An older version of SystemLens lists these records as unreadable.
