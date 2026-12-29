## TextFile Subsystem Verification Design

This document describes the subsystem-level verification strategy for the TextFile tool family.

### Verification Approach

The subsystem is verified through integration tests that exercise the family the way an application
does: composed through the AgentKitCore `ToolPackBuilder` under one access policy, then invoked
through the published tool list by name and argument dictionary, exactly as an agent runtime invokes
it. Nothing is mocked. The access policy and file system are real, because the properties under
verification belong to the real host boundary.

The scenarios here assert what belongs to the family as a whole: eight content tools under a policy
that permits writing, the shared text
buffer helper and `TextFilePack`. They verify that search, read, create, write, replace, cut-lines,
copy-lines and paste-lines use one policy and the same workspace names. The algorithm of any single
tool is verified in that unit's own document.

The boundary the subsystem is exercised at is deliberately the composed tool list rather than the
units' internal factories, because that list is what an application actually attaches. A tool that
could not be reached that way would not be reachable by an agent either.

Link confinement is the one property of the family that is decided by the file system and the policy's security level
rather than by the text of a path. The family-level scenarios run every read through the composed list under
real policies; the confinement of a link, a hard link and a protected real name is verified for each read tool under
all three levels in *TextFileReadTool Unit Verification Design*, *TextFileSearchTool Unit Verification Design* and
*TextFileCopyLinesTool Unit Verification Design*, with the shared unit scenarios in *PathAccess Unit Verification
Design*. The editing tools (write, create, replace, cut-lines and paste-lines) are still decided lexically.

Subsystem tests reside in `TextFile/TextFileTests.cs` within the
`DemaConsulting.AgentKit.Tools.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **Dependencies**: No external services, databases, or network access required
- **File system**: Each scenario creates and deletes its own temporary directory tree when files are
  needed
- **Isolation**: Each test constructs its own policy, composition and temporary state; no state is
  shared

### Acceptance Criteria

A subsystem test run passes when all 8 requirement scenarios below, covering 16 listed test method
entries, pass without error or exception beyond those explicitly asserted. A missing tool, a wrong
family prefix, an ignored policy decision, a containment escape, a thrown refusal, incorrect relative-path
behavior, unsafe mutation, or a ceiling violation returned as truncated content constitutes a
failure.

### Test Scenarios

#### AgentKitTools-TextFile-FamilyComposition: Family Composition

**Test**: `TextFile_Family_ComposedThroughBuilder_PublishesTheEightContentTools`

**Test**: `TextFile_Family_HostDeclaringNoCapability_StillReceivesTheFamily`

The listed tests prove a composition attaching the family publishes the eight content tools in order
under a policy that permits writing;
a host declaring no capability still receives the family.

#### AgentKitTools-TextFile-WriteToolsRequireAWriteGrant: Only What the Policy Can Permit Is Offered

**Test**: `TextFile_Family_ComposedThroughBuilder_PublishesTheEightContentTools`

The listed test proves at family level that a composition governed by a write-permitting policy
receives all eight content tools, which is the half of the rule that guards against a filter
suppressing unconditionally. The complementary half — that a policy permitting no writing anywhere
receives only search, read and copy-lines — is verified against the pack in *TextFilePack Unit
Verification Design*, and across all seven families in *AgentKitTools System Verification Design*.

#### AgentKitTools-TextFile-GuardedConstruction: Guarded Construction

**Test**: `TextFile_Family_EveryTool_CarriesAValidatedNameAndDescription`

**Test**: `TextFile_Family_ToolResult_ReachesTheCallerUnserialized`

The listed tests prove every tool in the family carries a valid name and a description; a family
tool's result reaches the caller in the form the tool returned it.

#### AgentKitTools-TextFile-PolicyGoverned: Policy Governed

**Test**: `TextFile_Family_ReadWideWriteNarrow_PermitsTheReadAndRefusesTheEdit`

**Test**: `TextFile_Family_PathOutsideRoot_IsRefusedByEveryTool`

The listed tests prove a read-wide, write-narrow policy permits the read and refuses the edit of one
path; a path outside the permitted location is refused by every editing tool, and a file the grant's
deny pattern refuses — placed inside the searched location, so the enumeration genuinely reaches it —
is never surfaced by search.

#### AgentKitTools-TextFile-NavigationAndPaging: Navigation And Paging

**Test**: `TextFile_Family_SearchReadEditLoop_WorksByRelativeNames`

The listed tests prove the search-read-edit loop works end to end by the bare relative names a model
sends, sharing one workspace across all eight tools.

#### AgentKitTools-TextFile-ContentEditing: Content Editing

**Test**: `TextFile_Family_SearchReadEditLoop_WorksByRelativeNames`

**Test**: `TextFile_Family_LargeBlockDuplication_CopiesCreatesAndPastes`

**Test**: `TextFile_Family_WriteThenPaste_RestoresTheOverwrittenContent`

The listed tests prove the search-read-edit loop works end to end by the bare relative names a model
sends, sharing one workspace across all eight tools; the large-block duplication scenario copies
a few hundred lines, creates a new file, pastes the block into it and confirms it, leaving the source
byte-identical; and the write-then-paste scenario overwrites a file through the composed tools, then
reproduces what the write displaced — carriage returns, blank line and trailing newline included —
by pasting the `overwritten` slot into a fresh file, so the family's recoverability invariant is
shown to survive a wholesale overwrite.

#### AgentKitTools-TextFile-DenialsAreResults: Denials Are Results

**Test**: `TextFile_Family_DeniedRequest_ReturnsAResultWithoutThrowing`

The listed tests prove a refused request returns a result rather than throwing.

#### AgentKitTools-TextFile-ObservesPolicyLimits: Observes Policy Limits

**Test**: `TextFileSearchTool_Search_ResultBeyondTheResultCeiling_ReturnsDenialNamingTheCeiling`

**Test**: `TextFileReadTool_Read_LineLargerThanTheReadCeiling_ReturnsDenialNamingRecourse`

**Test**: `TextFileReadTool_Read_UnrangedLargeFile_ReturnsDenialNamingRecourseAndTotal`

**Test**: `TextFileReadTool_Read_TextBeyondTheResultCeiling_ReturnsDenialRatherThanTruncated`

Each listed test drives a configured ceiling to overrun and asserts the refusal, so each would fail
were its ceiling check removed. The first assembles a search listing far larger than a 32-character
result ceiling and asserts a `ResourceTooLarge` denial naming that ceiling, with no match returned in
its place. The second reads a single line longer than a 16-byte read ceiling and asserts a
`ResourceTooLarge` denial that names the ceiling and the `startLine`/`lineCount` recourse, and that
none of the line's content is returned. The third reads an unranged file larger than a 64-byte read
ceiling and asserts the same denial additionally names the file's true total line count, with no file
content returned. The fourth reads a window past a 32-character result ceiling and asserts a
`ResourceTooLarge` denial rather than truncated text — the read ceiling and the result ceiling are
separate bounds and both refuse.

These are unit-level tests reached from the subsystem requirement deliberately: the ceilings are
enforced in the individual tools, so this is where a ceiling overrun can actually be provoked. The
family-level composition properties are covered by the scenarios above.
