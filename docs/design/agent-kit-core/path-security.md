## PathSecurity

![AgentKit Core Structure](AgentKitCoreView.svg)

The `PathSecurity` record states how strictly a `PathPolicy` confines the files a tool reads: whether links are
followed, whether hard-linked files are readable, and whether a location that cannot be checked as strictly is accepted.

### Purpose

`PathSecurity` exists so that the answer to "what may a link do?" is one visible setting of the policy rather than a
property of each tool or of each grant. A grant says *where* and *how much* (read-only or read-write); the security
says *how the file system is allowed to be traversed* to get there. Keeping the two apart means a host that wants links
followed does not have to re-state its grants, and a grant cannot quietly carry a looser rule than the policy around it.

There are three levels, chosen by one `LinkMode` (the type comes from the file-scope library, see *FileScope Design*):

- **Level 1, trusted** (`Follow`): the host trusts the whole file system; links are followed and there are no roots.
  Created only by `PathPolicy.Unrestricted`.
- **Level 2, contained** (`Within`): a link is followed only when it leads to another granted location.
- **Level 3, contained and blocking** (`Block`, the default): any link is refused.

Two flags apply at levels 2 and 3. `AllowHardLinks` admits a file with more than one hard link, which has no path that
points outside a grant and so cannot be recognized as an escape. `AcceptReducedGuarantees` admits a location the file
system cannot be checked as strictly on (a network share, a FAT or exFAT file system, or one not known to be local); a
result read under that opt-in is marked as having reduced guarantees. Both default to `false`, so the default is the
strictest setting and every loosening is an explicit act in the host's code.

The level belongs to the policy, not to a grant, and a sub-agent inherits it and may only be stricter
(`IsAtLeastAsStrictAs`), so delegating work can never widen what links may do. A record is immutable and safe for
concurrent use.

### Data Model

- `LinkMode` (`LinkMode`): how links are treated; chooses the level. Default `Block` (level 3).
- `AllowHardLinks` (`bool`): whether a file with more than one hard link may be read at levels 2 and 3. Default `false`.
- `AcceptReducedGuarantees` (`bool`): whether a location with weaker guarantees may be read at levels 2 and 3. Default
  `false`.
- `Default` (`PathSecurity`): the shared instance with the default values: level 3, both flags `false`.

Invariants:

- A value is a record with `init` properties and has no mutable state, so a policy that holds one cannot be loosened
  after construction.
- The default value is level 3 with both flags `false`: the strictest combination.
- `LinkMode.Follow` is meaningful only to `PathPolicy.Unrestricted`; `PathPolicy` refuses it together with grants.

### Key Methods

#### IsAtLeastAsStrictAs(PathSecurity other)

Reports whether no setting of this value is looser than the same setting of `other`.

**Algorithm:** the link modes are ranked by an explicit private function (`Block` 3, `Within` 2, `Follow` 1) so the
comparison does not depend on the numeric values of the enumeration; this value's rank must be at least that of
`other`; and each flag may be set here only when it is also set in `other` (not allowing hard links, and not accepting
reduced guarantees, are each stricter than allowing them).

**Preconditions:** `other` is non-null; otherwise `ArgumentNullException`.

**Postconditions:** `true` when this value is the same as or stricter than `other` in every setting. The relation is
reflexive and transitive, which is what lets a chain of sub-agents each narrow its parent.

#### Default

The shared default instance (level 3, both flags `false`). The shorter `PathPolicy` constructors use it, so a policy
built without stating a security is the strictest one.

### Error Handling

| Condition | Handling |
| --- | --- |
| `other` is null in `IsAtLeastAsStrictAs` | `ArgumentNullException` propagates |
| `LinkMode.Follow` supplied with grants | Not detected here; `PathPolicy` refuses it |

The record validates nothing about itself because every combination of its three settings is a coherent request; the one
combination that is not (links followed with roots) depends on the grants, which only `PathPolicy` sees.

### Dependencies

- **FileScope** — supplies the `LinkMode` enumeration the record stores; see *FileScope Design*. It is one of two
  file-scope types in AgentKit's public surface (the other is `IResourceResolver`, on `PathAccess`).

### Callers

`PathPolicy` holds one value as its `Security` and applies it in `Open`; `PathAccess` passes its three settings to the
file scope it creates; `AgentPack` and `AgentProfile` (in AgentKitTools) read and compare it to inherit it and to refuse
a child that is looser than its parent. A host constructs one when it wants a level other than the default.
