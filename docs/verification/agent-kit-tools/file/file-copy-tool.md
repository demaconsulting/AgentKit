### FileCopyTool Unit Verification Design

This document describes the unit-level verification strategy for the `FileCopyTool` class.

#### Verification Approach

Nothing is mocked or stubbed. Each scenario uses real `PathPolicy` and real files; source and
destination state, overwrite behavior and endpoint policy decisions are checked through
`InvokeAsync`. This keeps verification at the same boundary the runtime or composing application
uses, rather than proving a substitute behaves consistently with itself.

Returned results and file system state are both checked where the unit mutates or reads files. A
successful response must correspond to the real state change or read, and a refusal must leave the
protected state unchanged.

Unit tests reside in `File/FileCopyToolTests.cs` and `File/FileCopyToolLinkTests.cs` within the
`DemaConsulting.AgentKit.Tools.Tests` project. The link scenarios use `TextFile/LinkConfinement.cs` and
`Shared/LinkFixture.cs`; a link kind the machine cannot create skips its test unless `FILESCOPE_REQUIRE_LINKS` is set,
in which case it fails.

#### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **Dependencies**: No external services, databases, or network access required
- **State**: Each scenario creates the temporary file tree containing the files and directories it
  needs
- **Isolation**: Each test constructs its own policy, tool, pack or helper state; no state is shared

#### Acceptance Criteria

A unit test run passes when all 9 requirement scenarios below, covering 19 listed test method entries, pass without
error or exception beyond those explicitly asserted, and every theory row passes. A missing name or description,
accepted null construction input, wrong capability or tool order, ignored policy decision, a source reached through a
link the level forbids that is copied, a destination link written through, a file copied onto itself, leaked path,
unsafe file mutation, malformed request thrown as a framework error, or returned content that violates a configured
ceiling constitutes a failure.

#### Test Scenarios

##### AgentKitTools-File-CopyTool-ToolName: Tool Name

**Test**: `FileCopyTool_ToolName_Constant_IsTheFamilyQualifiedName`

The listed tests prove the published tool name is the family-qualified name the pack claims.

##### AgentKitTools-File-CopyTool-GuardedConstruction: Guarded Construction

**Test**: `FileCopyTool_Create_NullPolicy_ThrowsArgumentNullException`

The listed tests prove a missing policy is a programming error rather than a denial.

##### AgentKitTools-File-CopyTool-Copies: Copies

**Test**: `FileCopyTool_Copy_RelativePaths_CopiesTheFileContent`

The listed tests prove a permitted copy addressed by bare relative names duplicates the file's
content.

##### AgentKitTools-File-CopyTool-PerEndpointPolicy: Per Endpoint Policy

**Test**: `FileCopyTool_Copy_ReadOnlySourceToWritableDestination_IsPermitted`

**Test**: `FileCopyTool_Copy_DestinationOutsideWriteGrant_ReturnsDenial`

The listed tests prove a source a read grant permits but a write grant does not can still be copied
into a writable location — the two decisions are judged per endpoint; a copy whose destination a
write grant does not cover is refused.

##### AgentKitTools-File-CopyTool-NoClobber: No Clobber

**Test**: `FileCopyTool_Copy_ExistingDestinationWithoutOverwrite_ReturnsDenialAndLeavesItUnchanged`

**Test**: `FileCopyTool_Copy_ExistingDestinationWithOverwrite_ReplacesIt`

The listed tests prove a copy refuses to overwrite an existing destination unless overwrite is true;
a copy overwrites an existing destination when overwrite is explicitly true.

##### AgentKitTools-File-CopyTool-MissingSource: Missing Source

**Test**: `FileCopyTool_Copy_MissingSource_ReturnsDenialNamingNoTool`

The listed tests prove a missing source is refused with a plain fact that names no other tool.

##### AgentKitTools-File-CopyTool-SourceLinkConfinement: Source Link Confinement

**Test**: `FileCopyTool_Copy_PlainSource_IsCopiedAtEveryLevel`

**Test**: `FileCopyTool_Copy_SourceFileLinkOutsideTheGrant_IsRefusedAtBlockAndWithin`

**Test**: `FileCopyTool_Copy_SourceFileLinkToAGrantedLocation_IsCopiedAtWithin`

**Test**: `FileCopyTool_Copy_SourceFileLinkToAGrantedLocation_IsRefusedAtBlock`

**Test**: `FileCopyTool_Copy_SourceThroughAFolderLinkOutside_IsRefusedAtBlockAndWithin`

**Test**: `FileCopyTool_Copy_SourceHardLinkedFile_IsRefusedByDefaultAndCopiedWhenAllowed`

**Test**: `FileCopyTool_Copy_SourceRealNameDenied_IsRefusedAtWithin`

The listed tests prove a plain source is copied at every level; a file link or a path through a folder link that
leaves the grants is refused at levels 3 and 2 with the level's remedy, creating no destination and disclosing neither
the outside content nor a host path; a file link to another granted location is copied at level 2 (to a regular file)
and refused at level 3; a hard-linked source is refused by default and copied when hard links are allowed; and a file
whose real name a deny pattern protects is refused through a link with an innocent name while a permitted file beside it
is copied.

##### AgentKitTools-File-CopyTool-DestinationLink: Destination Link

**Test**: `FileCopyTool_Copy_DestinationFileLink_IsRefusedAndTargetUnchanged`

The listed tests prove a destination that is a file link is refused with and without `overwrite`, whether the link
leads to an existing file, which keeps its content, or is dangling, whose target is not created.

##### AgentKitTools-File-CopyTool-SameFile: Same File

**Test**: `FileCopyTool_Copy_SourceSameAsDestination_IsRefusedAndLeavesTheFileIntact`

**Test**: `FileCopyTool_Copy_DestinationThroughAFolderLinkAliasOfTheSource_IsRefusedAndLeavesTheSourceIntact`

**Test**: `FileCopyTool_Copy_DestinationHardLinkedToTheSource_IsRefusedAndLeavesTheSourceIntact`

The listed tests prove a copy of a file onto itself is refused as the same file, with the remedy and no host path, and
leaves the content intact, whatever the spelling of the destination: plainly or with a redundant segment, through a
folder link that aliases the source's folder at every level, and as a hard link of the source when hard links are
allowed, each with the overwrite permitted. Sameness is decided by file identity of the opened destination, so the
alias cases truncate nothing. The folder-link and hard-link scenarios run where the platform can create the links (Linux
and macOS with `FILESCOPE_REQUIRE_LINKS=1` in CI); on a host that cannot, they report as not executed.

The scenarios do not cover a copy that fails mid-stream with `overwrite` permitted: the destination was opened in place,
so it is left truncated or partial. That is accepted until the write side is confined (step B), and no test asserts it.
