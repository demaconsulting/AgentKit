## PathRule

![AgentKit Core Structure](AgentKitCoreView.svg)

The `PathRule` class expresses one access grant — confined to a single location — carrying the
access level that permission grants and its own denied patterns. The policy-internal unrestricted
rule of a level-1 policy is the same type with no location.

### Purpose

`PathRule` exists so that permitted locations and their permissions can be stated independently
of addressing and of traversal. A grant answers only whether a location may be read, or read and
written. It does not say how a relative path is resolved, it does not make a bare name refer to the
grant's location (those addressing decisions belong to `PathPolicy.WorkingDirectory`), and it does
not say how a link is treated: that is the one `PathSecurity` level of the whole policy, so a grant
cannot quietly carry a looser rule than the policy around it. "May read anything" is likewise not a
grant a host can mix with rooted ones: it is a level-1 policy (`PathPolicy.Unrestricted`), which
holds one internal rule with no root so the denial map, the dialect rules and the deny patterns keep
working unchanged.

Each grant carries an `AccessLevel`. `ReadOnly` permits reads and never writes. `ReadWrite`
permits both reads and writes, so write access cannot be granted without read access. A policy
that can read one location and write another is expressed as two grants of different levels.

Each grant also carries its own denied patterns, because the exclusions that matter for a wide
read grant, such as credential material or repository metadata, need not match the exclusions on a
separate write grant. Keeping permission, location and deny patterns together makes each grant
small enough to reason about at a glance, which matters for a type whose misconfiguration is a
security defect.

A rule is immutable after construction and is safe for concurrent use.

### Data Model

| Member | Type | Description |
| ---------------------- | ------------------------- | --------------------------------------------------------------- |
| `Access` | `AccessLevel` | Permission this grant carries: read-only or read-write. |
| `Root` | `string?` | Real location access is confined to; `null` only for the internal level-1 rule. |
| `DenyPatterns` | `IReadOnlyList<string>` | Patterns whose match denies a path regardless of location. |
| `_denyPatterns` | `string[]` | Private copy of the validated patterns; never changes. |
| `_deny` | `DenyFilter` | The patterns compiled once, as FileScope globs; see *DenyFilter*. |
| `_containmentPrefix` | `string?` | `Root` plus a trailing directory delimiter; null if unbounded. |

Invariants:

- `Access` is always an `AccessLevel` value and never carries addressing meaning.
- `Root` is always a real location when present: the constructor never stores a path that has not
  been resolved.
- `_containmentPrefix` is non-null exactly when `Root` is non-null.
- `_denyPatterns` contains no null or empty entry and each is a valid glob, and never changes after construction.

`AccessLevel` has exactly two values:

- **ReadOnly** — the location and its contents may be read but never written.
- **ReadWrite** — the location and its contents may be both read and written.

There is no append-only or create-only level. The two levels express the access an agent file tool
needs, and adding another level would add a state to reason about at every decision point without
enabling a capability the two do not already cover.

**The count of two is asserted, not merely stated.** Other documented reasoning depends on it —
the file family withholds only its writing tools under a policy permitting no writing, and the
reason given is that permission to write always carries permission to read, which holds only while
no write-only level exists. A unit test pins the enumeration to exactly `ReadOnly` and `ReadWrite`,
so a third level breaks a test rather than silently falsifying that prose.

**Case sensitivity, and how paths are compared.** There are two different rules, on purpose.

*Paths* are compared by the file system's identity rule, `PathIdentity` of the file-scope library: ordinal ignoring case
on Windows, ordinal ignoring case after Unicode normalization form C on macOS, ordinal on Linux. Wherever AgentKit
compares paths it uses these identities or the real path of an opened handle, never the spelling as written: the
containment test in `Allows`, the real-root test in `DenyFilter.PermitsRealPath`, the parent comparison in `PathAccess`,
and the aliasing and working-directory tests in `PathPolicy`. The lexical tests are a pre-check and a message aid; the
decisive check is the file system's, on the file it opened.

Always ignoring case for paths would be **unsafe on Linux**. There, `/allowed/foo` and `/allowed/Foo` are
genuinely different directories, so a case-insensitive containment test would judge a path under
`/allowed/Foo` to be contained by a rule rooted at `/allowed/foo` and permit access to a location
the operator never granted. That is a **false allow** — a security defect, not an inconvenience.

Always comparing paths case-sensitively has the opposite failure. On Windows and macOS a
differently-cased spelling reaches the same file, so a case-sensitive comparison would refuse a
path the operator did grant. That is a **false denial**: an unnecessary refusal the caller can
see and correct. The asymmetry between the two — a false allow is a breach, a false denial is an
annoyance — is why path comparison follows the platform rather than picking one setting for
everywhere.

*Deny patterns* ignore case on every platform. A pattern names something to withhold, so the unsafe direction is the
other one: under a platform rule, a parent pattern `secret` would not withhold `SECRET` on Linux, and a delegated policy
could state `SECRET` in its place. Ignoring case can only withhold more. The cost is a false denial on a case-sensitive
file system (a file called `Key.pem` is withheld by `*.pem`, and so is a sibling `KEY.PEM`), which the refusal explains
and the host can fix by narrowing the pattern.

