## PathAccess Unit Verification Design

This document describes the unit-level verification strategy for the `PathAccess` class and its supporting
`PathFile` and `PathRefusal` types.

### Verification Approach

`PathAccess` is the per-call read access that a tool opens from its policy: it runs the policy's lexical pre-check,
asks a read-only FileScope scope to open the file, filters the real path of the opened file by the deny patterns, and
turns every refusal into AgentKit's own wording. The unit exists to delegate the containment decision to the file
system, so it is verified against a **real file system** with **real links**, through the real FileScope library.
Substituting either would prove only that the substitute was written consistently.

Every scenario builds the same scratch layout through `ScratchDirectory`: a granted folder `a` that is the working
directory, an optional second granted folder `b`, and an ungranted folder `c`. A link fixture exists **before the
policy is built**, so the lexical pre-check passes on the path as written and only the scope can refuse it. This makes
delegation provable deterministically: a refusal of such a path cannot have come from lexical text comparison. No test
depends on timing, and no test attempts to win a race between the check and the open.

The same scenarios are stated at each level, because the levels are the behavior under test:

- **Level 3** (the default, `LinkMode.Block`): a link anywhere in the path is refused, to an outside location and to
  another granted location alike, and so is a hard-linked file.
- **Level 2** (`LinkMode.Within`): a link is followed only when it leads to a granted location, and a hard-linked file
  is still refused.
- **Level 1** (`PathPolicy.Unrestricted`, `LinkMode.Follow`): links are followed and no root exists; the reader is
  still read-only whatever the access level of the grant.

The suite also verifies:

- **Plain paths unchanged**: a file with no link in its path is read at every level and reported with the lexical
  path the policy resolved, never the real path of the target.
- **The refusal text**: every refusal names the way to resolve it (grant the target, use level 2, set
  `AllowHardLinks`, create the folder, set `AcceptReducedGuarantees`, or choose an unrestricted policy), names the link
  as the model wrote it, and states no host absolute path and no content of the refused file. The scope's own message
  embeds the absolute path, so each test asserts the scratch directory's path is absent from the refusal.
- **The deny filter on the real path**: a link with an innocent name to a folder another grant protects is refused, an
  overlapping grant without the pattern allows the file and one with it does not, and a grant root spelled through a
  link still enforces its patterns below the real root. Patterns ignore case on every platform: a folder whose on-disk
  case differs from the pattern is withheld, and on Linux every case variant of a name is.
- **Composition with the parents of a delegated policy**: a policy narrowed from another is checked through it. The
  scenarios use the narrowed policy's public `Narrowed` method and read through the real scopes, so a child root that is
  a link leading outside the parent, a parent's deny pattern, the stricter of two levels, a level-1 parent, a parent
  whose scope cannot be created, the cost per level, a listing and a referenced file are each observed, and none relies
  on a comparison of grants. The composition-time probe of a profile belongs to the agent pack and is verified there.
- **Roots**: a root that does not exist is not granted until it exists and is named in the refusal; when no root
  exists every call is refused the same way, so the failure is loud on the first call.
- **Refusal kinds**: a directory is reported as not a file and a missing file as not found, so a tool keeps its own
  wording for each through `ToResult`.
- **The resolver for composite references**: `Resources` is the same reader behind a decorator that rewrites a refused
  reference in AgentKit's words, so a document's reference is held to the grants and follows the level exactly as a
  read does.
- **Enumeration**: `EnumerateFiles` lists what a read would permit, never enters a link, lists a hard-linked file at
  every level because no handle is opened per listed file, and drops a refused directory silently.

#### What Has No Seam

A network share, a FAT or exFAT file system and a file system not known to be local cannot be created on a developer
machine or on the CI runners. They are exercised **only through the injected scope-factory seam**: the internal
`OpenWith` overload takes the function that creates the scope, and the scenario supplies one that throws FileScope's
`PathAccessException` with the `NetworkRefused` fault. That proves AgentKit turns the creation failure into one refusal
naming the root, the reason and the `AcceptReducedGuarantees` opt-in, and that the opt-in is passed to the scope.

