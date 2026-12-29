## FileScope Verification

This document provides the verification evidence for the `FileScope` OTS software item.

### Required Functionality

`FileScope` is the file-access library through which every file a read tool opens is confined, and through which the
Copilot sign-in recognizes AgentKit's own data directory. It must open a file for reading only when it lies under one of
the roots a scope was created with, judging the file it actually opened rather than the path it was given, and refuse a
file outside every root, a directory and a missing file each as a decision stating why; treat a link inside a root
according to the link mode of the scope (refuse every link when blocking, follow a link only to a location under another
root when keeping within, follow every link when following) and never enter a linked folder when listing; refuse a file
with more than one hard link unless the scope allows it, and list such a file as an ordinary one; provide a scope that
follows links, has no roots and is read-only; report whether two existing paths name the same file or folder by file
identity however each is spelled, and the real location of a path; and resolve the files a document references under
the same roots and link mode as a direct open, as a resolver a rendering library can call, reporting a refusal as a
decision rather than an exception.

### Verification Approach

Like the other runtime library dependencies, this OTS item has no self-validation command. Per `software-items.md`, an
OTS library is verified through integration tests proving the required functionality works, so the evidence is
AgentKit's own tests: each exercises the library through the code that consumes it (`PathAccess`, which every read tool
and the image and diagram tools open, and the Copilot sign-in), against a real scratch directory tree with
**real links**
that the test creates itself, so that the expected answer is known independently of the library.

The scenarios are chosen so that each observes something only the required capability could produce. A link fixture is
created before the policy is built, so AgentKit's own lexical check passes on the path as written and only the library
can refuse it: a refusal of a link to an outside folder is therefore evidence the file system's answer was used, not a
comparison of text. A hard link has no path that points outside a root, so only the library's link count can refuse it.
A folder spelled through a link, with a trailing separator or in a different case is recognized as the data directory
only by file identity.

Links are created through `test/Shared/LinkFixture.cs`: a junction on Windows (which needs no privilege) and a symbolic
link elsewhere for a folder, a file symbolic link and a hard link. A link kind the machine cannot create skips the test
with a reason unless `FILESCOPE_REQUIRE_LINKS=1`, which the CI build sets for every operating system in its matrix, in
which case the test fails instead; so a skipped control is never counted as evidence in the pipeline that builds the
trace matrix. The scenario for a differently cased name is evidence on Windows only and is linked to its requirement
with
a `windows@` filter; on a file system that is case-sensitive a differently cased folder is another folder.

**What has no test, stated honestly.** A network share, a FAT or exFAT file system and a file system not known to be
local, which the library refuses unless the host opts in, cannot be created on the build machines. AgentKit exercises
its handling of that refusal only through an injected scope-factory seam (see *PathAccess Unit Verification Design*),
which proves AgentKit's wording and the opt-in, not the library's detection of such a volume. That detection, and the
reduced-guarantee marker a read from such a volume carries, rest on the library's own validation and on review.

These tests run on Windows, Linux and macOS with the platform filter only where stated, so a single-operating-system run
satisfies them except for the filtered scenario.

### Test Scenarios

#### PathAccess_TryOpenRead_PlainPath_IsReadAtEveryLevel

**Scenario**: A plain file in the granted folder is opened by a relative name under a scope that blocks links, one that
keeps within the roots and one that follows links.

**Expected**: The file opens at every level, with its real length and content, so the confinement does not refuse what
it should read.

**Requirement coverage**: `AgentKit-OTS-FileScope-ContainedRead`.

#### PathAccess_TryOpenRead_PathOutsideEveryGrant_IsRefusedWithTheDenialMap

**Scenario**: An absolute path to a file in an ungranted folder is opened.

**Expected**: A refusal as a denial; the file is not opened. The refusal is produced by AgentKit's policy before the
library is asked, so this scenario also pins that the library is never the only line for a path outside every root.

**Requirement coverage**: `AgentKit-OTS-FileScope-ContainedRead`.

#### PathAccess_TryOpenRead_DirectoryAndMissingFile_AreReportedByKind

**Scenario**: A directory and a name that does not exist are opened beneath a granted folder.

**Expected**: The directory is reported as not a file and the missing name as not found, each as a decision the tool
turns into its own text, with no exception.

**Requirement coverage**: `AgentKit-OTS-FileScope-ContainedRead`.

#### PathAccess_TryOpenRead_FolderLinkOutsideTheGrant_IsRefusedAtLevels3And2