**Known limitation.** The path rule is a platform heuristic, not a file system probe. NTFS supports
per-directory case sensitivity, and APFS can be configured case-sensitive, so a volume configured
against its platform default is judged by the default rather than by its actual behavior. On such
a volume the Linux reasoning above would apply on Windows or macOS, and the comparison would be
wrong in the unsafe direction. This is recorded as a known and accepted limitation; closing it
would require probing the containing volume at grant construction, which is an owner decision and
out of scope for the current design. (Deny patterns are not affected: they ignore case everywhere.)

**The trailing directory delimiter.** `_containmentPrefix` is precomputed with a trailing
directory delimiter because that delimiter is what distinguishes containment from a shared name
prefix. Without it a grant rooted at `allowed-root` would treat `allowed-root-evil` — a directory
an attacker can simply create — as contained. A location that already ends with the delimiter,
such as a volume root, is left as is.

### Key Methods

#### Unrestricted(AccessLevel access, IEnumerable&lt;string&gt;? denyPatterns)

Internal. Creates the rule a level-1 policy holds: no location constraint, the supplied access level, and the validated,
copied denied patterns. It is not public because "may read anything" is a property of the whole policy, created with
`PathPolicy.Unrestricted`, not a grant a host can combine with rooted ones. Keeping the rule as a `PathRule` with no
root lets the denial map, the dialect rules and `AnyLocationIsWritable` treat a level-1 policy exactly as they treated a
public unrestricted grant.

A `ReadOnly` rule permits reads anywhere except locations matching its denied patterns and permits writes nowhere. A
`ReadWrite` rule permits both. The access level is explicit so a wide policy never silently becomes writable.

**Returns:** a rule whose `Root` is `null`.

**Throws:** `ArgumentException` when any pattern is null or empty.

#### ReadOnly(string root, IEnumerable&lt;string&gt;? denyPatterns)

Creates a read-only grant confined to one location.

**Preconditions:** `root` is non-null and non-empty. It need not exist.

**Algorithm:** reject a missing location, resolve `root` to its real location through
`RealPathResolver`, validate and copy the denied patterns.

Granting read only says the location may be read but never written. Pairing a read-only grant
over one location with a read-write grant over another is how "read here, write there" is
expressed.

**Throws:** `ArgumentNullException` for a null location; `ArgumentException` for an empty or
invalid location, or for a null or empty pattern.

#### ReadWrite(string root, IEnumerable&lt;string&gt;? denyPatterns)

Creates a read-write grant confined to one location.

**Preconditions:** `root` is non-null and non-empty. It need not exist.

**Algorithm:** reject a missing location, resolve `root` to its real location through
`RealPathResolver`, validate and copy the denied patterns.

Resolving the location once, at construction, means every request is compared against one settled
spelling of the permitted location — hosts routinely configure a location relative to where the
application runs. It also keeps the per-request cost to a single resolution of
the candidate path.

**Throws:** `ArgumentNullException` for a null location; `ArgumentException` for an empty or
invalid location, or for a null or empty pattern.

#### Allows(string realPath)

Decides whether a location already resolved to its real form is permitted by this grant.

**Preconditions:** `realPath` is non-null, non-empty, and **already resolved**. The method
deliberately does not resolve it; resolution belongs to the single decision point in `PathPolicy`
so that direct access and enumeration cannot drift into two different notions of containment.

**Algorithm:** denied patterns are evaluated first and override the location entirely; an
unrestricted grant then permits anything remaining; a rooted grant permits the root itself and
any location whose text begins with the containment prefix.

`Allows` does not inspect `Access`. It answers whether the grant covers the resolved location.
`PathPolicy` decides whether that covered location is enough for the requested operation by
consulting every grant for reads and only `ReadWrite` grants for writes.

**Postconditions:** never throws for a policy reason — a refusal is the return value `false`.

**Throws:** `ArgumentNullException` or `ArgumentException` for a missing argument only, which is
a programming error rather than a policy outcome.

#### DenyFilter (internal type in the same unit)

The one matcher for denied patterns. Every decision that withholds a name goes through it: the lexical `Allows`, the
denial reason in `PathPolicy`, and the real-path check in `PathAccess` (`Matches`, `PermitsRealPath`). It replaces
the two matchers earlier drafts had (a simple-expression matcher that followed the platform's case rule, and a
case-insensitive pattern comparison in the agent pack); there is no second implementation of the pattern rule.

**Dialect.** A pattern is a FileScope glob compiled once with `GlobPattern.Parse` under
`GlobOptions { CaseSensitive = false }`: `*`, `?`, `[abc]`, `[a-z]`, `[!abc]`; `*` matches a name that starts with a
dot (`.env*`, `*.pem` and `.git` mean what they always meant). `**` and `{a,b}` follow the library's rules. A pattern
is tested against each name on the path, so a pattern that names a folder withholds everything inside it; a pattern
containing a separator can never match one name. An invalid pattern (an unterminated `[`) raises `ArgumentException`
when the rule is created, so a malformed rule can never exist.