The **reduced-guarantee marker** is a different case: under the opt-in, a read from such a volume succeeds and the tool
adds one fixed note line (a caption for the image tools, a property for the Markdown outline) when FileScope reports
`ReducedGuarantees`. Producing that report needs a real network volume, which no seam can imitate without replacing the
FileScope behavior the marker depends on. It is therefore **covered by review, not by a test**: the review of the tool
sources checks that each read tool appends the note whenever `PathFile.ReducedGuarantees` is true, and the unit tests
assert that a plain local read reports it as false.

Unit tests reside in `PathAccessTests.cs` and `PathAccessCompositionTests.cs` within the
`DemaConsulting.AgentKit.Core.Tests` project, using
`Shared/LinkFixture.cs`. The reduced-guarantee flag a parent's query reports is merged into `PathFile.ReducedGuarantees`
on the same footing as the single-scope flag: it needs a real network volume, so it is covered by review.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **File system**: A scratch directory tree per test, created through `ScratchDirectory` from FileScope, holding the
  granted, second-granted and ungranted folders and the link fixtures
- **Link fixtures** (`Shared/LinkFixture.cs`): a folder link is a **junction on Windows**, which needs no privilege and
  is the kind of reparse point an attacker would use, and a **symbolic link on other platforms**; a file symbolic link
  and a hard link are created through the same helper. A link kind the machine cannot create (a file symbolic link on
  Windows without Developer Mode or an administrator) **skips the test with a reason**, unless the environment variable
  `FILESCOPE_REQUIRE_LINKS` is `1`, in which case the test **fails** instead. CI sets `FILESCOPE_REQUIRE_LINKS=1` for
  the build matrix, so a skipped control is never reported as covered
- **Platform notes**: The suite runs on Windows, Linux and macOS in CI. The refusal assertions compare the scratch
  directory's path case-insensitively. A grant root spelled through a link is covered by one scenario, which is also the
  class of spelling a macOS temporary directory presents (`/var` is a link to `/private/var`)
- **Mocking**: None, except the scope-factory seam described above, used for the creation failure and to record the
  options the scope is created with
- **Isolation**: Each test creates its own scratch tree, policy and access; no state is shared

### Acceptance Criteria