**Scenario**: A real link inside the granted folder points to a folder outside every root; a file is opened through it
when the scope blocks links and when it keeps within the roots.

**Expected**: Both are refused as a link and as a location outside every root respectively, although the path as
written lies inside the granted folder, and no outside content or host path is disclosed.

**Requirement coverage**: `AgentKit-OTS-FileScope-LinkModes`.

#### PathAccess_TryOpenRead_FolderLinkOutsideTheGrant_IsFollowedAtLevel1

**Scenario**: The same link is opened through a scope that follows links and has no roots.

**Expected**: The file opens and its content is read.

**Requirement coverage**: `AgentKit-OTS-FileScope-LinkModes`, `AgentKit-OTS-FileScope-UnrestrictedRead`.

#### PathAccess_TryOpenRead_FolderLinkToAnotherGrant_IsRefusedAtLevel3AndFollowedAtLevel2

**Scenario**: A real link in one root points to a folder that is another root; a file is opened through it when the
scope blocks links and when it keeps within the roots.

**Expected**: Refused when blocking; followed when keeping within, and the path is reported as written, not as the
target.

**Requirement coverage**: `AgentKit-OTS-FileScope-LinkModes`.

#### PathAccess_TryOpenRead_FileSymbolicLink_IsRefusedAtLevel3

**Scenario**: A real symbolic link to a file inside the granted folder is opened through a scope that blocks links.

**Expected**: Refused as a link. The scenario is skipped where the machine cannot create a file symbolic link and
`FILESCOPE_REQUIRE_LINKS` is not set.

**Requirement coverage**: `AgentKit-OTS-FileScope-LinkModes`.

#### PathAccess_EnumerateFiles_FolderLink_IsNeverEntered

**Scenario**: A folder holds a plain file and a link to an ungranted folder holding another file; the folder is listed
at each of the three levels.

**Expected**: Only the plain file is listed at every level, so a listing never names a file outside the roots, even when
links are followed.

**Requirement coverage**: `AgentKit-OTS-FileScope-LinkModes`.

#### PathAccess_EnumerateFiles_FileLink_IsListedOnlyWhereTheLevelFollowsIt

**Scenario**: A real symbolic link to a file beside the file is listed at each of the three levels.

**Expected**: Blocking lists only the original; keeping within and following list the link as well.

**Requirement coverage**: `AgentKit-OTS-FileScope-LinkModes`.

#### PathAccess_TryOpenRead_HardLinkedFile_IsRefusedUnlessAllowed

**Scenario**: A real hard link gives a file in the granted folder a second name; it is opened under a scope that blocks
links, one that keeps within the roots, one that allows hard links and one that follows links.

**Expected**: Refused as having more than one hard link when blocking and when keeping within; read when hard links are
allowed and when following.

**Requirement coverage**: `AgentKit-OTS-FileScope-HardLinks`.

#### PathAccess_EnumerateFiles_HardLinkedFile_IsListedAtEveryLevel

**Scenario**: The same two names are listed at each of the three levels.

**Expected**: Both names are listed at every level; the refusal belongs to the read, not the listing.

**Requirement coverage**: `AgentKit-OTS-FileScope-HardLinks`.

#### PathAccess_Open_UnrestrictedPolicy_IsAFollowingReadOnlyScopeWithoutRoots

**Scenario**: An access is opened for a level-1 policy with read-write access, with a scope factory that records the
options the scope is created with.

**Expected**: The scope is created following links, read-only and with no roots, whatever the access level of the
policy.

**Requirement coverage**: `AgentKit-OTS-FileScope-UnrestrictedRead`.

#### CopilotSignIn_LookUpCopilotCliAccount_LinkToDataDirectoryAsHome_IsNotRead

**Scenario**: `COPILOT_HOME` is a real link to AgentKit's data directory, which holds a valid configuration.

**Expected**: The home is recognized as the data directory, no account is read, and the finding names the home as the
host wrote it.

**Requirement coverage**: `AgentKit-OTS-FileScope-Identity`.

#### CopilotSignIn_LookUpCopilotCliAccount_DataDirectoryWithTrailingSeparatorAsHome_IsNotRead

**Scenario**: `COPILOT_HOME` is the data directory spelled with a trailing separator.

**Expected**: Recognized as the data directory; no account is read.

**Requirement coverage**: `AgentKit-OTS-FileScope-Identity`.

#### CopilotSignIn_LookUpCopilotCliAccount_DifferentlyCasedDataDirectoryAsHome_IsNotRead

