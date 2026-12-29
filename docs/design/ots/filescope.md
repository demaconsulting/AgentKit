## FileScope

### Purpose

`DemaConsulting.FileScope` is used because the boundary a link cannot cross has to be drawn by the file system on the
file that is actually opened, and path arithmetic cannot draw it. AgentKit's grants say *where* an agent may read;
deciding whether a path under a grant really stays under it means asking the operating system what the path resolves to
— through symbolic links, directory junctions and mounts, through a hard-linked file that has no path leading out, and
on a file system whose guarantees differ (a network share, a FAT or exFAT volume). The library opens a file through a
*scope*: a set of roots, a link mode, and the file system's own answer about the handle it opened. A tool that reads
through a scope cannot be walked outside the grants by a link created after the policy was built, which a lexical check
cannot promise.

It was chosen over hand-written checks on the property that matters most to this package: confinement is judged on the
opened file, not on a path before the open, so there is no window between a check and a use. It is produced by the same
organization under the same template and quality gates as the other libraries AgentKit takes, is MIT licensed, targets
every framework AgentKit does (`net10.0` and `net11.0`), carries managed assemblies only — no `runtimes/` folder and no
native asset — and depends on no further package. It calls the operating system's own path and handle functions (the
Windows system libraries and the Unix C library) and is compiled with unsafe code; those calls are the whole of what it
does, and are not parsing of anything an agent supplies. The same library already reached an application through
`DemaConsulting.CanvasNet`, which uses it to resolve the files a drawn document references (see *CanvasNet Design*), so
taking it directly adds no new package to an application that attaches the visual tools.

### Features Used

- `Scope.Create(ScopeOptions)` with `BaseDirectory`, `LinkMode`, `Roots`, `ReadOnly`, `AllowHardLinks` and
  `AcceptReducedGuarantees` — the per-call read scope of `PathAccess`: read-only whatever the grant's access level; the
  link mode chooses the level (`Block` refuses any link, `Within` follows a link only to another root, `Follow` follows
  every link and takes no roots); hard-linked files are refused unless allowed; a location with reduced guarantees (a
  network share, FAT or exFAT, or a file system not known to be local) is refused unless accepted, in which case a file
  opened from it reports `ReducedGuarantees`
- `Scope.Trusted()` — the level-1 scope `CopilotSignIn` reads one file through and compares two folders in
- `Scope.TryOpenRead` and `ScopedFile` (`Stream`, `Length`, `FinalPath`, `ReducedGuarantees`) — opening a file for
  reading under the scope and reading it through a seekable stream the file system confined; `FinalPath` is the real
  path of the opened file, used only for the deny-pattern filter and the identity comparison
- `Scope.TryList` and `Scope.TryGetInfo` with `EntryKind` (`File`, `Folder`, `Link`) — listing a folder without entering
  links, and classifying a link entry with one call
- `Scope.TryGetRealPath` and `Scope.TryIsSameFile` — the real location of a granted root, and whether two folders are
  the same folder by file identity
- `PathDecision` and `PathFault` (`NotFound`, `NotRegularFile`, `LinkRefused`, `OutsideRoots`, `HardLinkRefused`,
  `NetworkRefused`, `Denied` and others) with `LinkPath` — why a read was refused; read only to be mapped to AgentKit's
  own words
- `PathException` and `PathAccessException` — the two exceptions a scope's creation raises for a root that cannot be
  used or a file system the options do not accept
- `Scope : IResourceResolver`, `Scope.Filter` and `ContentLocation`, `ResourceInfo`, `Resource` — the resolver a
  document renderer reads referenced files through, decorated to apply AgentKit's deny patterns on the real path of each
  opened reference and to rewrite each refusal
- `PathIdentity.Comparer` and `PathIdentity.Comparison` — the platform-aware rule for comparing paths, used in place of
  case rules written here: containment, the real-root test, and the comparison of the real paths two scopes report for
  one entry
- `GlobPattern.Parse` and `GlobOptions` (`CaseSensitive = false`) with `GlobPattern.IsMatch` — the deny patterns,
  compiled once and matched against each name on a path, ignoring case on every platform
- `Scope.TryGetInfo` of a parent policy's scope, with `ScopedEntryInfo.FinalPath` and `ReducedGuarantees` — the
  metadata query by which a delegated policy's read is confirmed by each parent (see *PathAccess Unit Design*)

Two library types appear in AgentKit's public surface and no more: `LinkMode`, as the type of `PathSecurity.LinkMode`
(and so the level a host chooses), and `IResourceResolver`, as the type of `PathAccess.Resources`, which the CanvasNet
Viewer needs. `Scope`, `ScopedFile`, `PathDecision` and the rest stay internal to AgentKit.

The library's own messages are never relayed. Each refused decision's message embeds the path as AgentKit passed it,
which is an absolute host path, so `PathAccess` words every refusal itself from the fault. Its write support (a
read-write scope) is not used: the write side of AgentKit is unchanged in this release and is adopted in a following
one.

### Integration Pattern

`DemaConsulting.FileScope` is consumed by `AgentKitCore` as a **direct** `PackageReference` at a plain version
(`0.3.0`), deliberately **without** `PrivateAssets`: it is a runtime dependency and its `LinkMode` and
`IResourceResolver` types are part of Core's public surface, so an application that references Core needs it at run time
and receives it transitively. It reaches `AgentKitTools`, `AgentKitToolsVisual` and `AgentKitAgentsCopilot` transitively
through Core; none of them references it directly. `AgentKitToolsVisual` also receives an earlier FileScope through
CanvasNet, and the direct reference to the newer version wins, because the newer release is additive. The package's
license is recorded as a reviewed conclusion in each shipped project, as for the other runtime dependencies.

The scope is reached from `PathAccess` (Core) for every read the policy confines, from `PathPolicy` (to create it), from
`PathRule` (the identity comparison and the glob matcher) and from `CopilotSignIn` (the `COPILOT_HOME` identity
comparison and the `config.json` read in a trusted scope). `PathAccess` creates one read-only scope per tool call and
disposes it with the call: a scope holds handles to the granted locations as they are at that moment, so a root created
after the policy was built is granted by the next call, and a policy shared between agents holds no file system state. A
root that does not exist is left out of the scope, and a failure to create the scope (a network share, FAT, or a file
system not known to be local, without the host's opt-in) is stored once and returned by every later call of that access.
A scope is cheap to create (about a millisecond), so creating one per call costs nothing a model waits for; a handle per
listed file would cost far more, which is why a listing reads entries without opening each file. One call owns one
scope.

The deny-pattern filter is AgentKit's own (`DenyFilter`, built on the library's glob matcher), applied after the open to
the real path below each grant's real root. The library's issue for deny patterns in a scope (58) would let levels 2 and
3 hand the patterns to the scope, with the composition unchanged; it refuses patterns where links are followed, so a
level-1 policy keeps the AgentKit filter permanently. The library's test helpers for creating links (a junction on
Windows, a symbolic link elsewhere, and hard links) are used by AgentKit's own tests; a link kind the machine cannot
create (a symbolic link needs Developer Mode on Windows) skips the test unless the run sets `FILESCOPE_REQUIRE_LINKS=1`,
which the CI build does.