A unit test run passes when all thirty-nine scenarios below pass without error or exception beyond those explicitly
asserted, and every theory row passes. Any plain file refused, any file reached through a link that the level forbids
that is opened, any file reached through a link that the level permits that is refused, a hard-linked file opened
without the opt-in, a protected real name opened through an innocent link, a read through a delegated policy that its
parent forbids (a root leading outside the parent, a parent's pattern, a stricter level), a refusal that omits its
remedy or states a host absolute path or the content of the refused file, a missing root that is granted or not named, a
refusal that differs between calls, a refused or missing directory that throws instead of listing nothing, a link
entered by a listing, a link listed that a composed read refuses, a reference opened that the grants or the level
forbid, or a security setting that does not reach the scope constitutes a failure. A test skipped for a link kind the
machine cannot create is accepted only where `FILESCOPE_REQUIRE_LINKS` is not set.

### Test Scenarios

#### AgentKitCore-PathAccess-PlainPathsUnchanged: A Plain Path Is Read at Every Level

**Test**: `PathAccess_TryOpenRead_PlainPath_IsReadAtEveryLevel`

A theory over levels 1, 2 and 3. A plain file in the granted folder is opened by a relative name; the scenario asserts
no refusal, that `PathFile.Path` is the lexical absolute path, that the length and content match and that reduced
guarantees are not reported.

#### AgentKitCore-PathAccess-ContainedRead: A Path Outside Every Grant Is Refused With the Denial Map

**Test**: `PathAccess_TryOpenRead_PathOutsideEveryGrant_IsRefusedWithTheDenialMap`

Error path: an absolute path to an ungranted folder is refused by the policy's own pre-check, before the file system is
asked. Asserts the reason `PathNotPermitted` and a message saying the path is outside every permitted location and
enumerating the permitted locations.

#### AgentKitCore-PathAccess-ContainedRead: A Link Leading Outside the Grant Is Refused at Levels 3 and 2

**Test**: `PathAccess_TryOpenRead_FolderLinkOutsideTheGrant_IsRefusedAtLevels3And2`

A theory over levels 3 and 2. A link inside the grant to an ungranted folder holding a file. The path as written lies
inside the grant, so the lexical pre-check passes and only the file system refuses. Asserts a `PathNotPermitted` denial
carrying the level's remedy (`level 3 refuses links`, or `outside every permitted location` for level 2), the link as
the model wrote it, and neither the scratch path nor the content of the file.

#### AgentKitCore-PathAccess-Unrestricted: The Same Link Is Followed at Level 1

**Test**: `PathAccess_TryOpenRead_FolderLinkOutsideTheGrant_IsFollowedAtLevel1`

The same layout under `PathPolicy.Unrestricted` opens the file through the link and reads its content, proving level 1
trusts the file system rather than refusing by accident.

#### AgentKitCore-PathAccess-WithinFollowsToGrant: A Link to Another Grant Is Refused at Level 3 and Followed at Level 2

**Test**: `PathAccess_TryOpenRead_FolderLinkToAnotherGrant_IsRefusedAtLevel3AndFollowedAtLevel2`

A link in the first grant to the second grant. Level 3 refuses it with the `level 3 refuses links` remedy and no host
path; level 2 opens the file and reports the path as written (`a/to-b/shared.txt`), never the target. This is the
scenario that separates the two contained levels.

#### AgentKitCore-PathAccess-ContainedRead: A File Symbolic Link Is Refused at Level 3

**Test**: `PathAccess_TryOpenRead_FileSymbolicLink_IsRefusedAtLevel3`

A symbolic link to a file inside the grant is refused as a link. Skipped where the machine cannot create a file
symbolic link and `FILESCOPE_REQUIRE_LINKS` is not set.

#### AgentKitCore-PathAccess-HardLinks: A Hard-Linked File Is Refused Unless Allowed

**Test**: `PathAccess_TryOpenRead_HardLinkedFile_IsRefusedUnlessAllowed`

A file with a second name in the granted folder. Levels 3 and 2 refuse it with a message containing
`more than one hard link`; level 3 with `AllowHardLinks` opens it; level 1 opens it. A hard link has no path that points
outside a grant, so only the file system's link count can tell it apart.

#### AgentKitCore-PathAccess-DenyOnRealPath: A Link to a Protected Real Name Is Refused

**Test**: `PathAccess_TryOpenRead_LinkToAProtectedRealName_IsRefused`

A second grant withholds the folder `vault`; one link with an innocent name points at `vault` and another at an
ordinary folder. At level 2 the read through the first is refused with `protected pattern` and the read through the
second succeeds. Pins the interim filter on the real path of the opened file, which a check of the written name
cannot do.

#### AgentKitCore-PathAccess-RefusalAdvice: A Protected Name Is Refused With Its Remedy

**Test**: `PathAccess_TryOpenRead_ProtectedName_RefusalStatesRemedy`

A grant withholding `*.pem`, and a second grant withholding the folder `vault` reached through a link with an innocent
name. A direct read of a `.pem` file (the lexical refusal), a read through the link (the real-path refusal) and a
reference to the `.pem` file (the resolver refusal) each carry `Ask the host to narrow the pattern` and name no host
path.

#### AgentKitCore-PathAccess-DenyOnRealPath: Overlapping Grants Allow Unless Every Grant Denies

**Test**: `PathAccess_TryOpenRead_OverlappingGrants_AllowWinsUnlessEveryGrantDenies`

A theory over whether a nested grant keeps the `*.pem` pattern of its enclosing grant. Without it the file is opened,
with it the file is refused with `protected pattern`. The filter only narrows what the level allows and an
overlapping grant without the pattern still wins, as the lexical decision has always treated overlap.

#### AgentKitCore-PathAccess-DenyOnRealPath: A Root Spelled Through a Link Still Enforces Its Patterns

**Test**: `PathAccess_TryOpenRead_RootSpelledThroughALink_IsReadAndPatternsStillApply`

The grant root is named through a junction (or symbolic link). An ordinary file is read; a `*.pem` file is refused. Pins
that the filter compares below the real root, not the spelled one.

#### AgentKitCore-PathAccess-DenyOnRealPath: A Pattern Naming the Root Is Honored Through a Link

**Tests**:

- `PathAccess_TryOpenRead_PatternNamingTheRootReachedThroughALink_IsRefused`
- `PathAccess_TryOpenRead_PatternNamingAFolderAboveTheRootReachedThroughALink_IsRead`
- `PathAccess_TryOpenRead_PatternNamingTheRootReachedThroughAnotherGrantsLink_IsRefused`

A grant over a folder called `vault` that withholds `vault`, reached through a link with an innocent name (a theory over
levels 2 and 3), and through a link from another grant at level 2: the read is refused with `protected pattern`, since
the path as written never carries the root's real name and only the real-path filter can withhold it. A grant reached
through a link to `vault/ws` with the same pattern is read: a name above the root is not held against the grant.

#### AgentKitCore-PathAccess-MissingRoot: A Missing Root Is Not Granted and Is Named

**Test**: `PathAccess_TryOpenRead_MissingRoot_IsNotGrantedAndIsNamed`

One existing grant and one whose folder does not exist. The existing one reads; the other is refused with
`not granted until it exists` and names the root relative to the working directory (`'../later'`), with no host path.

#### AgentKitCore-PathAccess-MissingRoot: When No Root Exists Every Call Is Refused the Same Way

**Test**: `PathAccess_TryOpenRead_NoRootExists_IsRefusedOnEveryCall`

The only grant does not exist. Two reads of different names are both refused with the same message, saying the location
is not granted until it exists. Verifies the failure is whole and loud rather than an empty scope that fails later.

#### AgentKitCore-PathAccess-PlainPathsUnchanged: A Directory and a Missing File Are Reported by Kind

**Test**: `PathAccess_TryOpenRead_DirectoryAndMissingFile_AreReportedByKind`

A directory is reported as `NotAFile` with reason `InvalidRequest`, a missing file as `NotFound` with reason
`TargetNotFound`, and `ToResult` substitutes the tool's own text for each (and the default text when none is given), so
each tool keeps its existing wording.

#### AgentKitCore-PathAccess-ReducedRefused: A Scope Refused as a Network Location Names the Root and the Opt-In

**Test**: `PathAccess_TryOpenRead_ScopeCreationRefusedAsNetwork_NamesTheRootAndTheOptIn`

The injected scope factory throws `PathAccessException` with `NetworkRefused`, as FileScope does for a network share.
Asserts the refusal contains `AcceptReducedGuarantees` and `network share`, names the root relative to the working
directory (`'.'`), discloses no host path, and that a reference through `Resources` is refused with the same message.
This is the only coverage of a network, FAT or unknown file system (see *What Has No Seam*).

#### AgentKitCore-PathAccess-ReducedAccepted: The Policy's Security Reaches the Scope

**Test**: `PathAccess_Open_PolicySecurity_IsPassedToTheScope`

A level-2 policy accepting hard links and reduced guarantees, with one read-only root, one read-write root and one
missing root. A recording scope factory captures the options and the scenario asserts: `Within`, read-only, both opt-ins
passed, the supplied base directory, and exactly the two roots that exist, the read-write one included. Proves the
opt-in reaches the scope; the marker the tools add under it is covered by review.

#### AgentKitCore-PathAccess-Unrestricted: A Level-1 Access Is a Following Read-Only Scope Without Roots

**Test**: `PathAccess_Open_UnrestrictedPolicy_IsAFollowingReadOnlyScopeWithoutRoots`

A level-1 read-write policy. The captured options are `Follow`, read-only and have no roots, so a read access never
writes whatever the grant's access level.

#### AgentKitCore-PathAccess-ContainedRead: A Reference Is Held to the Grants

**Test**: `PathAccess_Resources_ReferencesAreHeldToTheGrants`

A document folder inside the first grant, a sibling grant and an ungranted folder. A reference beside the document and
one that climbs above it under the sibling grant both open; one that lands in the ungranted folder is refused with
`outside every permitted location` and no host path. Verifies composite references are decided by the same grants as
a read.

#### AgentKitCore-PathAccess-WithinFollowsToGrant: A Reference Through a Link Follows the Level

**Test**: `PathAccess_Resources_ReferenceThroughALink_FollowsTheLevel`

A link in the first grant to the second. At level 3 the reference is refused with `level 3 refuses links` and no host
path; at level 2 it opens.

#### AgentKitCore-PathAccess-DenyOnRealPath: A Protected Reference Is Refused

**Test**: `PathAccess_Resources_ProtectedReference_IsRefused`

A grant withholding `*.pem`. A reference to a matching file is refused with `protected pattern`; an ordinary one opens.

#### AgentKitCore-PathAccess-EnumerationNeverEntersLinks: Permitted Files Are Listed and Protected Ones Are Not

**Test**: `PathAccess_EnumerateFiles_PermittedFiles_AreListedAndProtectedOnesAreNot`

Files at the top and nested, a dot-prefixed file, a `*.pem` file and a file inside a withheld `vault` folder. The
listing contains the first three and omits the last two, so it reports what a read would permit, hidden files
included, and nothing a read would refuse.

#### AgentKitCore-PathAccess-EnumerationNeverEntersLinks: Directories Are Interpreted as a Read Is

**Test**: `PathAccess_EnumerateFiles_Directories_AreInterpretedAsAReadIs`

An ungranted directory lists nothing and does not throw; an omitted directory lists the working directory; a relative
directory lists only that subfolder.

#### AgentKitCore-PathAccess-EnumerationNeverEntersLinks: A Folder Link Is Never Entered

**Test**: `PathAccess_EnumerateFiles_FolderLink_IsNeverEntered`

A theory over levels 1, 2 and 3. A link to an ungranted folder holding a file beside a plain file: only the plain file
is listed at every level, so a listing never names a file outside the grants, even at level 1.

#### AgentKitCore-PathAccess-EnumerationNeverEntersLinks: A Hard-Linked File Is Listed at Every Level

**Test**: `PathAccess_EnumerateFiles_HardLinkedFile_IsListedAtEveryLevel`

Both names of a hard-linked file are listed at levels 3, 2 and 1, because no handle is opened per listed file; a read of
it is refused where the level says so (see `AgentKitCore-PathAccess-HardLinks`). This is the one place a listing is
wider than a read, and the scenario pins it.

#### AgentKitCore-PathAccess-EnumerationNeverEntersLinks: A File Link Is Listed Only Where the Level Follows It

**Test**: `PathAccess_EnumerateFiles_FileLink_IsListedOnlyWhereTheLevelFollowsIt`

A symbolic link to a file: level 3 lists only the original, levels 2 and 1 list the link as well.

#### AgentKitCore-PathAccess-EnumerationNeverEntersLinks: A Missing Pattern Is a Programming Error

**Test**: `PathAccess_EnumerateFiles_MissingPattern_ThrowsArgumentException`

A theory over `null` and an empty search pattern: the pattern belongs to the tool, not the model, so a missing one
throws.

#### AgentKitCore-PathAccess-Composition: A Plain Path Is Read Through a Chain

**Test**: `PathAccess_TryOpenRead_PlainPathThroughTheChain_IsRead`

A theory over the level pairs 3/3, 2/2 and 2/3. A plain file is opened through a parent, a child narrowed from it and a
grandchild narrowed from that, each over the same folder. Each opens it and reports the lexical path. This is the guard
for the comparison of real paths between two scopes on every operating system: the file the delegated scope opened and
the entry the parent's scope reports must agree.

#### AgentKitCore-PathAccess-Composition: A Child Root Linked Outside the Parent Yields Nothing

**Test**: `PathAccess_TryOpenRead_ChildRootLinkedOutsideTheParent_IsRefused`

A theory over levels 3 and 2. A link inside the parent's folder leads to an ungranted folder and is the narrowed
policy's root. The same root on a policy of its own opens the file, showing why the hole exists (a scope trusts its
roots); the narrowed policy is refused by the parent's scope with the parent's remedy (`level 3 refuses links`, or
`outside every permitted location`) and no host path or content.