**Combination across a delegated policy is a union, by construction.** Each policy level has its own filter and applies
it in that level's check; nothing is copied or compared between levels. A delegated policy can neither drop a parent
pattern nor replace it with a differently cased one.

**The real path is the load-bearing check.** On a case-insensitive file system the handle's final path carries the
on-disk case, so a differently spelled request still matches; the check on the path as written improves the message and
catches a name that does not exist yet.

**Level 1 keeps this filter.** FileScope's deny-pattern support (issue 58) refuses patterns when links are followed, so
a level-1 policy with deny patterns keeps the AgentKit filter after FileScope offers them for levels 2 and 3; the body
of `DenyFilter` is what would be swapped for scope options there, and composition would need no change.

#### Deny filter on the real path: PermitsRealPath(string? realRoot, string realPath)

Internal, on `DenyFilter`. Decides whether a rule permits the real path of an opened file, for the deny filter
`PathAccess` applies after the file system has opened a file. Containment itself was the file system's decision; this
judges only the denied patterns, and judges them on the root's own final name and the names *below* the grant's real
root, so a folder name above the grant is not held against it (a workspace that lives under a folder named like a
protected pattern still works) while a pattern that names the grant root itself is not bypassed through an alias to it.

**Algorithm:** a rule with no root (level 1) matches the patterns on the whole real path. A rooted rule judges the real
root itself on its final name only, and a path beneath it on the root's final name together with the segments below the
root; it permits the path only when no pattern matches one of those names. A real path that is not under the real root
is not permitted by this rule. `PathAccess` asks every rule and refuses a real path only when no
rule permits it, which keeps the allow-wins rule for overlapping grants.

**Preconditions:** `realRoot` is the real location of this rule's root (resolved by the file system), or `null` for the
level-1 rule; `realPath` is the real path of the opened or listed file.

**Postconditions:** never throws for a policy reason.

#### AsReadOnly()

Internal. Returns the rule itself when it is read-only, otherwise a read-only copy with the same root and patterns. Used
by `PathPolicy.Narrowed` to apply a read-only cap.

#### Describe(string workingDirectory)

Internal helper producing the location-and-access text used when `PathPolicy` enumerates
permitted locations in a denial. A rooted grant is described relative to the policy's working
directory by `DescribeLocation`, followed by its access level: `. (read-only)` for the working
directory itself, `session (read-write)` for a folder beneath it, `../session (read-write)` for one
beside it, always with forward slashes. The level-1 rule is described as
`anywhere (read-write)` or `anywhere (read-only)`.

The relative form is the one a model uses to address the location — `PathPolicy` joins a relative
request to the working directory and normalizes it before judging containment — so the map stays
complete and usable without stating the host's absolute layout in a transcript that leaves the
host. `Path.GetRelativePath` returns a rooted path when no relative form exists (a root on another
volume); only then is the absolute root stated, for example `Z:\data (read-only)`.

#### DescribeLocation(string workingDirectory)

Private helper computing the location part of `Describe`: `anywhere` for an unrooted grant,
otherwise `Path.GetRelativePath(workingDirectory, Root)` with forward slashes, or `Root` itself when
that result is rooted. It is purely lexical and never touches the file system.

Deny patterns are omitted from this short description because they narrow a location rather than
name one, and listing them would make the permission map harder to read without telling the model
where it may go instead.

#### ValidatePatterns(IEnumerable&lt;string&gt;? denyPatterns)

Private helper that copies the caller's patterns into private storage after rejecting null and
empty entries. The copy defends against a caller mutating the collection after the grant has been
constructed, which would otherwise change an access grant after the fact.

### Error Handling

| Condition | Handling |
| --- | --- |
| Null location supplied to factory | `ArgumentNullException` propagates |
| Empty or invalid location | `ArgumentException` propagates |
| Null or empty denied pattern | `ArgumentException` propagates |
| Denied pattern that is not a valid glob | `ArgumentException` propagates |
| Null or empty argument to `Allows` | `ArgumentNullException` or `ArgumentException` |
| Location outside the root | Handled locally; `Allows` returns `false` |
| Location matching a denied pattern | Handled locally; `Allows` returns `false` |

Construction-time failures are propagated because a malformed grant is a defect in the calling
code, and accepting one would produce an access grant that looks configured while permitting more
than intended. Runtime refusals are never exceptions — they are the ordinary `false` result.

### Dependencies

- **RealPathResolver** — used by rooted factories to resolve the confined location once at
  construction; see *RealPathResolver Unit Design*.
- **FileScope** — `GlobPattern` and `GlobOptions` compile and match the deny patterns, and `PathIdentity` is the one
  rule for comparing paths (containment in `Allows`, the real-root test in `PermitsRealPath`); see *FileScope Design*.

### Callers

`PathRule` is a public API entry point: hosts construct grants to describe the access they are
granting. Within this system it is consumed by `PathPolicy`, which holds zero or more grants and
selects the applicable grants for each read or write decision, and by `PathAccess`, which asks each rule's `DenyFilter`
for `PermitsRealPath` when it applies the deny patterns to the real path of an opened file.
