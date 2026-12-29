## PathPolicy

![AgentKit Core Structure](AgentKitCoreView.svg)

The `PathPolicy` class holds the one working directory relative paths are anchored to, the
zero-or-more access grants that permit locations, and the one security level that says what links
may do, keeping addressing, permission and traversal orthogonal. It provides the lexical decision
on a path as written, and opens the per-call `PathAccess` through which the file system confines
every read.

### Purpose

`PathPolicy` exists so that a tool never has to decide for itself whether a path is acceptable.
It resolves a requested path, consults the grants the application supplied, and returns either the
permitted location or a denial the model can act on. That decision is lexical: it is made on the
path as written and never looks at the file system, so it cannot see a link. A read is therefore
decided twice: the lexical decision first (`TryResolveRead`), then the file system's decision on
the file actually opened, made by the `PathAccess` that `Open` creates at the policy's
`PathSecurity` level. The write side still uses the lexical decision alone (`TryResolveWrite`).

Nine properties shape the whole design of this unit:

- **Working directory and grants are orthogonal.** The working directory is the single anchor a
  relative path resolves against, and nothing else. It carries zero permission. Grants are the
  permitted locations, each carrying an `AccessLevel`, and nothing else. The working directory is
  often also granted, but need not be; the application grants it whatever permission it should
  have, exactly like any other location.
- **A missing working directory is a programming error.** There is no fallback to
  `Environment.CurrentDirectory`. The process working directory is a process-global value any
  code can mutate and every agent in the process shares, which is unsafe when one application
  runs several agents or sub-agents with different anchors.
- **An ungranted working directory is coherent.** A bare relative name still resolves beneath the
  working directory, and is then correctly denied if no grant permits that location. The denial
  names the locations that are permitted, so the model can re-address the request.
- **Permission is grant-based.** A read is permitted when any grant allows the resolved path. A
  write is permitted only when a `ReadWrite` grant allows it. `ReadWrite` therefore implies read,
  a read-only grant never authorizes a write, and "read here, write there" is expressed as two
  grants of different levels.
- **One security level per policy.** What a link may do is a property of the whole policy, a
  `PathSecurity`, not of a grant: level 3 (the default) refuses links, level 2 follows a link only
  to another granted location, and level 1 trusts the whole file system. Level 1 has no roots, so
  it exists only as `PathPolicy.Unrestricted`; mixing "may read anything" with rooted grants in
  one policy is not expressible. A sub-agent inherits the level and may only be stricter.
- **A narrowed policy is composed with its parent, never compared with it.** `Narrowed` derives a policy for a
  delegated agent that keeps its parent. A decision of the narrowed policy is the decision of its own grants and level
  *and* of each parent's, so what a delegated agent can reach is the intersection of independent decisions. Nothing
  compares grant locations or deny patterns between levels, which is why a grant that lies outside the parent, or leads
  there through a link, can only be inert, and why a parent's pattern cannot be dropped or replaced.
- **The file system has the last word on a read.** A path the lexical decision permits is opened
  through `Open`, whose file scope judges the file actually opened, so a link created after the
  policy was built is still refused. The refusal is worded by AgentKit, never relayed from the
  file-scope library, and names no host absolute path.
- **A refusal is a return value, not an exception.** An exception raised while a model is calling
  a tool ends the agent's turn and strands it with no way forward. A returned denial lets the
  model read the reason and choose a permitted path instead, which turns a refusal into a
  recoverable step. No path a caller supplies — including none at all — is an exception; only
  programming errors such as a missing grant collection are.
- **Denials disclose the truthful permission map.** A denial states, in order, what was asked for,
  how a relative request was interpreted when it was joined to the working directory, and the
  permitted locations with their access levels. If no locations are permitted, it says so. Both
  the interpretation and the permitted locations are stated relative to the working directory —
  `.` for the working directory, `session` or `../session` for others — so the map is complete
  and directly addressable while the transcript, which leaves the host, never carries the
  working directory or a resolved target as a host absolute path. Only a grant with no relative
  form (another volume) is named absolutely. An earlier design stated every location absolutely;
  that disclosure added nothing the model could use and is reversed.
