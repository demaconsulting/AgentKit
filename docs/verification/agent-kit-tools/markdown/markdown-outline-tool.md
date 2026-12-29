### MarkdownOutlineTool Unit Verification Design

This document describes the unit-level verification strategy for the `MarkdownOutlineTool` class.

#### Verification Approach

Nothing is mocked or stubbed. Each scenario uses real `PathPolicy` and real Markdown files; heading
ranges, max depth, empty outlines and denials are checked through `InvokeAsync`. This keeps
verification at the same boundary the runtime or composing application uses, rather than proving a
substitute behaves consistently with itself.

Returned results and file system state are both checked where the unit mutates or reads files. A
successful response must correspond to the real state change or read, and a refusal must leave the
protected state unchanged.

The outline reads the file through a per-call `PathAccess`, and parses it from the opened stream, so the file system
and the policy's security level decide whether a link may be followed. The link scenarios verify that at the tool
boundary under all three levels (a link to an outside location, a link to another granted location, a file symbolic
link, a hard-linked file and a link whose real name a deny pattern protects) with real links created before the
policy is built; each refusal must carry the level's remedy and disclose neither outside content nor a host path.
The reduced-guarantees property the outline adds under `AcceptReducedGuarantees` needs a real network volume and is
covered by review, as stated in *PathAccess Unit Verification Design*.

Unit tests reside in `Markdown/MarkdownOutlineToolTests.cs` and, for the link scenarios,
`Markdown/MarkdownOutlineToolLinkTests.cs` within the `DemaConsulting.AgentKit.Tools.Tests` project, using
`TextFile/LinkConfinement.cs` and `Shared/LinkFixture.cs`.

#### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **Dependencies**: No external services, databases, or network access required
- **State**: Each scenario creates the temporary file tree containing the files and directories it
  needs
- **Links**: The link scenarios create a junction (Windows) or a symbolic link (elsewhere), a file symbolic link and a
  hard link through `Shared/LinkFixture.cs`; a link kind the machine cannot create skips the test unless
  `FILESCOPE_REQUIRE_LINKS=1`, which CI sets, in which case it fails
- **Isolation**: Each test constructs its own policy, tool, pack or helper state; no state is shared

#### Acceptance Criteria

A unit test run passes when all 11 requirement scenarios below, covering 18 listed test method
entries, pass without error or exception beyond those explicitly asserted. A missing name or
description, accepted null construction input, wrong capability or tool order, ignored policy
decision, leaked path, unsafe file mutation, malformed request thrown as a framework error, or
returned content that violates a configured ceiling constitutes a failure. A link followed that the security
level forbids, a refusal without the level's remedy, or a refusal that discloses outside content or a host path
likewise constitutes a failure.

#### Test Scenarios

##### AgentKitTools-Markdown-OutlineTool-ToolName: Tool Name

**Test**: `MarkdownOutlineTool_ToolName_Constant_IsTheFamilyQualifiedName`

The listed tests prove the published tool name is the family-qualified name the pack claims.

##### AgentKitTools-Markdown-OutlineTool-GuardedConstruction: Guarded Construction

**Test**: `MarkdownOutlineTool_Create_NullPolicy_ThrowsArgumentNullException`

The listed tests prove a missing policy is a programming error rather than a denial.

##### AgentKitTools-Markdown-OutlineTool-Sections: Sections

**Test**: `MarkdownOutlineTool_Outline_KnownFile_ReportsSectionsWithLineRanges`

The listed tests prove the outline reports each section's level, title, and 1-based line range,
skipping a fenced hash.

##### AgentKitTools-Markdown-OutlineTool-MaxDepth: Max Depth

**Test**: `MarkdownOutlineTool_Outline_MaxDepth_FiltersDeeperHeadings`

The listed tests prove maxDepth filters which headings are reported while section ends stay correct.

##### AgentKitTools-Markdown-OutlineTool-EmptyOutline: Empty Outline

**Test**: `MarkdownOutlineTool_Outline_FileWithoutHeadings_ReturnsEmptyOutline`

The listed tests prove a file with no headings is an empty outline, not a refusal.

##### AgentKitTools-Markdown-OutlineTool-PolicyGoverned: Policy Governed

**Test**: `MarkdownOutlineTool_Outline_PathOutsideGrants_ReturnsDenial`

The listed tests prove a path outside the grants is refused with a returned denial.

##### AgentKitTools-Markdown-OutlineTool-LargeDocument: Large Document

**Test**: `MarkdownOutlineTool_Outline_LargeDocument_ReportsHeadingsNotADenial`

The listed tests prove a document larger than the read ceiling is outlined by streaming its headings
rather than refused, with the late heading reported at its correct line range.

##### AgentKitTools-Markdown-OutlineTool-MissingOrDirectory: Missing Or Directory

**Test**: `MarkdownOutlineTool_Outline_MissingFile_ReturnsDenial`

The listed tests prove a missing file is refused as target-not-found rather than throwing.

##### AgentKitTools-Markdown-OutlineTool-BoundedResult: Bounded Result

**Test**: `MarkdownOutlineTool_Outline_OutlineBeyondTheResultCeiling_ReturnsDenialNamingTheCeiling`

The listed tests prove that, without retention of large outputs, the outline of a sixty-section
document under a 500-character ceiling is refused with exactly the `ResourceTooLarge` text naming
the ceiling.

##### AgentKitTools-Markdown-OutlineTool-OversizedResultRetainable: Oversized Result Retainable

**Test**: `MarkdownOutlineTool_Outline_OutlineBeyondTheResultCeilingWithRetention_IsRetainedIndented`

The listed tests prove that, composed with retention at the 1,000-character retention minimum, the
outline is answered with a preview naming `output-1`, and that searching the retained outline finds
the last section's title on a line of its own — the indented form a model can page.

##### AgentKitTools-Markdown-OutlineTool-LinkConfinement: Link Confinement

**Test**: `MarkdownOutlineTool_Outline_PlainPath_OutlinesAtEveryLevel`

**Test**: `MarkdownOutlineTool_Outline_FolderLinkOutsideTheGrant_IsRefusedAtLevels3And2`

**Test**: `MarkdownOutlineTool_Outline_FolderLinkOutsideTheGrant_IsFollowedAtLevel1`

**Test**: `MarkdownOutlineTool_Outline_FolderLinkToAGrantedLocation_IsRefusedAtLevel3`

**Test**: `MarkdownOutlineTool_Outline_FolderLinkToAGrantedLocation_IsFollowedAtLevel2`

**Test**: `MarkdownOutlineTool_Outline_FileSymbolicLink_IsRefusedAtLevel3`

**Test**: `MarkdownOutlineTool_Outline_HardLinkedFile_IsRefusedByDefaultAndOutlinedWhenAllowed`

**Test**: `MarkdownOutlineTool_Outline_LinkToADeniedRealName_IsRefusedAtLevel2`

The listed tests prove the outline never leaves the grants through a link. A plain document is outlined at all three
levels; a link to an outside location is refused at levels 3 and 2 with the level's remedy and followed at level 1; a
link to another granted location is refused at level 3 and followed at level 2; a file symbolic link is refused at
level 3; a hard-linked document is refused by default and outlined when the policy allows hard links; and a link to a
folder whose real name a deny pattern protects is refused. No refusal discloses outside content or a host path.
