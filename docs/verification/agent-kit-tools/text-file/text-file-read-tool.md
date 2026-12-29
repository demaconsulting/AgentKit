### TextFileReadTool Unit Verification Design

This document describes the unit-level verification strategy for the `TextFileReadTool` class.

#### Verification Approach

Nothing is mocked or stubbed. Each scenario uses real `PathPolicy` and real files; ranged, numbered
output and binary refusals are checked through `InvokeAsync`. This keeps verification at the same
boundary the runtime or composing application uses, rather than proving a substitute behaves
consistently with itself.

Returned results and file system state are both checked where the unit mutates or reads files. A
successful response must correspond to the real state change or read, and a refusal must leave the
protected state unchanged.

The tool opens the file through a per-call `PathAccess` rather than a path check followed by a separate open, so the
file system, not the text of the path, decides whether a link may be followed. That decision is verified here at the
tool boundary, in addition to the unit scenarios of *PathAccess Unit Verification Design*: a link to an outside
location, a link to another granted location, a file symbolic link, a hard-linked file and a link whose real name a deny
pattern protects are each read under all three security levels, with real links created before the policy is built so
that only the file system can refuse them. Each refusal must carry the level's remedy and neither the content of the
refused file nor a host absolute path. The existing scenarios, which use plain paths, run against the same policies
and so prove that confinement left plain reads unchanged.

Unit tests reside in `TextFile/TextFileReadToolTests.cs` and, for the link scenarios,
`TextFile/TextFileReadToolLinkTests.cs` within the `DemaConsulting.AgentKit.Tools.Tests` project, using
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

A unit test run passes when all 13 requirement scenarios below, covering 33 listed test method
entries, pass without error or exception beyond those explicitly asserted. A missing name or
description, accepted null construction input, wrong capability or tool order, ignored policy
decision, leaked path, unsafe file mutation, malformed request thrown as a framework error, or
returned content that violates a configured ceiling constitutes a failure. A link followed that the
security level forbids, a link refused that it permits, a refusal without the level's remedy, or a
refusal that discloses the refused file's content or a host path likewise constitutes a failure.

#### Test Scenarios

##### AgentKitTools-TextFile-ReadTool-ToolName: Tool Name

**Test**: `TextFileReadTool_ToolName_Constant_IsTheFamilyQualifiedName`

**Test**: `TextFileReadTool_Create_ConstructedTool_CarriesTheToolNameAndADescription`

The listed tests prove the published tool name is the family-qualified name the pack claims; the
constructed tool carries the published name and a non-empty description.

##### AgentKitTools-TextFile-ReadTool-GuardedConstruction: Guarded Construction

**Test**: `TextFileReadTool_Create_NullPolicy_ThrowsArgumentNullException`

**Test**: `TextFileReadTool_Read_PermittedFile_ResultIsPlainTextNotJsonElement`

The listed tests prove a missing policy is a programming error rather than a denial; the result
reaches the caller as plain text rather than serialized JSON.

##### AgentKitTools-TextFile-ReadTool-RelativePath: Relative Path

**Test**: `TextFileReadTool_Read_BareFileName_ReturnsTheFileContents`

The listed tests prove a bare relative name is read from the working directory and the header echoes
it.

##### AgentKitTools-TextFile-ReadTool-DenyOutsideRoot: Deny Outside Root

**Test**: `TextFileReadTool_Read_PathOutsideTheReadRoot_ReturnsDenial`

The listed test proves a path outside the read grant is refused, disclosing the permitted location,
and without disclosing the file's content.

##### AgentKitTools-TextFile-ReadTool-RangedPaging: Ranged Paging

**Test**: `TextFileReadTool_Read_RangedWindow_ReturnsOnlyThoseLines`

**Test**: `TextFileReadTool_Read_LineCountPastEndOfFile_ClampsToTheTotal`

The listed tests prove a ranged read returns only the requested window, with a header naming it and
the file's true total; a lineCount that runs past the end of the file is clamped to the true total.

##### AgentKitTools-TextFile-ReadTool-LineNumbered: Line Numbered

**Test**: `TextFileReadTool_Read_PermittedFile_ReturnsNumberedContentWithHeader`

**Test**: `TextFileReadTool_RenderListing_WindowPastIntMaxValue_NumbersWithoutOverflow`

The listed tests prove a whole-file read carries the range header and the numbered content; a window
starting at the largest `startLine` and running past it is numbered without overflow, checked on the
renderer directly because a file that long cannot be built in a test.

##### AgentKitTools-TextFile-ReadTool-PastEndOfFile: Past End Of File

**Test**: `TextFileReadTool_Read_StartLinePastEndOfFile_ReturnsEmptyWindowNamingTotal`