- **Tool output mirrors the caller's dialect.** A tool result is a demonstration the model
  imitates. Absolute input produces absolute output. Relative input, including the discovery case
  where no path was supplied, may produce relative output only when the working directory itself
  is granted and the result lies within it; otherwise the result is absolute so a wrong target is
  visible.

**Transition hazard.** An application that starts with a single granted working directory gets the
relative dialect: listings report bare relative names and the model imitates them. If the
application later adds a second granted location, paths under that second location switch to the
absolute dialect, and nothing else warns the application that the move happened.

A policy is immutable after construction and is safe for concurrent use.

### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `WorkingDirectory` | `string` | Real anchor a relative request resolves against; grants nothing. |
| `Grants` | `IReadOnlyList<PathRule>` | Permitted locations, each carrying its own access level. |
| `Limits` | `ToolLimits` | Ceilings every tool governed by this policy observes. |
| `Security` | `PathSecurity` | How links, hard links and reduced guarantees are treated; one level per policy. |
| `IsUnrestricted` | `bool` | Internal: whether this is a level-1 policy (no roots, links followed). |
| `Parent` | `PathPolicy?` | Internal: the policy this one was narrowed from; each decision is also its parent's. |
| `HasDenyPatterns` | `bool` | Internal: whether any grant here has a deny pattern, so a read can skip the filter. |
| `WorkingDirectoryIsGranted` | `bool` | Whether the anchor is itself permitted for reading, here and in every parent. |
| `AnyLocationIsWritable` | `bool` | Whether any grant permits writing, and every parent can write too. |
| `PlaceholderPaths` | `string[]` | Literal words a model sends in place of an absent path. |
| `_grants` | `PathRule[]` | Private copy of the grant collection; never changes. |
| `_workingDirectoryPrefix` | `string` | Anchor with a trailing directory delimiter for containment. |

Invariants:

- `WorkingDirectory` is non-null, non-empty, absolute and already resolved to its real location.
- `WorkingDirectory` is only an addressing anchor. It never grants read or write access.
- `Grants` is non-null for the lifetime of the policy, may be empty, and contains no null entry.
- Every grant is permission only. It never changes how a relative path is resolved or how a link is treated.
- Limits and Security are non-null for the lifetime of the policy.
- A policy built from grants has `Security.LinkMode` of `Block` or `Within`; `Follow` exists only on a policy made by
  `Unrestricted`, which holds exactly one rule with no root.
- `WorkingDirectoryIsGranted` is true only when some grant allows the working directory to be
  read.
- `AnyLocationIsWritable` is true only when at least one grant carries `AccessLevel.ReadWrite` and the parent, when
  there is one, can write too. It is independent of `WorkingDirectoryIsGranted`: either may be true while the other is
  false.
- All three booleans are computed once during construction and never change, because `_grants` is
  copied at construction and never mutated.

### Key Methods

#### PathPolicy(string workingDirectory, IEnumerable&lt;PathRule&gt; grants)

Creates a policy with the library's documented resource ceilings, at the default security level (level 3,
`PathSecurity.Default`).

The working directory is required, resolved once through `RealPathResolver`, and carries no
permission of its own. The grant collection may be empty, producing a valid policy that permits
nothing. This is useful for a fully confined agent that must receive denials with recovery
information rather than accidentally inheriting process-wide file access.

A single granted working directory is written explicitly as
`new PathPolicy(root, [PathRule.ReadWrite(root)])`. That spelling is intentionally longer than a
factory because it makes the permission grant visible at the call site.

**Throws:** `ArgumentException` when `workingDirectory` is missing or empty;
`ArgumentNullException` when `grants` is null or contains a null entry.

#### PathPolicy(string workingDirectory, IEnumerable&lt;PathRule&gt; grants, ToolLimits limits)

The same contract, with resource ceilings stated explicitly. The ceilings ride with the policy
rather than being passed per call so that every tool a host governs observes one budget.

This constructor is also where the dialect transition is called out: adding a second granted
location changes how paths under that second location are reported. The second location cannot be
named relative to the working directory, so tool output for those paths is absolute even when the
single-grant configuration previously produced relative names.