#### AgentKitCore-PathAccess-Composition: A Parent's Deny Pattern Withholds the Real Path in the Child

**Test**: `PathAccess_TryOpenRead_ParentDenyPatternOnTheRealPath_WithholdsInTheChild`

The parent withholds `vault` in its second grant; the child states both grants with no pattern. A link with an innocent
name to `vault` is refused with the protected-pattern remedy and no host path; a link to an ordinary folder is read.

#### AgentKitCore-PathAccess-Composition: The Stricter Side Wins

**Test**: `PathAccess_TryOpenRead_ChildAndParent_StricterSideWins`

A level-2 parent over two roots and a link between them. The parent follows the link; a child at level 3 refuses it as a
link; a child with only the first root refuses it as outside its locations; a plain file is read by the level-3 child.

#### AgentKitCore-PathAccess-Composition: A Level-1 Parent Contributes Only Its Patterns

**Test**: `PathAccess_TryOpenRead_Level1Parent_ContributesItsDenyPatternsOnly`

A level-1 parent withholding `*.pem` and a level-3 child confined to one folder. The pattern withholds, a file outside
the child's grant is refused, and an ordinary file is read, so the level-1 ancestor adds its patterns and no roots.

#### AgentKitCore-PathAccess-Composition: A Parent Scope That Cannot Be Created Refuses the Child

