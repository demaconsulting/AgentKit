### TextFileSearchTool Unit Verification Design

This document describes the unit-level verification strategy for the `TextFileSearchTool` class.

#### Verification Approach

Nothing is mocked or stubbed. Each scenario uses real `PathPolicy` access, enumeration and real files; grep
output, search options, binary skips and refused candidates are checked through `InvokeAsync`. This keeps
verification at the same boundary the runtime or composing application uses, rather than proving a
substitute behaves consistently with itself.

Returned results and file system state are both checked where the unit mutates or reads files. A
successful response must correspond to the real state change or read, and a refusal must leave the
protected state unchanged.

The search has two ways to reach a file, and the link scenarios verify both under all three security levels. A
**named** path is opened through the per-call `PathAccess`, so a link to an outside location, a link to another granted
location, a file symbolic link, a hard-linked file and a link whose real name a deny pattern protects are each refused
or followed exactly as the level says, with the level's remedy and no host path in a refusal. A **directory** search
walks `PathAccess.EnumerateFiles` and opens each candidate through the same access, so it never enters a link, and a
file the level refuses (a file symbolic link at level 3, a hard-linked file by default, a file behind a protected real
name) is skipped silently, never named in the result and never searched. The real links are created before the policy
is built, so only the file system can refuse them.

Unit tests reside in `TextFile/TextFileSearchToolTests.cs` and, for the link scenarios,
`TextFile/TextFileSearchToolLinkTests.cs` within the `DemaConsulting.AgentKit.Tools.Tests` project, using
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

A unit test run passes when all 15 requirement scenarios below, covering 36 listed test method
entries, pass without error or exception beyond those explicitly asserted. A missing name or
description, accepted null construction input, wrong capability or tool order, ignored policy
decision, leaked path, unsafe file mutation, malformed request thrown as a framework error, or
returned content that violates a configured ceiling constitutes a failure. A link entered by a directory
search, a refused file named or searched, a link followed that the security level forbids, a refusal without the
level's remedy, or a refusal that discloses outside content or a host path likewise constitutes a failure.

#### Test Scenarios

##### AgentKitTools-TextFile-SearchTool-ToolName: Tool Name

**Test**: `TextFileSearchTool_ToolName_Constant_IsTheFamilyQualifiedName`

The listed tests prove the published tool name is the family-qualified name the pack claims.

##### AgentKitTools-TextFile-SearchTool-GuardedConstruction: Guarded Construction

**Test**: `TextFileSearchTool_Create_NullPolicy_ThrowsArgumentNullException`

The listed tests prove a missing policy is a programming error rather than a denial.

##### AgentKitTools-TextFile-SearchTool-PolicyFiltered: Policy Filtered

**Test**: `TextFileSearchTool_Search_FileThePolicyRefuses_IsNeverSurfaced`

**Test**: `TextFileSearchTool_Search_BinaryFile_IsSkipped`

The listed tests prove a file the policy would refuse is never surfaced by
a search — not its content, not its path, not its existence; a binary file is skipped rather than
searched or disclosed.

##### AgentKitTools-TextFile-SearchTool-Scoped: Scoped

**Test**: `TextFileSearchTool_Search_FilePattern_RestrictsToMatchingFiles`

**Test**: `TextFileSearchTool_Search_DirectoryOutsideGrants_ReturnsDenial`

**Test**: `TextFileSearchTool_Search_PathNamesAFileOutsideGrants_ReturnsDenial`

**Test**: `TextFileSearchTool_Search_PathNamesAFileMatchingDenyPattern_ReturnsDenial`

The listed tests prove a file glob restricts the search to matching files; a directory outside the
grants is refused rather than searched silently; and a named file outside the grants, or one the
grant's deny pattern refuses, is refused with its content never surfaced.

##### AgentKitTools-TextFile-SearchTool-FilePathSearchesThatFile: A Named File Is Searched

**Test**: `TextFileSearchTool_Search_PathNamesAFile_SearchesThatFile`

**Test**: `TextFileSearchTool_Search_PathNamesAFile_ReportsPathInCallerDialect`

**Test**: `TextFileSearchTool_Search_PathNamesAFileWithNonMatchingFilePattern_ReturnsDenial`

**Test**: `TextFileSearchTool_Search_PathNamesAFileWithMatchingFilePattern_SearchesIt`

**Test**: `TextFileSearchTool_Search_PathNamesABinaryFile_ReturnsDenial`

**Test**: `TextFileSearchTool_Search_PathNamesAFileWithNoMatch_ReturnsNoMatches`

The listed tests prove a path naming a file searches that file alone — a sibling file holding the
same token is not reported — with the match reported relatively for a relative request and
absolutely for an absolute one. A glob the file does not match is refused as `InvalidRequest`
naming the file and glob as supplied, without the host location; a glob it does match leaves the
search unaffected. A named binary file is refused as `UnsupportedMediaType` rather than answered
`No matches.`, and a named text file without the pattern is answered `No matches.`.

##### AgentKitTools-TextFile-SearchTool-GrepOutput: Grep Output

