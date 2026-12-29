### FileListTool Unit Verification Design

This document describes the unit-level verification strategy for the `FileListTool` class.

#### Verification Approach

Nothing is mocked or stubbed. Each scenario uses real `PathPolicy` and real files; omitted directory
discovery, glob filtering, type-agnostic listing and denials are checked through `InvokeAsync`. This
keeps verification at the same boundary the runtime or composing application uses, rather than
proving a substitute behaves consistently with itself.

Returned results and file system state are both checked where the unit mutates or reads files. A
successful response must correspond to the real state change or read, and a refusal must leave the
protected state unchanged.

The listing walks `PathAccess.EnumerateFiles`, once for the named directory and once per permitted location when the
directory is omitted, and the link scenarios verify at the tool boundary what that walk does under all three security
levels: it never enters a link folder, whether it names the working directory or discovers every location, so no file
outside the grants is ever named; a named directory that is a link is refused at levels 3 and 2 with the level's remedy
and followed at level 1, and a link to another granted location is followed at level 2 only; a file symbolic link is
listed only where the level follows it; a hard-linked file is listed whether or not hard links are allowed, because the
refusal belongs to the read, not the listing; and a file whose real name a deny pattern protects is not listed, whether
it is reached through a folder link or is a file link itself. A listing is headed by the absolute path of its
location by design, so the listing scenarios assert what the names beneath the header disclose and the shared refusal
assertions, which also forbid a host path, are applied to a denial only.

Unit tests reside in `File/FileListToolTests.cs` and, for the link scenarios, `File/FileListToolLinkTests.cs` within
the `DemaConsulting.AgentKit.Tools.Tests` project, using `TextFile/LinkConfinement.cs` and `Shared/LinkFixture.cs`.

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

A unit test run passes when all 9 requirement scenarios below, covering 20 listed test method
entries, pass without error or exception beyond those explicitly asserted. A missing name or
description, accepted null construction input, wrong capability or tool order, ignored policy
decision, leaked path, unsafe file mutation, malformed request thrown as a framework error, or
returned content that violates a configured ceiling constitutes a failure. A link entered by a listing, a file
outside the grants named, a link followed that the security level forbids, a refusal without the level's remedy, or a
refusal that discloses outside content likewise constitutes a failure.

#### Test Scenarios

##### AgentKitTools-File-ListTool-ToolName: Tool Name

**Test**: `FileListTool_ToolName_Constant_IsTheFamilyQualifiedName`

**Test**: `FileListTool_Create_ConstructedTool_CarriesTheToolNameAndADescription`

The listed tests prove the published tool name is the family-qualified name the pack claims; the
constructed tool carries the published name and a description.

##### AgentKitTools-File-ListTool-GuardedConstruction: Guarded Construction

**Test**: `FileListTool_Create_NullPolicy_ThrowsArgumentNullException`

The listed tests prove a missing policy is a programming error rather than a denial.

##### AgentKitTools-File-ListTool-TypeAgnostic: Type Agnostic

**Test**: `FileListTool_List_TypeAgnostic_ReportsFilesOfEveryType`

The listed tests prove a listing of any file type is returned, not only text files.

##### AgentKitTools-File-ListTool-Discovery: Discovery

**Test**: `FileListTool_List_OmittedDirectory_ListsEveryPermittedLocationIncludingEmpty`

**Test**: `FileListTool_List_EmptyDirectory_ReturnsNoFilesMatchedNotADenial`

The listed tests prove an omitted directory lists every permitted location, including an empty one;
an empty directory is reported as a fact, not refused.

##### AgentKitTools-File-ListTool-Glob: Glob

**Test**: `FileListTool_List_GlobPattern_RestrictsToMatchingFiles`

The listed tests prove a glob pattern restricts the listing, and a recursive prefix is honored.

##### AgentKitTools-File-ListTool-PolicyGoverned: Policy Governed

**Test**: `FileListTool_List_DirectoryOutsideGrants_ReturnsDenial`

The listed tests prove a directory outside the grants is refused, disclosing the permitted location.

##### AgentKitTools-File-ListTool-BoundedResult: Bounded Result

**Test**: `FileListTool_List_ListingBeyondTheResultCeiling_ReturnsDenialNamingTheCeiling`

The listed tests prove that, without retention of large outputs, a listing of forty files under a
100-character ceiling is refused with exactly the `ResourceTooLarge` text naming the ceiling, and no
partial listing is returned.

##### AgentKitTools-File-ListTool-OversizedResultRetainable: Oversized Result Retainable

**Test**: `FileListTool_List_ListingBeyondTheResultCeilingWithRetention_IsRetainedForPaging`

The listed tests prove that, composed with retention at the 1,000-character retention minimum, a
listing of two hundred files is answered with a preview naming `output-1`, and that
`tool_output_search` finds the last file in the retained listing.

##### AgentKitTools-File-ListTool-LinkConfinement: Link Confinement

**Test**: `FileListTool_List_PlainPath_ListsAtEveryLevel`

**Test**: `FileListTool_List_DirectoryHoldingAnOutsideLink_NeverEntersTheLink`

**Test**: `FileListTool_List_DirectoryNamesAnOutsideLink_IsRefusedAtLevels3And2`

**Test**: `FileListTool_List_DirectoryNamesAnOutsideLink_IsFollowedAtLevel1`

**Test**: `FileListTool_List_DirectoryNamesALinkToAGrantedLocation_IsRefusedAtLevel3`

**Test**: `FileListTool_List_DirectoryNamesALinkToAGrantedLocation_IsFollowedAtLevel2`

**Test**: `FileListTool_List_FileSymbolicLinkToAGrantedFile_IsListedOnlyWhereTheLevelFollowsIt`

**Test**: `FileListTool_List_HardLinkedFile_IsListedWhetherOrNotHardLinksAreAllowed`

**Test**: `FileListTool_List_LinkToADeniedRealName_IsNotListedAtLevel2`

**Test**: `FileListTool_List_FileSymbolicLinkToADeniedRealName_IsNotListedAtLevel2`

The listed tests prove a listing never leaves the grants through a link. A plain directory is listed at every level; a
directory holding a link to an outside location is listed without entering the link at every level, never naming the
outside file; a named link to an outside location is refused at levels 3 and 2 and followed at level 1; a named link
to another granted location is refused at level 3 and followed at level 2; a file symbolic link is listed only where
the level follows it; a hard-linked file is listed whether or not hard links are allowed; and neither a link to a
folder nor a file symbolic link whose real name a deny pattern protects is listed at level 2.