**Test**: `PathAccess_TryOpenRead_ParentScopeCannotBeCreated_RefusesTheChild`

Through the scope-factory seam the parent's scope (created first) is refused as a network location while the child's is
fine. The read is refused with the parent's explanation naming the opt-in, and exactly two scopes were requested.

#### AgentKitCore-PathAccess-Composition: One Scope Per Level

**Test**: `PathAccess_Open_ChainOfPolicies_CreatesOneScopePerLevel`

A counting factory shows one, two and three scopes for a policy, its child and its grandchild, so the cost grows with
the depth and not with the files read.

#### AgentKitCore-PathAccess-Composition: A Listing Honors the Parent

**Test**: `PathAccess_EnumerateFiles_ParentRefusesTheFolderOrTheName_ListsNothingForIt`

A child whose root is a link leading outside the parent lists nothing; a child over the parent's own folder omits a file
the parent's pattern withholds although the child states no pattern.

#### AgentKitCore-PathAccess-Composition: A Listing Omits a Link an Ancestor Refuses

**Test**: `PathAccess_EnumerateFiles_LinkEntryAnAncestorRefuses_IsNotListed`

A file link whose target the child's own scope follows but the parent's does not is refused by a read through the child
and omitted by the child's listing and by the parent's own; a plain file and a link to a file inside the parent are
still listed, so the listing and the read agree.

