### FileCopyTool

![AgentKit Tools File Structure](FileView.svg)

The `FileCopyTool` class publishes the `file_copy` tool.

#### Purpose

To copy one source file the access policy permits the agent to read to one destination path the
policy permits the agent to write. It copies the file as an entity, regardless of content type.

The source is not changed. The destination is refused when it already exists unless the caller sets
`overwrite` to `true`, making replacement an explicit act rather than an accidental side effect.

#### Data Model

The class is static and holds no state. A constructed tool holds exactly one captured value — the
`PathPolicy` supplied at construction — and that value is immutable.

| Member | Type | Invariant |
| ----------------- | -------- | -------------------------------------------------------- |
| `ToolName` | `string` | `file_copy`; public constant; carries the prefix |
| `ToolDescription` | `string` | Non-empty; names source, destination and overwrite |
| Denial messages | `string` | Tool-composed constants; policy denials come from policy |

The model supplies `source`, `destination`, and optional `overwrite`. `overwrite` defaults to
`false`.

#### Key Methods

##### Create(PathPolicy policy)

Creates the tool. `internal` rather than public, because the pack is the unit of attachment.

**Preconditions:** `policy` is non-null.

**Algorithm:** validates `policy`, then builds a guarded synchronous delegate with defaulted
`source`, `destination`, and `overwrite` parameters.

**Postconditions:** the returned tool carries `ToolName`, carries a non-empty description, and is
governed by the supplied policy for the rest of its life.

##### The tool delegate: `(string? source = null, string? destination = null, bool overwrite = false)`

**Algorithm**, in this order:

1. A missing source or destination is refused as `InvalidRequest`.
2. The source is checked with `policy.TryResolveRead` (the lexical read decision).
3. The destination is resolved with `policy.TryResolveWrite`.
4. The source is opened with `PathAccess.TryOpenRead` (`policy.Open()`), which applies the grants, the security
   level, the parents of a delegated policy and the deny patterns on the real path to the file the file system actually
   opened. A refusal is returned as that access states it; a directory source is refused as `InvalidRequest` and a
   missing source as `TargetNotFound` with a plain statement of the fact, naming no other tool. The tool never opens or
   copies the source by path.
5. A destination directory is refused.
6. A destination that is a link, existing or dangling, is refused as `PathNotPermitted`, with or without `overwrite`,
   because writing would follow it to its target. This is a pre-flight on the final component only; a link in a
   destination ancestor is not confined until the write side is opened through the file system (a later release), as
   for every write tool.
7. An existing destination file is refused unless `overwrite` is `true`.
8. A missing destination parent is refused; the tool creates no directory.
9. The destination is opened without truncating it: `FileMode.CreateNew` when it does not exist, `FileMode.Open` when
   it exists (and `overwrite` is `true`).
10. The opened destination is compared with the source by **file identity** (FileScope's `FileId`, which follows links
    and hard links; no spelling is compared). When they are the same file — the destination reaches the source through
    a folder link in its path or is a hard link of it, or the file system refuses the destination open because the
    source handle holds the same file — the call is refused as `InvalidRequest` ("Name a different destination.") and
    nothing is truncated. When either identity cannot be read the copy is refused too, since nothing proves the files
    differ. A destination this call created is removed on that refusal.
11. Only then is the destination truncated (`SetLength(0)`) and the content copied from the opened source stream; the
    tool returns a confirmation, with the reduced-guarantees note when the source was read with reduced guarantees. A
    destination this call created is removed if the copy fails.

**Accepted until step B.** FileScope exposes file identity by path, not by open handle, so the comparison reads both
paths' identity after the destination is open; a swap of either path in that window is the same race the write side
(step B) closes by writing through the confined file system. With `overwrite` the copy replaces the content in place, so
a copy that fails mid-stream leaves the existing destination truncated or partial; the tool stages no temporary file.
Both are accepted until step B.

The lexical decisions happen before file-system observations, so a refused source or destination discloses nothing
about existence outside permitted locations.

#### Error Handling

Everything a model controls produces a returned refusal. The only exception the unit raises is
`ArgumentNullException` for a null policy at construction.

File system failures are caught by explicit classification — `IOException`,
`UnauthorizedAccessException`, `NotSupportedException`, `SecurityException` — and reported as an
`InvalidRequest` refusal that the file could not be copied.

**Overwrite is opt-in.** The default path is refusal, and the refusal names the `overwrite` flag so a
model can retry only when replacement was intended.

#### Dependencies

`PathPolicy` for read and write endpoint decisions, `PathAccess` and `PathFile` for the confined read of the source,
`ToolResult` for results, and `GuardedToolFactory` for construction. `LinkGuard` classifies a destination link, and
FileScope's `FileId` decides by identity whether the destination is the source file. From the
Base Class Library it uses `Directory`, `File`, `FileStream`, `Path`, and file-system exceptions. `AIFunction`, from
`Microsoft.Extensions.AI.Abstractions`, is the constructed tool type.

#### Callers

`FilePack.CreateTools` is the only caller of `Create`, and the constructed tool is invoked by the
agent runtime an application composed it into. Nothing else in this package calls the unit.