**Scenario**: `COPILOT_HOME` is the data directory spelled in a different case, on a platform whose path identity
ignores case.

**Expected**: Recognized as the data directory; no account is read. The scenario is skipped where path identity is
case-sensitive, and its requirement link carries a `windows@` filter.

**Requirement coverage**: `AgentKit-OTS-FileScope-Identity`.

#### CopilotSignIn_LookUpCopilotCliAccount_UnrelatedFolderAsHome_IsRead

**Scenario**: `COPILOT_HOME` is a sibling folder whose name begins with the data directory's, holding an account.

**Expected**: Not the data directory; its account is read. Pins that identity is exact, not a name prefix.

**Requirement coverage**: `AgentKit-OTS-FileScope-Identity`.

#### CopilotSignIn_LookUpCopilotCliAccount_LinkToOtherFolderAsHome_ReadsTheAccount

**Scenario**: `COPILOT_HOME` is a real link to a different folder holding a valid configuration.

**Expected**: The link is followed and the account is read, so an unrelated folder reached through a link is not
mistaken for the data directory.

**Requirement coverage**: `AgentKit-OTS-FileScope-Identity`.

#### CopilotSignIn_LookUpCopilotCliAccount_MissingHomeThroughLinkToMissingDataDirectory_IsNotRead

**Scenario**: Neither `COPILOT_HOME` nor the data directory exists, and the home is spelled through a real link to their
common parent.

**Expected**: The two resolve to one location and the home is recognized as the data directory, the real location of a
path that does not yet exist being the one it would occupy.

**Requirement coverage**: `AgentKit-OTS-FileScope-Identity`.

#### PathAccess_Resources_ReferencesAreHeldToTheGrants

**Scenario**: A document in a folder under the first root references a file beside it, a file under a second root by
climbing above its folder, and a file in an ungranted folder.

**Expected**: The first two open through the resolver; the third is refused as a decision stating the location is
outside
every permitted location, with no host path.

**Requirement coverage**: `AgentKit-OTS-FileScope-ResolverReferences`.

#### PathAccess_Resources_ReferenceThroughALink_FollowsTheLevel

**Scenario**: A reference to a file through a real link from one root to another is resolved when the scope blocks links
and when it keeps within the roots.

**Expected**: Refused when blocking, with the remedy and no host path; resolved when keeping within.

**Requirement coverage**: `AgentKit-OTS-FileScope-ResolverReferences`.

#### ReferenceConfinement_Render_AboveTheDocumentFolderUnderAnotherGrant_IsDrawn

**Scenario**: A document of each format that reads a referenced file (an SVG picture, a PlantUML include, a Vega-Lite
data file, an OpenSCAD include), as a file and as inline source, climbs out of its folder to a file under another root.

**Expected**: The reference is resolved through the resolver the library calls and the document is drawn.

**Requirement coverage**: `AgentKit-OTS-FileScope-ResolverReferences`.

#### PathAccess_TryOpenRead_ChildRootLinkedOutsideTheParent_IsRefused

**Scenario**: A link inside the first root leads to an ungranted folder holding a file, and is used as the root of a
policy narrowed from a policy over the first root, at levels 3 and 2. The same root on a policy of its own is read for
comparison.

**Expected**: The policy of its own reads the file; the narrowed policy is refused by the parent's scope, with the
parent's level-specific remedy and no host path or content.

**Requirement coverage**: `AgentKit-OTS-FileScope-EntryQuery`.

#### PathAccess_TryOpenRead_ChildAndParent_StricterSideWins

**Scenario**: A level-2 policy over two roots, a link between them, and two narrowed policies: one at level 3 and one
with only the first root.

**Expected**: The parent follows the link; the level-3 child refuses it as a link; the narrower child refuses it as
outside its locations; a plain file is read by all.

**Requirement coverage**: `AgentKit-OTS-FileScope-EntryQuery`.

#### PathAccess_TryOpenRead_PlainPathThroughTheChain_IsRead

**Scenario**: A plain file opened through a parent, a child and a grandchild over one folder, at the level pairs 3/3,
2/2 and 2/3.

**Expected**: Each opens it, so the real path a scope reports for an entry agrees with the one the handle of another
scope reports on every operating system the suite runs on.

**Requirement coverage**: `AgentKit-OTS-FileScope-EntryQuery`.

#### PathRule_Allows_DenyPatternDiffersInCaseOnly_ReturnsFalse

