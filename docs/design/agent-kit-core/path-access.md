## PathAccess

![AgentKit Core Structure](AgentKitCoreView.svg)

The `PathAccess` class is the read access of one tool call: it applies a policy's grants to each file a tool opens, at
the policy's security level, so a link, a hard link or a folder changed after the policy was built cannot carry a read
outside them. It is accompanied by the types a tool consumes from it: `PathFile`, `PathRefusal` and `PathRefusalKind`.

### Purpose

`PathPolicy` decides on paths as written; it cannot see a link, because it never looks at the file system. `PathAccess`
exists so that the decision a read depends on is also made by the file system, on the file actually opened. A tool asks
`PathAccess` for the file, and receives either a stream the file system has already confined to the grants or a refusal
in AgentKit's own words. The tool then makes no path decision of its own, which is what keeps the decision in one place.

Seven properties shape the design:

- **One per call, cheap to create.** `PathPolicy.Open` creates it, the tool reads through it and disposes it. It owns
  one read-only file scope over every granted location, read-write grants included, so a grant it reads from carries
  access only. Creating a scope costs about a millisecond, so a call creates one rather than a policy holding a
  long-lived scope whose roots could go stale.
- **Two checks, in order.** The policy's lexical decision (`TryResolveRead`) runs first on the path as written: grants,
  deny patterns, and the denial map the model already knows. Only then does the file system open the file under the
  chosen level and judge the file it actually opened. The deny patterns are applied once more to the real path of that
  file, below the real root of a grant. A path the lexical check accepts can still be refused by the file system, and
  never the reverse: the file system's check can only narrow.
- **Level 1 reads through a scope with no roots.** A trusted policy (`PathPolicy.Unrestricted`) creates a read-only
  scope that follows links, with no roots, so even a trusted read goes through the same open and cannot write. The deny
  patterns still apply to the real path.
- **A delegated policy is checked through its parents.** A policy made by `PathPolicy.Narrowed` has a `Parent`, and the
  access holds one `PathAccess` for each parent (`_parent`, built from the same factory). After the file system opened
  the file for the delegated policy's own roots, each parent, nearest first, is asked about the same resolved path with
  a metadata query on its own scope (`TryGetInfo`): it must allow the entry and report the same real path
  (`PathIdentity.Comparer`; a path that differs means the entry changed between the two lookups, and the read is
  refused). Then every level's deny patterns are applied to that real path. The content is read only from the handle the
  delegated scope opened, after every parent agreed, and nothing is remembered between calls. A level-1 parent has no
  roots and contributes only its deny patterns; a parent whose scope could not be created refuses the child with its own
  stored explanation. The delegated agent therefore reaches the intersection of independent decisions: a grant that
  leads outside the parent through a link yields entries the parent refuses, at levels 2 and 3, and a stricter level at
  any depth wins on every axis. The cost is one scope per level and one metadata query per level per call (per folder,
  not per file, in a listing).
- **A location that does not exist is not granted.** A grant whose root is missing is left out of the scope; the refusal
  that results names the root and says it is not granted until it exists. When no granted location exists, or the scope
  cannot be created (a network share, a FAT or exFAT file system, or one not known to be local, without
  `AcceptReducedGuarantees`), the failure is stored once and every later call returns it: the access fails closed, and
  loudly on the first call.
- **Refusals are AgentKit's own words.** The file-scope library's messages embed the path as AgentKit passed it, which
  is an absolute host path. They are never relayed. `PathAccess` maps each fault to its own message, which names the
  path as the model wrote it or relative to the working directory, never as a host absolute path, never the target a
  link leads to, and says how to resolve the refusal: which setting of the security to change, or that an unrestricted
  policy exists.
- **Listing never enters a link.** An enumeration lists through the scope without opening each file, so a hard-linked
  file is listed and is refused when read. A folder link is never entered; a link that resolves to a file is listed only
  when the level follows it and every parent of a delegated policy confirms the file it leads to, as a read would.