**Throws:** `ArgumentException` when `workingDirectory` is missing or empty;
`ArgumentNullException` when `grants` or `limits` is null, or when `grants` contains a null entry.

#### PathPolicy(string workingDirectory, IEnumerable&lt;PathRule&gt; grants, ToolLimits limits, PathSecurity security)

The same contract at a chosen security level: level 3 (`Block`) or level 2 (`Within`). The three constructors funnel
through one private constructor, so there is one construction path. A `security` whose `LinkMode` is `Follow` is
refused, because level 1 has no roots: the message says to use `PathPolicy.Unrestricted`.

**Throws:** `ArgumentException` when `workingDirectory` is missing or empty, or when `security` follows links;
`ArgumentNullException` when `grants`, `limits` or `security` is null, or when `grants` contains a null entry.

#### Unrestricted(string workingDirectory, AccessLevel access, IEnumerable&lt;string&gt;? denyPatterns, ToolLimits? limits)

Creates a level-1 policy: the host trusts the whole file system, so there are no roots and links are followed. The
access level says whether the agent may only read or may also write; the deny patterns, which only narrow, are how
credential material is kept out of a wide read. Internally the policy holds one rule with no root (the internal
`PathRule.Unrestricted`), so the denial map, the dialect rules, `DiscoveryRoots` (the working directory),
`WorkingDirectoryIsGranted` and `AnyLocationIsWritable` behave as they did when an unrestricted grant was public. Its
`Security` is `Follow` with both flags `false`, the loosest level, so a child can only be as loose or stricter.

**Throws:** `ArgumentException` when `workingDirectory` is missing or empty, or a deny pattern is null or empty.

#### Narrowed(IEnumerable&lt;PathRule&gt;? grants, PathSecurity? security, AccessLevel? access)

Derives the policy of a delegated agent, which can reach nothing this policy cannot. The result keeps this policy as
`Parent`, its working directory and its limits, and is **composed** with it: `TryResolve` permits a path only when the
result's own grants of the required access permit it and the parent's decision does too (`Permits`), and `PathAccess`
asks the parent's scope about the opened entry (see *PathAccess Unit Design*).

**Rules** (typed shape checks; each failure is an `ArgumentException`):

1. A `security` looser than this policy's is refused (`PathSecurity.IsAtLeastAsStrictAs`).
2. Under a level-1 policy (no roots), stated grants and a contained level go together, or neither is stated.
3. `access = ReadWrite` is refused where `AnyLocationIsWritable` is false. `access = ReadOnly` caps the whole result:
   inherited and stated grants are rebuilt read-only (`PathRule.AsReadOnly`), and a level-1 parent yields a level-1
   read-only policy.
4. Nothing differing (no grants, the same security, no write cap that changes anything) returns this policy.

No grant location or pattern is compared with the parent's. A stated grant outside the parent is inert: the parent
refuses what it permits.

**Throws:** `ArgumentException` for the cases above; `ArgumentNullException` when a stated grant is null.

#### Open(string? baseDirectory)

Creates the `PathAccess` of one tool call: the file system confines each file the tool opens to the grants, at this
policy's `PathSecurity` level. The base directory is the folder relative references of a document resolve against and
defaults to the working directory. It is cheap to create, is meant to be created per call and disposed, and never throws
for a path or file system reason. See *PathAccess Unit Design* for the per-call flow, the fault table and the refusal
wording. An internal overload takes the file-scope factory, the seam tests use to simulate a network share or a FAT file
system the machine does not have.

Opening is per call rather than per policy because the access holds a handle to the granted locations as they are at
that moment: a root created after the policy was built is granted by the next call, and a policy shared between agents
holds no file system state.

#### TryResolveRead(string? path, out string? realPath, out string? denialMessage)

The lexical pre-check of a read: resolves a path as written and confirms that some grant permits it.

**Preconditions:** none. `path` may be absolute, relative, or absent; it need not exist. A
relative path is interpreted against `WorkingDirectory`. An omitted, empty, whitespace or
placeholder path denotes the working directory itself.