**Test**: `TextFileReadTool_Read_EmptyFile_ReturnsZeroLineHeaderNotDenial`

The listed tests prove a start line past the end of the file is an honest empty window naming the
true total, not a refusal; an empty file reads as an honest empty window rather than a refusal.

##### AgentKitTools-TextFile-ReadTool-MissingOrDirectory: Missing Or Directory

**Test**: `TextFileReadTool_Read_MissingFile_ReturnsDenialNamingNoTool`

**Test**: `TextFileReadTool_Read_DirectoryPath_ReturnsDenialNamingNoTool`

The listed tests prove a missing file is refused with a plain fact that names no other tool; a
directory is refused the same way.

##### AgentKitTools-TextFile-ReadTool-MalformedRequest: Malformed Request

**Test**: `TextFileReadTool_Read_MissingPathArgument_ReturnsDenialWithoutThrowing`

**Test**: `TextFileReadTool_Read_InvalidStartLine_ReturnsDenialWithoutThrowing`

The listed tests prove a missing path argument is a refusal, not a framework error; an invalid
paging argument is a refusal, not an exception.

##### AgentKitTools-TextFile-ReadTool-BinaryRefused: Binary Refused

**Test**: `TextFileReadTool_Read_BinaryImageFile_ReturnsDenialRedirectingToImageRead`

**Test**: `TextFileReadTool_Read_BinaryNonImageFile_ReturnsDenialWithoutRedirect`

**Test**: `TextFileReadTool_Read_Utf16BomTextFile_ReturnsTheFileContents`

The listed tests prove a binary image is refused as unsupported media and redirected to the image
tool; a non-image binary file is refused without a redirect; a byte-order-marked UTF-16 file still
reads as text, despite its NUL bytes.

##### AgentKitTools-TextFile-ReadTool-ReadCeiling: Read Ceiling

**Test**: `TextFileReadTool_Read_RangedWindowInLargeFile_ReturnsThatWindowNotADenial`

**Test**: `TextFileReadTool_Read_RangedWindowNearEndOfLargeFile_ReturnsTailWindow`

**Test**: `TextFileReadTool_Read_UnrangedLargeFile_ReturnsDenialNamingRecourseAndTotal`

**Test**: `TextFileReadTool_Read_LineLargerThanTheReadCeiling_ReturnsDenialNamingRecourse`

The listed tests prove a file larger than the read ceiling is paged when a window is requested,
retrieving a specific mid-file line and a tail window rather than a denial; an unranged read of such a
file is refused with a message that names the file's total line count and the paging arguments; and a
single line larger than the read ceiling is likewise refused with recourse rather than truncated.

##### AgentKitTools-TextFile-ReadTool-ResultCeiling: Result Ceiling

**Test**: `TextFileReadTool_Read_TextBeyondTheResultCeiling_ReturnsDenialRatherThanTruncated`

The listed tests prove a window beyond the result ceiling is refused rather than truncated.

##### AgentKitTools-TextFile-ReadTool-LinkConfinement: Link Confinement

**Test**: `TextFileReadTool_Read_PlainPath_ReadsAtEveryLevel`

**Test**: `TextFileReadTool_Read_FolderLinkOutsideTheGrant_IsRefusedAtLevels3And2`

**Test**: `TextFileReadTool_Read_FolderLinkOutsideTheGrant_IsFollowedAtLevel1`

**Test**: `TextFileReadTool_Read_FolderLinkToAGrantedLocation_IsRefusedAtLevel3`

**Test**: `TextFileReadTool_Read_FolderLinkToAGrantedLocation_IsFollowedAtLevel2`

**Test**: `TextFileReadTool_Read_FileSymbolicLink_IsRefusedAtLevel3`

**Test**: `TextFileReadTool_Read_HardLinkedFile_IsRefusedByDefaultAtLevels2And3`

**Test**: `TextFileReadTool_Read_HardLinkedFile_IsReadWhenHardLinksAreAllowed`

**Test**: `TextFileReadTool_Read_LinkToADeniedRealName_IsRefusedAtLevel2`

The listed tests prove the tool leaves the decision about a link to the file system and the policy's security level. A
plain file is read at all three levels; a link inside the grant to an unmentioned location is refused at levels 3 and 2
with the level's remedy and is followed at level 1; a link to another granted location is refused at level 3 and
followed at level 2; a file symbolic link is refused at level 3; a hard-linked file is refused at levels 2 and 3 unless
the policy allows hard links; and a link to a folder whose real name another grant protects is refused, so a deny
pattern applies to the file actually opened. No refusal discloses the outside content or a host path.
