# 3. Scan through documented APIs

Accepted, December 2026.

## Context

The fastest disk analysers read the NTFS file table directly. That needs administrator rights and depends on the file system's internal format.

## Decision

List folders with `GetFileInformationByHandleEx` and `FileIdExtdDirectoryInfo`, in parallel. One call returns names, sizes, allocated space, attributes, link type and file IDs for a batch of entries.

## Consequences

- No administrator rights, and it also works on ReFS and other file systems.
- Hard links are counted once, because the file IDs are part of the listing.
- It is slower than reading the file table. A first scan of 773,572 files took 10.1 seconds on one desktop PC, which is quick enough.
- Folders the user cannot read are not counted. The page says how much space that leaves unexplained.