**Postconditions:** on success the method returns `true`, `realPath` is the normalized location the
caller may read, and `denialMessage` is `null`. On refusal it returns `false`, `realPath` is
`null`, and `denialMessage` states the reason, the request, any working-directory interpretation,
and the permitted locations. No path a caller supplies produces an exception.

This is the lexical read decision in the library, and `PathAccess` runs it first on every open and on every listed
candidate. It looks at no file, so a permitted result is not yet permission to read: the read goes through `Open`, which
has the file system judge the file actually opened. The write side still stops here.

#### TryResolveWrite(string? path, out string? realPath, out string? denialMessage)

The same lexical contract for writing, consulting only grants whose access level is `ReadWrite`. A path
that is readable is not thereby writable; a read-only grant never authorizes a write. The
interpretation of a relative or omitted path is identical to the read case, because an agent that
could read a file under one name and not write it back under the same name would be unusable.

Denials for write requests enumerate all grants with their access levels, including read-only
locations, so the model can distinguish "wrong place" from "right place, wrong permission."

The write side is unchanged by the security level: a write tool still decides on the path as written and guards links
itself, until the file-scope library's write support is adopted in a following release. A link inside a read-write grant
is therefore not yet confined for writing by the level.

#### AnyLocationIsWritable

Reports whether any grant permits writing, anywhere.

**Algorithm:** at construction, tests each grant's access level for `ReadWrite` and stores the
result. The scan happens once; reading the property later performs no work.

**Preconditions:** none. The property is available for the whole lifetime of the policy.

**Postconditions:** `true` when at least one grant carries `AccessLevel.ReadWrite`, whatever its
root, whether or not that root is the working directory, and whether or not that root exists.
`false` for an empty grant set and for a policy whose every grant is `ReadOnly`.

This is the second of the two whole-policy questions — `WorkingDirectoryIsGranted` is the first —
that a tool pack can ask before it holds any path to test. It exists so a pack can decide which of
its tools are worth publishing: see the *ToolPack* and *ToolPackBuilder* designs, and the
*AgentKitTools* system design for the per-family consequence.

#### DiscoveryRoots()

Lists the distinct locations a discovery listing should enumerate, one per grant. A rooted grant
contributes its resolved location. An unrestricted grant contributes the working directory,
because there is no bounded location to walk. Duplicates are removed so overlapping grants over
the same location produce one block.

This helper is public because a package boundary already crosses here: the built-in `file_list`
tool consumes it from the separate Tools package to group discovery output under one absolute header per
location, and any third-party tool pack sits in the same position and needs the same grouping. Tools is
only the first consumer, not a privileged one. Exposing where discovery begins does not change the access
decision: each listed file still flows through `PathAccess.EnumerateFiles`, which applies the lexical decision and the
file system's.

#### EmitRelative(string resultRealPath, string? callerInput)

Determines whether a tool should report a result relative to the working directory or as an
absolute path.

A result is emitted relative only when all three conditions hold: the caller did not supply an
absolute path, the working directory is itself granted, and the result lies within the working
directory. A request with no path at all establishes the relative-eligible dialect, so a discovery
listing in a single granted working directory can report bare relative names. A result outside the
anchor is always absolute because a relative name cannot truthfully name it.

#### IsDiscoveryRequest(string? directory)

Reports whether a directory argument means "no directory": null, empty, whitespace, or a
recognized placeholder. It is public because a package boundary already crosses here: the built-in
`file_list` tool consumes it from the separate Tools package so a tool and the policy never
disagree about what "no argument" means, and any third-party tool pack — the first consumer being no
more privileged than the rest — needs the same agreement.

#### IsResolutionFailure(Exception exception)

Private helper classifying an exception as "the path could not be determined or reached" rather
than "the software is defective." The set is enumerated explicitly rather than catching every
exception, so that genuine defects still surface during development instead of being quietly
reported to a model as a denied path.

#### TryResolve(string? path, bool requireWrite, out string? realPath, out string? denialMessage)