**Test**: `TextFileSearchTool_Search_Match_ReportsPathLineContent`

The listed tests prove a match is reported grep-style as path:line:content, in the caller's dialect.

##### AgentKitTools-TextFile-SearchTool-ContextLines: Context Lines

**Test**: `TextFileSearchTool_Search_WithContextLines_ShowsSurroundingLines`

The listed tests prove context lines are shown with a dash separator around a colon-separated match.

##### AgentKitTools-TextFile-SearchTool-Matching: Matching

**Test**: `TextFileSearchTool_Search_LiteralByDefault_MatchesMetacharactersAsText`

**Test**: `TextFileSearchTool_Search_RegexMode_MatchesTheExpression`

**Test**: `TextFileSearchTool_Search_IgnoreCase_MatchesRegardlessOfCase`

The listed tests prove the search is literal by default, so a regex metacharacter matches itself; a
regular-expression search matches when literal is false; a case-insensitive search matches
regardless of case.

##### AgentKitTools-TextFile-SearchTool-MaxMatches: Max Matches

**Test**: `TextFileSearchTool_Search_MaxMatches_CapsTheReportedMatches`

The listed tests prove maxMatches caps the number of reported matches.

##### AgentKitTools-TextFile-SearchTool-EmptyResult: Empty Result

**Test**: `TextFileSearchTool_Search_NoMatch_ReturnsNoMatchesNotADenial`

**Test**: `TextFileSearchTool_Search_EmptyDirectory_ReturnsNoMatches`

The listed tests prove a search that matches nothing is a fact, not a refusal; a search over an
empty directory returns no matches without a refusal.

##### AgentKitTools-TextFile-SearchTool-InvalidRegex: Invalid Regex

**Test**: `TextFileSearchTool_Search_InvalidRegex_ReturnsDenialWithoutThrowing`

The listed tests prove an invalid regular expression is a returned refusal, not a thrown error.

##### AgentKitTools-TextFile-SearchTool-LargeFileSearchable: Large File Searchable

**Test**: `TextFileSearchTool_Search_MatchInsideLargeFile_IsReported`

The listed tests prove a match inside a file larger than the read ceiling is reported rather than the
file being silently skipped for size.

##### AgentKitTools-TextFile-SearchTool-BoundedResult: Bounded Result

**Test**: `TextFileSearchTool_Search_ResultBeyondTheResultCeiling_ReturnsDenialNamingTheCeiling`

The listed tests prove an assembled result larger than the policy's result ceiling is refused as
`ResourceTooLarge` with the ceiling named, and that no match is returned in its place, when the
composition does not retain large outputs.

##### AgentKitTools-TextFile-SearchTool-OversizedResultRetainable: Oversized Result Retainable

**Test**: `TextFileSearchTool_Search_ResultBeyondTheResultCeilingWithRetention_IsRetainedForPaging`

The listed tests prove that, composed with retention of large outputs at the 1,000-character
retention minimum, an oversized result of three hundred matches is answered with a preview naming
`output-1`, and that the last match is read back intact through `tool_output_read`.

##### AgentKitTools-TextFile-SearchTool-LinkConfinement: Link Confinement

**Test**: `TextFileSearchTool_Search_PlainPath_FindsTheMatchAtEveryLevel`

**Test**: `TextFileSearchTool_Search_DirectoryHoldingAnOutsideLink_NeverEntersTheLink`

**Test**: `TextFileSearchTool_Search_PathNamesAnOutsideLink_IsRefusedAtLevels3And2`

**Test**: `TextFileSearchTool_Search_PathNamesAnOutsideLink_IsFollowedAtLevel1`

**Test**: `TextFileSearchTool_Search_PathNamesALinkToAGrantedLocation_IsRefusedAtLevel3`

**Test**: `TextFileSearchTool_Search_PathNamesALinkToAGrantedLocation_IsFollowedAtLevel2`

**Test**: `TextFileSearchTool_Search_FileSymbolicLink_IsRefusedWhenNamedAndSkippedWhenEnumeratedAtLevel3`

**Test**: `TextFileSearchTool_Search_HardLinkedFile_IsSkippedWhenEnumeratedAndRefusedWhenNamedByDefault`

**Test**: `TextFileSearchTool_Search_HardLinkedFile_IsSearchedWhenHardLinksAreAllowed`

**Test**: `TextFileSearchTool_Search_LinkToADeniedRealName_IsNotSearchedAtLevel2`

The listed tests prove the search never leaves the grants through a link. A plain path is searched at every level; a
directory holding a link to an outside location is searched without entering the link at every level, naming neither
the outside file nor its content; a named link to an outside location is refused at levels 3 and 2 with the remedy and
followed at level 1; a named link to another granted location is refused at level 3 and followed at level 2 with its
matches reported under the path as written; a file symbolic link is refused when named and silently skipped when the
directory is searched; a hard-linked file is skipped by a directory search and refused when named unless the policy
allows hard links; and a link to a folder whose real name a deny pattern protects never surfaces a protected file.