#### AgentKitCore-PathAccess-Composition: A Parent's Refusal of a Reference Keeps Its Wording

**Test**: `PathAccess_Resources_ParentRefusal_KeepsItsWording`

A document folder that is a link leading outside the parent, used as the child's root. A reference beside the document
is refused in the parent's words (`level 3 refuses links`), not as a protected pattern, and with no host path.

#### AgentKitCore-PathAccess-Composition: A Reference Through a Chain Is Opened Unless Withheld

**Test**: `PathAccess_Resources_ReferenceThroughTheChain_IsOpenedUnlessWithheld`

A document folder under a parent that withholds `*.pem`, with a child over the same folder. A reference to an ordinary
file opens (so the identity a resolver reports agrees with the parent's real path), and a reference to a `.pem` file is
refused as a protected pattern although the child states no pattern.

#### AgentKitCore-PathAccess-DenyOnRealPath: The On-Disk Name Is Matched Ignoring Case

**Test**: `PathAccess_TryOpenRead_DenyPatternAgainstTheOnDiskName_IgnoresCase`

A grant withholds `secret`; a link with an innocent name leads to a folder that is called `SeCrEt` on disk. The read is
refused as a protected pattern on every platform, because the real path from the opened handle is matched ignoring case.

#### AgentKitCore-PathAccess-DenyOnRealPath: Every Case Variant Is Withheld on a Case-Sensitive File System

**Test**: `PathAccess_TryOpenRead_DenyPatternOnACaseSensitiveFileSystem_WithholdsEveryCaseVariant`

Linux only (`Assert.SkipUnless`; distinct-case sibling folders cannot exist elsewhere, so the scenario is reported as
skipped there and runs in the Linux leg of the CI matrix). Folders `secret`, `SECRET` and `Secret` each hold a file; a
parent withholds `secret` and a child states its own grant without the pattern. All three variants are refused through
both policies and an ordinary file is read, so neither the parent's case rule nor a child's re-cased pattern can let one
through.