**Scenario**: Patterns `*.pem`, `.git` and `secret` against paths whose matching name differs in case.

**Expected**: Refused on every operating system, including one with a case-sensitive file system.

**Requirement coverage**: `AgentKit-OTS-FileScope-GlobPatterns`.

#### PathRule_Allows_DenyPatternIsAGlob_MatchesWholeNames

**Scenario**: Patterns using a character set, a single-character wildcard and a star against dot names and whole names.

**Expected**: Denied exactly when the glob matches a whole name.

**Requirement coverage**: `AgentKit-OTS-FileScope-GlobPatterns`.

#### PathRule_ReadOnly_InvalidGlobPattern_ThrowsArgumentException

**Scenario**: A pattern with an unterminated character class.

**Expected**: The library refuses it and AgentKit reports it as an `ArgumentException` when the rule is created.

**Requirement coverage**: `AgentKit-OTS-FileScope-GlobPatterns`.

### Requirements Coverage

- **`AgentKit-OTS-FileScope-ContainedRead`**:
  PathAccess_TryOpenRead_PlainPath_IsReadAtEveryLevel,
  PathAccess_TryOpenRead_PathOutsideEveryGrant_IsRefusedWithTheDenialMap,
  PathAccess_TryOpenRead_DirectoryAndMissingFile_AreReportedByKind
- **`AgentKit-OTS-FileScope-LinkModes`**:
  PathAccess_TryOpenRead_FolderLinkOutsideTheGrant_IsRefusedAtLevels3And2,
  PathAccess_TryOpenRead_FolderLinkOutsideTheGrant_IsFollowedAtLevel1,
  PathAccess_TryOpenRead_FolderLinkToAnotherGrant_IsRefusedAtLevel3AndFollowedAtLevel2,
  PathAccess_TryOpenRead_FileSymbolicLink_IsRefusedAtLevel3,
  PathAccess_EnumerateFiles_FolderLink_IsNeverEntered,
  PathAccess_EnumerateFiles_FileLink_IsListedOnlyWhereTheLevelFollowsIt
- **`AgentKit-OTS-FileScope-HardLinks`**:
  PathAccess_TryOpenRead_HardLinkedFile_IsRefusedUnlessAllowed,
  PathAccess_EnumerateFiles_HardLinkedFile_IsListedAtEveryLevel
- **`AgentKit-OTS-FileScope-UnrestrictedRead`**:
  PathAccess_Open_UnrestrictedPolicy_IsAFollowingReadOnlyScopeWithoutRoots,
  PathAccess_TryOpenRead_FolderLinkOutsideTheGrant_IsFollowedAtLevel1
- **`AgentKit-OTS-FileScope-Identity`**:
  CopilotSignIn_LookUpCopilotCliAccount_LinkToDataDirectoryAsHome_IsNotRead,
  CopilotSignIn_LookUpCopilotCliAccount_DataDirectoryWithTrailingSeparatorAsHome_IsNotRead,
  CopilotSignIn_LookUpCopilotCliAccount_DifferentlyCasedDataDirectoryAsHome_IsNotRead,
  CopilotSignIn_LookUpCopilotCliAccount_UnrelatedFolderAsHome_IsRead,
  CopilotSignIn_LookUpCopilotCliAccount_LinkToOtherFolderAsHome_ReadsTheAccount,
  CopilotSignIn_LookUpCopilotCliAccount_MissingHomeThroughLinkToMissingDataDirectory_IsNotRead
- **`AgentKit-OTS-FileScope-ResolverReferences`**:
  PathAccess_Resources_ReferencesAreHeldToTheGrants,
  PathAccess_Resources_ReferenceThroughALink_FollowsTheLevel,
  ReferenceConfinement_Render_AboveTheDocumentFolderUnderAnotherGrant_IsDrawn
- **`AgentKit-OTS-FileScope-EntryQuery`**:
  PathAccess_TryOpenRead_ChildRootLinkedOutsideTheParent_IsRefused,
  PathAccess_TryOpenRead_ChildAndParent_StricterSideWins,
  PathAccess_TryOpenRead_PlainPathThroughTheChain_IsRead
- **`AgentKit-OTS-FileScope-GlobPatterns`**:
  PathRule_Allows_DenyPatternDiffersInCaseOnly_ReturnsFalse,
  PathRule_Allows_DenyPatternIsAGlob_MatchesWholeNames,
  PathRule_ReadOnly_InvalidGlobPattern_ThrowsArgumentException
