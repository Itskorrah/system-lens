# 26. More settings, for the whole PC as well, and tweaks that say what they cost

Accepted, December 2026. It widens [record 8](0008-change-listed-settings-for-one-user.md). What that record says about the list, the checks, policies and undo stays.

## Context

People use tweak programs because the switches they want are spread over Windows or missing from it. Those programs run scripts, promise speed without evidence and often cannot put things back. Record 8 allowed only documented settings of one user, which leaves out most of what people look for.

The entries of [WinUtil](https://github.com/ChrisTitusTech/winutil) were the starting point. Its scripts were never run, and nothing of its code is used.

## Decision

- **Still one list, and one kind of step.** `windows-settings.json` names every setting and choice. A step names an entry, never a place in the registry. A test spells out everything that can be written.
- **Settings for the whole PC are allowed** when SystemLens has administrator rights, which it gets only as [record 22](0022-administrator-rights-by-starting-again.md) says. The rights are checked for the review, just before the change and before undo.
- **Four ways to keep a setting:** a number, a text, a function of Windows (`SystemParametersInfo` for mouse, Sticky Keys, snapping, animations, menus and dragging, and `CallNtPowerInformation` for hibernation), and how a service starts. Only three services are on the list.
- **A choice can mean "nothing stored".** Most settings for the whole PC are policies. Going back to normal removes the policy instead of writing the usual value, because that is not the same.
- **Undocumented values are allowed if they can be read, checked and undone**, and only with a mark. The page and the review say that an update of Windows can change or ignore them. Before this record they were left out.
- **Tweaks are settings with two more duties.** Each states its downside and what is known about speed. "Not proven" is a normal answer. A test refuses a tweak without both.
- **"Recommended" and "Advanced" say how much there is to lose**, not that anyone needs it. Nothing is chosen in advance, there is no button that applies a whole group, and every change goes through the review, also with the switch of [record 24](0024-install-in-one-click.md).
- **What is left out is written down** in [Tweaks that are left out](../TWEAKS.md): what cannot be read back or undone, weakens security or works by damaging something.

## Consequences

- With a policy in place, Windows Settings says that an organisation manages some settings, although it was the user. The review says so beforehand.
- SystemLens cannot tell a policy that it wrote from one that an administrator wrote with the same number. It shows both as the current choice.
- That a value was stored and read back proves that it is set. It does not prove that Windows follows it. The tests on Windows 11 check the first for every choice, and only some were seen to have their effect.
- Versions up to 1.2.0-alpha.1 cannot undo these changes, because their list does not know the settings. They keep the record.