The access is not thread-safe, because one call owns it; the policy that creates it is.

### Data Model

`PathAccess` holds:

- `_policy` (`PathPolicy`): the policy whose grants, deny patterns and level apply.
- `_reader` (`Scope?`): the read-only file scope over the granted locations; `null` when creation failed.
- `_failure` (`PathRefusal?`): the refusal every call returns when the scope could not be created.
- `_parent` (`PathAccess?`): the access of the parent policy; `null` for a policy created directly. Disposed with this
  one.
- `_missingRoots` (`List<string>`): granted locations that do not exist, so a refusal can name them.
- `_realRules` (`Lazy<(PathRule, string?)[]>`): each grant with its real root, resolved when the first deny filter runs.
- `Resources` (`IResourceResolver`): the scope behind a decorator that rewrites refusals; for a document renderer.

`PathFile` (the opened file) exposes:

- `Path` (`string`): the absolute path the policy resolved the request to, as spelled; reported to the model, never the
  real location.
- `Stream` (`Stream`): the readable, seekable stream over the file.
- `Length` (`long`): the length in bytes when opened.
- `ReducedGuarantees` (`bool`): whether it was opened with reduced guarantees under `AcceptReducedGuarantees`.
- `ReducedGuaranteesNote` (`const string`): the one fixed line a tool adds to a result read with reduced guarantees.

`PathRefusal` (a record) and `PathRefusalKind` carry a refusal:

- `Reason` (`DenialReason`): the reason a tool reports to the model: `PathNotPermitted`, `TargetNotFound` or
  `InvalidRequest`.
- `Kind` (`PathRefusalKind`): `Denied` (outside the grants, a protected name, a link, a hard link, reduced guarantees),
  `NotFound`, or `NotAFile`.
- `Message` (`string`): the explanation for the model, which says how to resolve it.

Invariants:

- `_reader` is null exactly when `_failure` is non-null; one of the two is always set.
- Every refusal message is composed from the request as the model wrote it or a location relative to the working
  directory; no message contains a host absolute path or the location a link leads to.
- A `PathFile` reports `Path`, never the real path; the real path is used only for the deny-pattern filter and for
  the parent comparison.
- The scope is read-only whatever the grant's access level, so nothing opened through it can be written.

### Key Methods

#### PathAccess(PathPolicy policy, string baseDirectory, Func&lt;ScopeOptions, Scope&gt; factory)

