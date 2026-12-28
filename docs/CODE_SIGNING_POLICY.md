# Code signing policy

**Today no release of SystemLens is digitally signed.** The project applied to [SignPath Foundation](https://signpath.org/), which signs open-source programs for free, on 28 December 2026. They declined for now, because the project is not widely known yet, and said that it may apply again. Version 1.0 is therefore planned without a signature. This page says how signing would work if they accept later.

SignPath asks for this line on the page of every project it signs. It will be true for SystemLens only from the first signed release on:

> Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)

Until then, compare the checksum of your download as the [README](../README.md#install) describes. If someone shows you a "signed" SystemLens before this page says that signing has begun, it does not come from this project.

## Who does what

| Role | Who | What it means |
|---|---|---|
| Committers and reviewers | [Itskorrah](https://github.com/Itskorrah) | May change the source code. Reviews every change that someone else proposes before it is merged. |
| Approvers | [Itskorrah](https://github.com/Itskorrah) | Approves each release by hand before it is signed. |

Both accounts, on GitHub and SignPath, must be protected with multi-factor authentication before the first signed release.

## What will be signed

- Only releases that GitHub Actions builds from a tag in [this repository](https://github.com/Itskorrah/system-lens), with the [release workflow](../.github/workflows/release.yml) that everyone can read. Nothing built on a private computer.
- Only the program files made from this source code. Components of other projects keep the signature of their makers, or stay unsigned. [Third-party notices](../THIRD_PARTY_NOTICES.md) lists them.

A signature shows where a file comes from and that nobody changed it since. It does not show that the program has no faults.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. The [privacy page](PRIVACY.md) names each case, who is contacted and what they can see.

## Report a problem

Report a file that claims to be SystemLens but does not match, or a release that breaks this policy, as [SECURITY.md](../SECURITY.md) describes. Once releases are signed, you can also write to SignPath at support@signpath.io.
