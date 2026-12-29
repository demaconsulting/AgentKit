### ImageViewTool Unit Verification Design

This document describes the unit-level verification strategy for the `ImageViewTool` class.

#### Verification Approach

Every scenario invokes the constructed tool exactly as a runtime would — through
`AIFunction.InvokeAsync` with named arguments — over real files in a temporary tree, drawn by the
real rendering library, because what the tool promises is what a model receives: a picture, a
report it can act on, or a denial. The picture is asserted as image content rather than serialized
JSON, decoded, and its corner checked for opacity.

Unit tests reside in `Image/ImageViewToolTests.cs` within the
`DemaConsulting.AgentKit.Tools.Visual.Tests` project, using `TempDirectoryFixture.cs`,
`Image/ImageTestImages.cs` and `Rendering/RenderSamples.cs`.

The file is opened through a per-call `PathAccess`, and the same access, rooted at the file's own folder, is handed to
the rendering library as its resolver for the files the document references (an SVG picture, a PlantUML include, a
Vega-Lite data file, an OpenSCAD include). The security level therefore decides links for the document and for each
reference alike, and a reference is held to the same grants and the same deny patterns as a read. Two groups of
scenarios cover that. The input file is verified once for all four image tools in `Image/ImageInputLinkTests.cs`
(the `image_view` rows are this unit's evidence). The references are verified by drawing a real document of each format
through the real rendering library in `Rendering/ReferenceConfinementTests.cs`, with the reference pointing somewhere
specific, and asserting whether the referenced file was used: a policy that merely looked right would pass an
inspection of its parts and fail here. Both use `VisualLinkConfinement.cs` and `Shared/LinkFixture.cs`.

#### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **Dependencies**: The CanvasNet Viewer, in process
- **File system**: A temporary tree per test, with a permitted root and a sibling outside it
- **Links**: The link scenarios create a junction (Windows) or a symbolic link (elsewhere), a file symbolic link and a
  hard link through `Shared/LinkFixture.cs`; a link kind the machine cannot create skips the test unless
  `FILESCOPE_REQUIRE_LINKS=1`, which CI sets, in which case it fails
- **Network**: The network-reference scenario starts an HTTP listener on a free loopback port
  (`Rendering/CountingListener.cs`)
- **Isolation**: Each test builds its own tool over a fresh renderer

#### Acceptance Criteria

A unit test run passes when all sixteen scenarios below pass without error or exception beyond
those explicitly asserted. A supported file not returned as an opaque PNG, a wrong page or page
count, a width not applied, a file outside the policy read or distinguished by its existence, a
malformed request not refused with its reason, a ceiling not applied, a broken file not reported
with its location or naming a help topic or a host path, a note missing from the caption, a
reference outside the grant drawn, a link followed that the security level forbids or refused that it permits, a
refusal without the level's remedy or naming a host path, or a network reference fetched each constitute a failure.

#### Test Scenarios

##### AgentKitToolsVisual-Image-ViewTool-ToolName: The Name Is the Family-Qualified Name

**Test**: `ImageViewTool_ToolName_Constant_IsTheFamilyQualifiedName`

The constant is `image_view` and carries the family prefix.

##### AgentKitToolsVisual-Image-ViewTool-GuardedConstruction: The Tool Carries Its Name and a Description

**Test**: `ImageViewTool_Create_ConstructedTool_CarriesTheToolNameAndADescription`

The built tool carries the name and a description, and a null policy or renderer is refused.

##### AgentKitToolsVisual-Image-ViewTool-DrawsEachFormat: Each Supported File Is Returned as a PNG Picture

**Test**: `ImageViewTool_View_SupportedFile_ReturnsAPngPicture`

Run as a theory over an SVG, a Mermaid, PlantUML, Vega-Lite and OpenSCAD source, a PDF, a PPTX
deck, a VSDX drawing and a PNG, each named relative to the workspace: the result is a caption naming
the format followed by
`image/png` content whose corner is opaque.

##### AgentKitToolsVisual-Image-ViewTool-PageSelection: The Second Page Is Drawn and Counted

**Test**: `ImageViewTool_View_SecondPage_CaptionStatesThePageOfTheCount`

Page 2 of a two-page PDF is captioned `Rendered pdf page 2 of 2 as PNG`.

##### AgentKitToolsVisual-Image-ViewTool-PageSelection: A Page Out of Range Is Reported

**Test**: `ImageViewTool_View_PageOutOfRange_IsReported`

Page 3 is reported as `page-out-of-range` naming the two pages; page 0 is refused as
`InvalidRequest`.

##### AgentKitToolsVisual-Image-ViewTool-WidthApplied: A Requested Width Is Applied

**Test**: `ImageViewTool_View_RequestedWidth_IsApplied`

A width of 300 draws a 200 by 100 SVG at 300 by 150; a width of 0 is refused.

##### AgentKitToolsVisual-Image-ViewTool-InputCheckedBeforeRead: A File Outside the Policy Is Refused Before Any Read

**Test**: `ImageViewTool_View_PathOutsideThePolicy_IsRefusedBeforeAnyRead`

An existing and a missing file outside the grant are both refused as `PathNotPermitted`, with texts
identical apart from the name, so the refusal reveals nothing about existence.

##### AgentKitToolsVisual-Image-ViewTool-RefusesMalformedRequests: Malformed Requests Are Refused

**Test**: `ImageViewTool_View_MalformedRequests_AreRefused`

No path and a directory are refused as `InvalidRequest`; a missing file as `TargetNotFound`.

##### AgentKitToolsVisual-Image-ViewTool-RefusesMalformedRequests: An Unsupported Type Is Refused

**Test**: `ImageViewTool_View_UnsupportedType_IsRefused`

A `.docx` is refused as `UnsupportedMediaType`, before any render.

##### AgentKitToolsVisual-Image-ViewTool-ObservesBinaryCeiling: A File Beyond the Ceiling Is Refused

**Test**: `ImageViewTool_View_FileBeyondTheBinaryCeiling_IsRefused`

Under a 64-byte ceiling, an SVG larger than that is refused as `ResourceTooLarge` naming 64 bytes.

##### AgentKitToolsVisual-Image-ViewTool-ObservesBinaryCeiling: A Picture Beyond the Ceiling Is Refused

**Test**: `ImageViewTool_View_PictureBeyondTheBinaryCeiling_IsRefused`

Under a 1,000-byte ceiling, a small SVG fits but its drawing does not, and the picture is refused as
`ResourceTooLarge` naming the rendered picture.

##### AgentKitToolsVisual-Image-ViewTool-ShapedFailure: A Broken File Is Reported With the Offending Line

**Test**: `ImageViewTool_View_BrokenFile_IsReportedWithTheOffendingLine`

A Mermaid file with a malformed arrow is reported as `mermaid-error/mermaid-syntax-error` at line 2,
column 5, quoting the line from the file, naming no help topic and no part of the temporary
directory's absolute path.

##### AgentKitToolsVisual-Image-ViewTool-ShapedFailure: A Reference Outside the Grant Fails the View

**Test**: `ImageViewTool_View_ReferenceOutsideTheGrant_FailsTheView`

An SVG embedding a picture outside the grant is reported as `file-access-denied`.

##### AgentKitToolsVisual-Image-ViewTool-CaptionNotes: The Caption Lists the Render's Notes

**Test**: `ImageViewTool_View_RenderWithNotes_CaptionListsThem`

An OpenSCAD model calling an unknown module is drawn, and the caption carries
`Notes: warning scad-warning`.

##### AgentKitToolsVisual-Image-ViewTool-LinkConfinement: The Input File Is Confined Under Each Level

**Test**: `ImageInput_Open_PlainPath_IsReadAtEveryLevel`

**Test**: `ImageInput_Open_FolderLinkOutsideTheGrant_IsRefusedAtLevels3And2`

**Test**: `ImageInput_Open_FolderLinkOutsideTheGrant_IsFollowedAtLevel1`

**Test**: `ImageInput_Open_FolderLinkToAGrantedLocation_IsRefusedAtLevel3AndFollowedAtLevel2`

**Test**: `ImageInput_Open_FileSymlink_IsRefusedAtLevel3`

**Test**: `ImageInput_Open_HardLinkedFile_IsRefusedUnlessAllowed`

Each is a theory over the four image tools, and the `image_view` rows are this unit's evidence. A plain picture is
viewed at all three levels; a link to an outside location is refused at levels 3 and 2 with the level's remedy and no
host path and followed at level 1; a link to another granted location is refused at level 3 and followed at level 2; a
file symbolic link is refused at level 3; and a hard-linked picture is refused by default and viewed when the policy
allows hard links.

##### AgentKitToolsVisual-Image-ViewTool-ReferencesFollowTheLevel: References Are Held to the Grants and the Level

**Test**: `ReferenceConfinement_Render_ReferenceInsideTheGrant_IsDrawn`

**Test**: `ReferenceConfinement_Render_ReferenceOutsideEveryGrant_IsRefused`

**Test**: `ReferenceConfinement_Render_LinkToOutsideTheGrant_IsRefusedAtLevels3And2AndFollowedAtLevel1`

**Test**: `ReferenceConfinement_Render_LinkToAGrantedLocation_IsRefusedAtLevel3AndFollowedAtLevel2`

**Test**: `ReferenceConfinement_Render_AboveTheDocumentFolderUnderAnotherGrant_IsDrawn`

**Test**: `ReferenceConfinement_Render_DenyPatternInsideTheGrant_IsRefused`

**Test**: `ReferenceConfinement_Render_NetworkReference_IsNeverFetched`

**Test**: `ReferenceConfinement_Render_FileUri_IsJudgedLikeAPath`

**Test**: `ReferenceConfinement_View_DocumentInASubfolder_ResolvesAgainstItsFolder`

Each is a theory over the formats that read a referenced file (an SVG picture, a PlantUML include, a Vega-Lite
`data.url` and an OpenSCAD include) and over the two ways a document reaches the renderer, a file and inline source;
the `file:` URI scenario varies only the way, and the subfolder scenario only the format. The
`file` rows are this tool's evidence and the `inline` rows are the evidence of *DiagramRenderTool Unit Verification
Design*. A file beside the document inside the grant is drawn; a reference outside every grant, by a parent-folder step
or by absolute path, is refused as a file-access failure with no host path; a reference through a link to an outside
location is refused at levels 3 and 2 although its written path lies inside the grant, and followed at level 1; a
reference through a link to another granted location is refused at level 3 and followed at level 2; a reference that
climbs above the document's folder is drawn when it lands under another grant; a file a deny pattern protects is
refused at level 3 and at level 1; a network reference is never fetched, shown by a listener that sees no connection;
a `file:` URI is judged exactly as a path; and a document in a subfolder resolves its references against its own
folder, not the working directory.
