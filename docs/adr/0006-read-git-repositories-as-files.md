# 6. Read Git repositories as files

Accepted, December 2026.

## Context

SystemLens shows which Git repositories hold work that exists only on this PC. A scan can turn up any repository, including one unpacked from a stranger's archive, so none of them is trusted.

There were three ways to read one:

- **Run `git status`.** Git's documentation says that it is not safe to run Git commands in a `.git` folder from an untrusted source, because its settings and hooks are carried out in the usual way. `core.fsmonitor` names a program, and so does every `filter.<name>.clean`. A repository chooses its own filter names, so no fixed list of switches turns them all off. `safe.directory` checks who owns the files, which does not help with an unpacked archive. `git status` also writes to the index unless told not to.
- **Use libgit2.** It does not run hooks, but it adds a native library that would parse untrusted files outside the protection of .NET.
- **Read the files.** Git documents its index, pack, loose object and ignore formats.

## Decision

SystemLens reads the files itself, in managed code, and never starts a program. It reads the settings only for facts such as the names of remotes. It never acts on a setting that names a program or includes another file.

- Links are not followed, and files that are only online are not opened. A path that a repository names, such as the place of a linked working folder, must be on a local drive. Otherwise a repository could make Windows sign in to a stranger's server.
- Names in the index are only compared with a folder listing. They never become a path to open.
- Sizes, counts and depth are limited, one by one and in total, because a small file can stand for many gigabytes. Each repository has a time limit.
- What cannot be read is unknown, with the reason. It is never counted as zero.

"Not pushed" means commits on local branches that no remote-tracking branch contains. That is what Git last heard from the server, because SystemLens does not contact it.

## Consequences

- Git does not have to be installed, and no setting in a repository can run anything.
- Tests compare the answers with real Git, on repositories they make in a temporary folder.
- References kept as a "reftable" are not read yet, so such a repository is shown as unknown. Git 3.0 plans to use that format for new repositories, so support will be needed. A split index and a sparse index are unknown too.
- When a file passes through a filter, such as Git LFS, SystemLens cannot repeat what the filter does. If only the date of such a file changed, the result is "could not be compared".
- A difference in line endings alone is not counted as a change.
- Commits that only a tag or the reflog can reach are not counted, and bare repositories are not listed.
