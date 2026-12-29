# Security

## Report a problem

Please use [private vulnerability reporting](https://github.com/Itskorrah/system-lens/security/advisories/new) on GitHub. If that page is not available, open an issue that says you have a security report, without the details.

This is a small open-source project with no guaranteed response time. Only the latest release gets fixes.

## What counts

SystemLens can move and delete files and change startup entries and settings, so these matter most:

- a way to make it change something the user did not review
- a path, link or file name that gets past the protection of Windows and app folders
- content in a file name, app name or event that the app treats as an instruction
- any network traffic, or private data written outside `%LOCALAPPDATA%\SystemLens`

SystemLens runs without administrator rights unless you choose otherwise. It does not defend against software that already runs as the same user, because that software can change the same files directly.

## Downloads

Releases are built by GitHub Actions from a tag and come with SHA-256 checksums. They are **not** digitally signed. The [code signing policy](docs/CODE_SIGNING_POLICY.md) says what is planned.