Private helper through which both public entry points funnel, so that resolution, failure
handling and denial-message construction exist in exactly one place. Sharing this implementation
is what guarantees reads and writes differ only in which grants they consult.

**Algorithm**, in this order and no other — see *Design Constraints*:

1. Build the absolute candidate: absence denotes `WorkingDirectory`; an absolute request is taken
   as given; every relative request is interpreted against `WorkingDirectory` first, and a unique
   bare-segment alias denotes the matching grant's root only as a fallback, when that
   working-directory interpretation does not resolve to an existing path.
2. Normalize the candidate through `RealPathResolver`, making it absolute with relative segments
   collapsed.
3. For a read, test the resolved location against every grant. For a write, test it only against
   read-write grants. For a narrowed policy the same test must also pass in each parent (`Permits`).
4. On refusal, build a denial that echoes the request, states any working-directory
   interpretation, and enumerates the permitted locations with access levels. The reason comes from
   `ClassifyDenial`; when this policy's own grants permit the path, the refusing parent's reason is used.

#### BuildCandidate(string? path, out bool wasRelative, out string interpretedAbsolute)

Private helper that turns caller input into the absolute candidate that will be resolved. Every
relative request is interpreted against the working directory first — the documented mechanism for
interpreting a relative path — and that interpretation wins whenever it names an existing path. The
bare-segment alias is only a fallback, considered for a bare segment whose working-directory
interpretation does not resolve to an existing path, so an ergonomic courtesy for input a model
guessed at never overrides the documented mechanism; this eliminates the silent wrong-target case
where a request for a folder inside the working directory returned a different granted location
sharing the final folder name. It also records whether a relative request was joined to the working
directory, because only that case is reported as an interpretation in a denial. Absolute inputs and
successful aliases are not reported as "interpreted as" values. The absolute location reported for a
working-directory interpretation is lexically normalized before it is handed to a denial (`.` and
`..` collapsed), while the candidate handed to the resolver is the un-normalized combined path, so
containment is unchanged. The normalization is lexical only, because this value reports how the
request was *read*.

#### NormalizeInterpretedPath(string interpreted)

Private helper that lexically normalizes the absolute location a relative request was interpreted
as, so a denial reports a navigable path rather than one still carrying `.` or `..` segments. It
collapses those segments against the already-absolute input via `Path.GetFullPath` and touches
the file system not at all: this value reports how the request was *read*. Only the reported value
is normalized; the candidate
handed to the resolver is
unchanged. Because the path is caller-controlled, normalization can throw on malformed input; a
denial must never throw, so the same resolution-class failures `IsResolutionFailure` recognizes fall
back to the un-normalized value.

#### CombinedPathExists(string combined)

Private helper that probes whether a working-directory-combined candidate names an existing file or
directory — the existence check that decides whether the bare-segment alias is even considered. It
is an existence check only; it never opens or reads the path, and it governs candidate selection
only, never containment: a probed path that exists is still subject to the unchanged normalization
and grant test. The probe runs unconditionally, on the working directory whether or not
it is granted, so selection stays purely about addressing and never re-couples addressing to
permission. Any failure to determine existence is treated as "does not exist" (the same
resolution-class exceptions `IsResolutionFailure` recognizes), so the probe can never throw out of
`BuildCandidate` and an indeterminate path falls back to the alias exactly as a genuinely missing
one does.

#### AliasGrant(string segment)

Private helper implementing the last-segment alias. A bare input segment — no directory
delimiter, not rooted — that equals the last path segment of exactly one rooted grant resolves to
that grant's real location, but only as a fallback after the working-directory interpretation, and
only when nothing by that name exists in the working directory (see `CombinedPathExists`). If the
same bare segment matches two or more distinct grants, it is ambiguous and is not aliased. It falls
through to the working-directory-relative interpretation and is then denied, with the same-named
locations enumerated, rather than silently guessing the wrong target.

#### BuildDenial(string reason, string? path, bool wasRelative, string interpretedAbsolute)

Private helper constructing a denial in the order the model needs to recover:

1. The request, echoed verbatim, or an explicit marker for no path.
2. The location a relative request was interpreted as, only when the request was joined to the
   working directory, reported by `RelativeToWorkingDirectory` relative to the working directory
   in canonical (lexically normalized) form with `.` and `..` collapsed and forward slashes,
   followed by `(relative to the working directory)`.
3. Under `Permitted locations (relative to the working directory):`, the permitted locations, each
   described by `PathRule.Describe(WorkingDirectory)` with its access level, or a statement that no
   locations are permitted.

For example, a read of `../outside/secret.txt` under a read-only working directory and a read-write
sibling `session` folder produces:

```text
Denied: outside every permitted location.
Requested: "../outside/secret.txt"
Interpreted as: ../outside/secret.txt (relative to the working directory)
Permitted locations (relative to the working directory):
  - . (read-only)
  - ../session (read-write)
```

No host absolute path appears unless the model supplied it in the request, or a grant has no
relative form.

#### RelativeToWorkingDirectory(string interpretedAbsolute, string requested)

Private helper returning `Path.GetRelativePath(WorkingDirectory, interpretedAbsolute)` with forward
slashes. The input is caller-controlled, so a value the platform cannot relativize falls back to the
request as supplied, keeping the non-throwing contract.

**Denials state facts and prescribe no remedy, except for a protected name.** The message of the lexical decision says
what was asked, how it was read, and what is permitted; what to do about a refusal is the reader's decision. A
protected-pattern denial is the exception: no spelling can reach the file, so the denial appends one fixed remedy
(`PathPolicy.ProtectedPatternRemedy`) saying to choose a different file or to ask the host to narrow the pattern. (The
refusals the file system causes are worded by `PathAccess` and do say how to resolve them, because the remedy there is a
setting the host chooses; see *PathAccess Unit Design*. `PathAccess` uses the same remedy sentence for a protected name
found on the real path, so every protected-pattern refusal reads alike.)

#### ClassifyDenial(string resolved, bool requireWrite)

Private helper choosing the headline reason a denial leads with, one of three facts:

1. `matches a protected pattern` — a grant of the required access carries a deny pattern that
   matches a segment of the path, so the file is withheld however it is spelled.
2. `inside a permitted location, but no grant there permits this access` — some grant permits the
   path, but none at the access the request needed. Reading is permitted by any grant, so this can
   only arise for a write into a read-only location.
3. `outside every permitted location` — no grant covers the path at all.