Internal constructor, reached through `PathPolicy.Open` (which passes the file-scope library's own factory) and through
an internal overload tests use to simulate a file system the machine does not have.

**Algorithm:** collect each granted root; a root that does not exist is recorded in `_missingRoots` and left out, and
duplicates (compared by file identity) are dropped. At levels 2 and 3, when no root remains, store a refusal that says
no location is permitted, or that none of the permitted locations exists yet. Otherwise create one read-only scope with
the base directory, the policy's link mode, the roots (none at level 1), `AllowHardLinks` and `AcceptReducedGuarantees`.
A creation failure of the library's two exception types is stored as a refusal that names the location, the reason
(network share, FAT or not known to be local) and the opt-in.

**Postconditions:** never throws for a path or file system reason.

#### TryOpenRead(string? path, out PathFile? file, out PathRefusal? refusal)

Opens a file for reading when the policy and the file system both permit it.

**Algorithm:**

1. Run the lexical decision `PathPolicy.TryResolveRead`; a refusal there is returned unchanged in the denial wording the
   model already knows.
2. If the scope could not be created, return the stored failure.
3. Open the resolved path through the scope. A refused open is mapped to a refusal by the fault table below.
4. For a delegated policy, ask each parent in turn (`ParentsConfirm`): its stored failure refuses; a level-1 parent is
   skipped; otherwise its scope's `TryGetInfo` of the same path must allow it (a refusal is mapped by the fault table of
   the parent's own access) and must report the same real path as the opened handle. Any refusal disposes the handle
   unread. A parent's reduced-guarantee report is carried into the `PathFile`.
5. Apply the deny patterns to the real path of the opened file, at this level and at every parent
   (`DeniedOnRealPath`). On a match, dispose the handle unread and refuse as a protected pattern.
6. Return a `PathFile` carrying the lexical path.

**Postconditions:** on `true`, `file` is open and the caller disposes it; on `false`, `refusal` is set and nothing is
open. A directory is a `NotAFile` refusal and a missing file a `NotFound` refusal, so each tool keeps its own wording
for those two cases through `PathRefusal.ToResult`.

**Fault table.** One mapping turns a refused decision into AgentKit's message. Every refusal is of kind `Denied` with
reason `PathNotPermitted` unless stated otherwise:

- *not found*: kind `NotFound`, reason `TargetNotFound`; the path does not exist.
- *not a regular file*: kind `NotAFile`, reason `InvalidRequest`; the path is not a regular file.
- *link refused (level 3)*: the link as the model wrote it; level 3 refuses links; grant its target and use
  `LinkMode.Within`, or choose an unrestricted policy.
- *outside the roots after a link (level 2)*: the link leads outside every permitted location; grant the target, or
  choose an unrestricted policy.
- *outside the roots, no link*: the path is outside every permitted location, directly or through a link; or the
  granted location it is under does not exist.
- *hard link refused*: more than one hard link; set `AllowHardLinks`, or choose an unrestricted policy.
- *network or reduced refused*: a network share, FAT or not known to be local; set `AcceptReducedGuarantees`, or choose
  an unrestricted policy.
- *denied*: the path matches a protected pattern and is withheld, followed by the remedy
  `PathPolicy.ProtectedPatternRemedy`: choose a different file, or ask the host to narrow the pattern. The remedy names
  no host path and no pattern.
- *anything else*: reason `InvalidRequest`; the path could not be read, with the fault name.

#### EnumerateFiles(string? directory, string searchPattern)

Lists the files beneath a directory that a read would permit, as the paths a read accepts.

**Algorithm:** resolve the directory lexically as `TryResolveRead` does (omitted denotes the working directory), then
walk it recursively through the scope's listing. For a delegated policy every visited folder is also confirmed by each
parent (`ParentsConfirm`, one metadata query per folder per level), so a root that leads outside a parent lists nothing.
For a folder entry, enter it only when the lexical decision permits it (a deny pattern naming the folder keeps the walk
out of it). For a file entry that matches the search pattern, accept it when the lexical decision permits its path and
the deny patterns of every level do not match its real path, which is the listing's real path joined with the entry
name, so no handle is opened per file. A link entry is never entered; one that matches the pattern is classified with
one information call and listed only when it resolves to a file the level follows **and** every parent confirms the real
path it leads to (`ParentsConfirm`, the same call a read makes), so a listing never names a link a composed read would
refuse.

**Preconditions:** `searchPattern` non-null and non-empty; otherwise `ArgumentException`.

**Postconditions:** a refused or missing directory, and every refused or unreadable entry, yields nothing rather than an
error, so a caller lists freely. A hard-linked file is listed and refused when read: opening a handle per file would
cost far more than listing a large tree, and the read is the decision that matters.

#### Resources

The scope behind two decorators: one applies the parents' confirmation and the deny patterns to each referenced
resource, as written and on its real path, and one rewrites each refused reference into AgentKit's words by the same
fault table, so a composite document (an
SVG image, a PlantUML include, a Vega-Lite data URL, an OpenSCAD include) is held to the level and grants of a file a
tool opens. A refusal the filter worded itself (a parent's refusal, a protected name) travels as the decision's hint and
is kept as written, so a parent's remedy is not relabeled as a protected pattern. Relative references resolve against
the base directory given to `Open`. When the scope could not be created,
every reference is refused with the stored explanation.

#### Dispose()

Releases the scope and the parent access. It is safe to call when no scope was created.

#### PathFile members

`Stream` and `Length` delegate to the opened file; `ReducedGuarantees` is the file's flag or any parent's; `Path` is the
lexical path; `Dispose` releases
the handle. A tool reads `Stream` (sniffing for binary content and seeking back is supported because it is seekable) and
reports `Path`.

#### PathRefusal.ToResult(string? notFoundMessage, string? notAFileMessage)

Builds the denial result a tool returns. For a `NotFound` refusal it uses the tool's own text when given, for a
`NotAFile` refusal likewise, and the refusal's message in every other case, so each tool keeps the wording its model
already knows for a missing file or a directory while every confinement refusal passes through unchanged.

#### Deny filter on the real path (private)

Resolves each grant's real root once and refuses a real path unless some grant whose real root contains it does not
match a deny pattern on the grant root's own final name or on the segments below that root
(`DenyFilter.PermitsRealPath`, patterns ignoring case). A name above a grant's root is therefore never held against the
grant, but a pattern naming the root itself is honored even when the root is reached through an alias, and overlapping
grants keep the allow-wins rule of the lexical decision. At level 1 the single unrestricted rule matches on the whole
real path. The filter is skipped at a level when no grant of it carries a deny pattern, and is applied at every level of
a chain, so the patterns of a delegated policy and of its parents are a union. It is AgentKit's own: FileScope refuses
deny patterns where links are followed, so a level-1 policy keeps it permanently, and for levels 2 and 3 the body of
`DenyFilter` is what would be replaced by the library's patterns if they were adopted, with the composition unchanged.

#### Comparing paths

Wherever the access compares paths it uses FileScope identities or the real path of an opened handle, never the spelling
as written: roots are de-duplicated with `PathIdentity.Comparer`, the parent comparison is `PathIdentity.Comparer` on
two handle paths, and the real-root test is `PathIdentity.Comparison`. The remaining spelled comparisons (`IsUnder`,
used only to name a missing root in a refusal) are message aids. The write tools are not in scope here: they remain on
the lexical decision until step B.

### Error Handling

| Condition | Handling |
| --- | --- |
| Path denied by the lexical decision | Handled locally; refusal carries the policy's denial text |
| Scope cannot be created | Handled locally; stored, returned by every later call, names the opt-in |
| No granted location exists | Handled locally; refusal says none exists yet and to create it |
| Open refused by the file system | Handled locally; mapped by the fault table to a refusal |
| A parent refuses the entry | Handled locally; the parent's refusal, handle disposed unread |
| A parent's scope was not created | Handled locally; the parent's stored refusal, handle disposed unread |
| A parent reports another real path | Handled locally; refusal asking to try again, handle disposed unread |
| Opened file matches a deny pattern | Handled locally; handle disposed unread, protected-pattern refusal |
| Directory to list refused or missing | Handled locally; empty result |
| Entry unreadable during a listing | Handled locally; skipped |
| Null or empty `searchPattern` | `ArgumentException` propagates (a programming error) |

The dividing line is the one `PathPolicy` keeps: programming errors propagate, and anything a model can produce is
returned as a refusal. The library's refusal text is discarded in every case.

### Dependencies

- **PathPolicy** — supplies the grants, the security level, the lexical decision and the location description a
  refusal uses; see *PathPolicy Unit Design*.
- **PathRule** — judges the deny patterns on a real path below a real root; see *PathRule Unit Design*.
- **PathSecurity** — supplies the link mode and the two flags handed to the scope; see *PathSecurity Unit Design*.
- **ToolResult** — a refusal becomes a denial result with a `DenialReason`; see *ToolResult Unit Design*.
- **FileScope** — creates the scope, opens and lists through it, and provides the resolver interface; see *FileScope
  Design*.

### Callers

`PathPolicy.Open` creates every instance. Within the AgentKit packages the read tools consume it: `text_file_read`,
`text_file_search`, `text_file_copy_lines`, `markdown_outline`, `file_list`, the image family's input paths, and
`image_view` and `diagram_render` through `Resources`. `AgentPack` builds the child policy a sub-agent's tools open
their access from. A host's own tools call `Open` the same way.
