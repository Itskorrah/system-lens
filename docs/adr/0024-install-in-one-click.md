# 24. Install and update in one click, if you ask for it

Accepted, December 2026. It adds a second exception to [record 2](0002-changes-are-typed-plans.md) beside [record 21](0021-end-a-task-without-a-review.md), and changes one sentence of [record 7](0007-remove-apps-for-one-user.md): SystemLens never accepts an agreement for someone, *unless they switched that on*.

## Context

Someone who sets up a PC installs twenty apps in one evening. They chose each app by name. The review repeats those names and asks once more, and apps whose publisher wants an agreement were always left out.

## Decision

- **Two switches in Settings, both off.** One leaves out the review for installing and updating. The other accepts publishers' agreements. They are separate, because a review saved is a click, and an agreement accepted is a promise in your name.
- **Only installations and updates may start at once.** `AppChoices.MayStart` looks at the steps themselves. A plan with any other step gets its review, whatever page it comes from. Uninstalling, and everything without a way back except these two, keeps its confirmation.
- **Only the question goes.** The plan, its fingerprint, the checks before each step, the look at the result and the record are the same. The window opens on the progress and ends with one summary, which also names what was left out and why.
- **One failure does not stop the rest.** That was already so.
- **Agreements are part of the plan.** `InstallStep` and `UpdateStep` hold the label, text and address of each one, and so does the history. If WinGet names other agreements just before the change, the step is refused. With the switch off, such an app is left out, as before.
- **Apps that ask for administrator approval come first**, so that the questions of Windows come while you are still there. SystemLens never answers them. It does not start WinGet with administrator rights to save questions, because WinGet has a [known fault](https://github.com/microsoft/winget-cli/issues/4377) there and every installer would get rights it did not ask for.

## Consequences

- With the first switch on, nobody sees the publisher and licence before an installation starts. The switch says so.
- Each installer that needs approval still asks once. Twenty such apps mean twenty questions.
- Version 1.2.0-alpha.1 and older read these records but do not show the agreements.
