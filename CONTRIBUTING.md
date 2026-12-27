# Contributing

Thank you for helping. Bug reports from different hardware are as useful as code, because one PC cannot show how Windows behaves on all of them.

## Report a problem

Open an issue with the SystemLens version, your Windows version and what you expected. "Copy as text" on the This PC page gives hardware details without serial numbers or addresses. Look through any text or screenshot before you post it, since paths can contain your name.

Report security problems privately. See [SECURITY.md](SECURITY.md).

## Set up

Install the .NET 10 SDK. Nothing else is required. `dotnet build` and `dotnet test` work from the root folder.

If your clone is in a synced folder such as OneDrive, move the build output elsewhere with a `Directory.Build.local.props` file, which Git ignores:

```xml
<Project><PropertyGroup><ArtifactsPath>C:\build\systemlens</ArtifactsPath></PropertyGroup></Project>
```

## Make a change

1. Read the rules in [AGENTS.md](AGENTS.md). They apply to people too.
2. Branch from `main` and keep each pull request to one subject.
3. Add a test that fails without your change.
4. Run `dotnet format`, `dotnet build` and `dotnet test`.
5. For interface changes, attach screenshots made with `--demo --capture <folder>`.

Good first contributions are a new explanation in `topics.json`, a clean-up location in `cleanup-catalog.json`, or a diagnostic rule. Each needs an official source for what it claims.

Contributions are licensed under Apache 2.0, like the rest of the project.