When this policy's own grants permit the path and a parent refused it, the parent's reason applies (the same three
facts, from the parent's point of view).

The second reason exists because the first and third are both untrue of a write into a granted
read-only location, and headlining it as a location denial contradicts the `(read-only)` grant
listed beneath it. Distinguishing them is what lets the model tell "wrong place" from "right
place, wrong permission".

### Error Handling

| Condition | Handling |
| --- | --- |
| Missing or empty working directory | `ArgumentException` propagates |
| Null grant collection | `ArgumentNullException` propagates |
| Null grant entry | `ArgumentNullException` propagates |
| Null limits or security at construction | `ArgumentNullException` propagates |
| Security that follows links, with grants | `ArgumentException` propagates; the message names `Unrestricted` |
| Omitted or placeholder `path` / `directory` | Handled locally; denotes the working directory |
| Real location cannot be determined | Handled locally; denial with the resolution reason |
| Location outside every permitted location | Handled locally; denial with the location reason |
| Location permitted, but not for this access | Handled locally; denial with the permission reason |
| Location matches a denied pattern | Handled locally; denial with the pattern reason |
| Link, hard link or unsupported file system on a read | Handled by `PathAccess`; see *PathAccess Unit Design* |
| Empty grant collection | Accepted; the policy permits nothing |
| Bare segment exists under working directory | Handled locally; working-directory reading wins |
| Existence probe cannot determine existence | Handled locally; treated as missing; alias used |
| Ambiguous last-segment alias | Handled locally; interpreted beneath the working directory |
| Interpreted path cannot be normalized | Handled locally; interpretation falls back un-normalized |

The dividing line is deliberate and is stated here so a reviewer can check it: **programming
errors propagate; anything a model can produce is returned.** A path is the one argument a model
controls, so no spelling of a path — absent, empty, malformed or hostile — is an exception.
Resolution failures are caught by type — argument, I/O, unauthorized access, unsupported operation
and security exceptions — and converted into a denial, because denying what cannot be understood
is the fail-safe reading for input a model controls.

### Design Constraints

**Working directory and grants must remain orthogonal.** The working directory is addressing
only, and grants are permission only. A policy with an application-folder working directory and no
grant over that folder is valid: a relative request resolves there and is denied because no grant
permits it. A policy with a read-only working directory is also valid. There is no implicit access
and no special case that treats the anchor differently from any other location.

**The resolution steps must stay in this order.** Build an absolute candidate, normalize it, then
test containment. Making the path absolute before normalizing rather than after is what ensures a
relative path climbing out of a granted location with `..` is refused exactly as an absolute one
is: the containment test sees the same fully-qualified path either way.

**The lexical decision is not the boundary; the file system's decision is.** `TryResolveRead` and `TryResolveWrite`
judge a normalized path as written. A symbolic link, a junction or a mount inside a granted location is neither
followed nor detected by them, so on their own a path that leaves a granted location through one is judged as it is
spelled. For reads that is closed by `Open`: the file system opens the file under the policy's security level and judges
the file it actually opened, so level 3 refuses the link, level 2 refuses it unless it leads to another granted
location, and level 1 is the host's explicit decision to trust the file system. The write side is not yet closed this
way; a link inside a write grant is not a boundary until a following release, and the user guide says so.

**A read goes through `Open`, never through the lexical decision alone.** A tool that opened a path with
`TryResolveRead` and then used the file system itself would reintroduce exactly the gap `Open` closes. The lexical
decision is kept as the first of two checks, because it carries the denial map and deny patterns the model already
knows and costs no file system call, and because it is the whole decision for the write side.

**Level 1 has no roots and no grants.** A policy that follows links has no location to contain a link to, so it cannot
be built from grants, and a policy built from grants cannot follow links. The one rule it holds carries only the access
level and deny patterns. Mixing an unrestricted read with a rooted read-write location in one policy is therefore not
expressible; a host chooses one level.

**An unresolvable path is a denial.** Every way normalization can fail — text no platform can
interpret as a path, a result longer than the platform permits — arrives here as a
resolution-class exception and becomes a denial, because denying what cannot be understood is the
fail-safe reading for input a model controls.

**The write-grant question is asked of the whole policy, never of a path.** `AnyLocationIsWritable`
reports whether the policy holds any read-write grant at all. The per-path form of the same
question already exists as `TryResolveWrite`, and asking that about the working directory would be
the wrong rule for what the property is for: a policy granting a read-only workspace and a
read-write session location would answer `false`, and the tools an application composed would
silently lose their editing capability even though editing is genuinely possible. The whole-policy
scope is stated in the member's own name so it cannot be misread as a per-path test at the call
site.

**Deny patterns are deliberately not consulted by that question.** A grant's deny patterns can in
principle exclude everything its root covers, but whether they do is not statically decidable and
depends on which files exist at the moment of asking. Answering only "the policy holds a grant that
*could* permit a write" is the correct conservative direction, because the error it can make is to
report `true` for a policy whose every write would be denied in practice — which costs a tool being
published that a specific request still refuses, an outcome the model can read and act on. The
opposite error, reporting `false` where writing was possible, would silently withhold a capability,
and nothing would report that it had happened.

**Write access is never inferred from read access.** The predicate tests `Access` against
`AccessLevel.ReadWrite` and reads nothing else, so no number of read-only grants makes the answer
`true`. This is the same rule `TryResolveWrite` applies per path, stated once more at whole-policy
scope so the two cannot drift apart.

**Enumeration and access must remain one decision.** A listing that is broader than what access permits discloses files
the operator withheld, so `PathAccess.EnumerateFiles` filters every candidate through the same lexical decision
(`TryResolveRead`) a direct access makes and the same real-path deny filter, never a parallel re-implementation of
containment. One deliberate exception is stated in *PathAccess Unit Design*: a hard-linked file is listed and refused
when read, because opening a handle per listed file costs far more than the listing. `PathPolicy` no longer enumerates
itself; the earlier `EnumerateFiles` followed links and was removed with the lexical listing it implemented.

**Enumeration must not skip a file on a platform attribute.** The file-scope library's listing reports hidden and
dot-prefixed entries like any other, and `PathAccess` adds no attribute filter, because a listing narrower than what
access permits invites a model to invent a path and write to the wrong target. Excluding a name is the author's
decision, expressed through a grant's deny patterns.

**Denials must enumerate the truthful map.** A refusal is reported as `false` with an `out
string? denialMessage`. The message deliberately includes permitted locations and access levels,
because a confined model needs the map of where it may work, and states them relative to the
working directory so no host absolute path is disclosed beyond what the model supplied. It must not report an
interpretation-only denial, and it must not add an interpretation line for absolute input or for a
successful last-segment alias. The interpreted location is reported in canonical form — lexical
normalization only, with `.` and `..` collapsed — and normalizing the
reported value must not change the candidate that is resolved. **Denials state facts and never
prescribe remedies**: the message says what was asked, how it was read, and what is permitted, and
leaves what to do about it to the reader.

**Output dialect must mirror input dialect without lying.** Absolute input fixes absolute output.
Relative or discovery input is only relative-eligible. A relative result is allowed only when the
working directory is granted and the result lies within it; otherwise the absolute path must be
shown so the model sees that it has moved outside the anchor. This constraint prevents silent
wrong-target behavior.

**The working-directory interpretation must win; the alias is a fallback.** A relative request is
interpreted against the working directory first, because the working directory is the documented
mechanism for interpreting a relative path. The bare-segment grant alias is an ergonomic courtesy
and must never override that mechanism, so it is considered only for a bare segment whose
working-directory interpretation does not resolve to an existing path. This eliminates the silent
wrong-target case where a request for a folder inside the working directory would have returned a
different granted location sharing the final folder name. The deciding existence probe
(`CombinedPathExists`) governs candidate **selection** only, never containment: every candidate,
aliased or not, still passes the unchanged normalization and grant test. The probe runs
unconditionally — on the working directory whether or not it is granted — so selection stays purely
about addressing, and it must never throw out of `BuildCandidate`: any failure to determine
existence is treated as "does not exist" and falls back to the alias, the same fail-safe reading
used for a genuinely missing path.

**The last-segment alias must refuse ambiguity by enumeration.** A bare input segment equal to
exactly one grant's last path segment may name that grant. If two or more grants share the same
last segment, the request is not aliased. It is interpreted beneath the working directory and
denied with the permitted locations listed, because guessing would be worse than refusing.

**Resource ceilings ride with the policy.** `ToolLimits` — the ceilings on bytes read, characters
returned to the model, bytes of binary content returned and delegated-agent depth — is carried as
a `Limits` property rather than being passed per call. A tool therefore receives one object and
cannot end up observing a different budget from its neighbor, which is what "every pack observes
the same budget" means in practice. The three-argument constructor states the ceilings
explicitly; the two-argument constructor delegates to it with `ToolLimits.Default`. See
*ToolLimits Unit Design* for the reasoning behind the values.

### Dependencies

- **RealPathResolver** — used to resolve the working directory at construction and every requested
  path before a grant is consulted; see *RealPathResolver Unit Design*.
- **PathRule** — holds each permission grant; see *PathRule Unit Design*.
- **PathSecurity** — the one security level the policy carries; see *PathSecurity Unit Design*.
- **PathAccess** — the per-call read access `Open` creates; see *PathAccess Unit Design*.
- **ToolLimits** — the resource ceilings carried with the policy; see *ToolLimits Unit Design*.
- **FileScope** — the `LinkMode` enumeration of the security level, and the file scope `Open` creates through
  `PathAccess`; see *FileScope Design*.

### Callers

`PathPolicy` is a public API entry point: a host constructs one and hands it to the tools it
builds. Within this system `PathAccess` calls it for the lexical decision, the real-path deny filter's
grants and the description of a location. The read tools call `Open`; the write tools call `TryResolveWrite`.
