### ImageReadTool Unit Verification Design

This document describes the unit-level verification strategy for the `ImageReadTool` class.

#### Verification Approach

Nothing is mocked or stubbed. The unit's whole purpose is to behave correctly against a real access
policy and a real file system, and a substituted policy would verify only the substitute. Each
scenario constructs a real `PathPolicy` over a temporary directory tree it creates, writes binary
files into it directly, builds the tool through its own internal factory, and invokes it the way a
runtime does — through `InvokeAsync` with a named argument dictionary — so that the delivery of the
content result through the guarded factory is exercised rather than bypassed. Invoking through the
constructed tool is essential: a hand-built delegate would prove nothing about how the tool as
registered marshals its result.

The scenario covering a path outside the permitted location uses real directories, through the
test project's own temporary-directory fixture, because containment is a security control and a
simulation would prove only that the simulation was
written consistently. The relative-path and denial scenarios verify the current
policy model as this tool observes it: the working directory anchors bare names, grants carry the
read permission, and policy refusals disclose the refused request and permitted locations.

Unit tests reside in `Image/ImageReadToolTests.cs`, reusing the shared temporary-directory fixture
from `TempDirectoryFixture.cs` and the shared fixture builder from
`Image/ImageTestImages.cs`, within the `DemaConsulting.AgentKit.Tools.Visual.Tests` project.

The input file is opened through a per-call `PathAccess`, so the file system and the policy's security level decide
whether a link may be followed. That confinement is shared by the four tools that open an image
(`image_read`, `image_view`, `image_crop` and `image_auto_crop`) and is verified once for all of them in
`Image/ImageInputLinkTests.cs`, where each scenario is a theory over the published tool name and runs against this
tool as one row, using `VisualLinkConfinement.cs` and `Shared/LinkFixture.cs`. A link to an outside location, a link
to another granted location, a file symbolic link and a hard-linked file are each opened under all three levels, with
real links created before the policy is built, and every refusal must carry the level's remedy and no host path.

The dimension-reporting scenarios are run against **real image files built by the test**, of sizes
chosen so that no default, no fixture constant and no coincidence could produce the asserted
numbers. The degrade scenarios are run against content whose header genuinely cannot be read — a
signature followed by junk — and against media types this library has no header probe for at all,
which are the two distinct routes to the same outcome and are therefore covered separately rather
than treated as one.

#### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **Dependencies**: No external services or network access required
- **File system**: Each scenario creates and deletes its own temporary tree containing a permitted
  root and a sibling directory outside it, writing binary files directly
- **Links**: The link scenarios create a junction (Windows) or a symbolic link (elsewhere), a file symbolic link and a
  hard link through `Shared/LinkFixture.cs`; a link kind the machine cannot create skips the test unless
  `FILESCOPE_REQUIRE_LINKS=1`, which CI sets, in which case it fails
- **Isolation**: Each test constructs its own policy, tool and tree; no state is shared

#### Acceptance Criteria

A unit test run passes when all twenty-six scenarios below pass without error or exception beyond
those explicitly asserted. Image content arriving as a `JsonElement`, a permitted file that does not
read, a relative name that is not read from the working directory, a refused file whose content
leaks, a PDF routed through the image result path, a truncated result where a refusal was required,
an exception or framework error raised at a malformed or omitted request, a refusal offering no way
forward, a caption stating a size the tool did not read, a readable image whose size is omitted, a
file refused because only its *header* was unreadable, a policy refusal that omits the request,
permitted location, or access level, a link followed that the security level forbids or refused that it
permits, or a link refusal without the level's remedy or naming a host path constitutes a failure.

#### Test Scenarios

##### AgentKitToolsVisual-Image-ReadTool-ToolName: The Name Constant Is Family-Qualified

**Test**: `ImageReadTool_ToolName_Constant_IsTheFamilyQualifiedName`

Asserts the constant is `image_read` and begins with the pack's declared family prefix, so the name
a redirect points at is the name the pack publishes.

##### AgentKitToolsVisual-Image-ReadTool-ToolName: The Constructed Tool Carries the Name and a Description

**Test**: `ImageReadTool_Create_ConstructedTool_CarriesTheToolNameAndADescription`

Normal operation: the tool a model is offered carries the published name and a non-empty description
it can choose by.

##### AgentKitToolsVisual-Image-ReadTool-GuardedConstruction: A Null Policy Throws

**Test**: `ImageReadTool_Create_NullPolicy_ThrowsArgumentNullException`

Error path at construction: a tool governed by no policy cannot be built. This is an exception
rather than a denial because it is a programming error in the composing application, not something a
model can provoke.

##### AgentKitToolsVisual-Image-ReadTool-GuardedConstruction: The Result Is a Content List, Not a JsonElement

**Test**: `ImageReadTool_Read_SupportedImage_ResultIsContentListNotJsonElement`

The load-bearing proof: asserts both the positive and the negative type — a `List<AIContent>` and
specifically not a `JsonElement`. The negative assertion names the failure being prevented: without
the guard the content would arrive serialized, the provider would never receive the image, and
nothing would report an error.

##### AgentKitToolsVisual-Image-ReadTool-ReadPermittedImage: A Permitted Image Returns Its Content

**Test**: `ImageReadTool_Read_SupportedImage_ReturnsDataContentWithMediaType`

Normal operation: asserts a caption followed by data content carrying the `image/png` media type and
the distinctive bytes the test wrote, so the scenario proves the real file was reached rather than a
plausible-looking substitute. The caption's dimension reporting is covered by its own scenarios
below.

##### AgentKitToolsVisual-Image-ReadTool-ReadPermittedPdf: A Permitted PDF Returns Binary Content

**Test**: `ImageReadTool_Read_PermittedPdf_ReturnsBinaryContentWithPdfMediaType`

Normal operation on the other result path: a PDF is returned as data content carrying
`application/pdf`, still unserialized, confirming the dispatch that keeps a non-image media type off
the image result path — which would otherwise throw — while preserving the caption-plus-content
shape.

##### AgentKitToolsVisual-Image-ReadTool-ReportsDimensions: A PNG Caption States the Pixel Dimensions

**Test**: `ImageReadTool_Read_SupportedPng_CaptionStatesThePixelDimensions`

Normal operation for the capability that lets a region request be aimed: a PNG of 37 by 19 pixels
is read, and the caption names the media type and that size. The dimensions are deliberately
asymmetric and prime-ish, so a width-and-height transposition or a hard-coded value cannot pass.

##### AgentKitToolsVisual-Image-ReadTool-ReportsDimensions: A JPEG Caption States the Pixel Dimensions

**Test**: `ImageReadTool_Read_SupportedJpeg_CaptionStatesThePixelDimensions`

Normal operation on the second format whose header this library reads, whose size is found by a bounded scan of leading
marker segments rather than at a fixed offset.

##### AgentKitToolsVisual-Image-ReadTool-ReportsDimensions: A Palette-Indexed PNG Reports Its Dimensions

**Test**: `ImageReadTool_Read_PalettizedPng_CaptionStatesThePixelDimensions`

Variant input: a file storing one sample per pixel rather than three or four is the format most
easily mishandled by a reader that assumed a single encoding. Its size is declared in the same
place as any other PNG's and must be reported identically.

##### AgentKitToolsVisual-Image-ReadTool-ReportsDimensions: An Interlaced PNG Reports Its Dimensions

**Test**: `ImageReadTool_Read_Adam7InterlacedPng_CaptionStatesThePixelDimensions`

Boundary condition, and the counterpart to the crop tool's refusal of the same file: interlacing
is the one thing a well-formed PNG can declare that this library will not *decode*, but reading is
not decoding — the bytes go to the provider and the size is declared in a header that reads
perfectly well. This file therefore loses nothing here.

##### AgentKitToolsVisual-Image-ReadTool-ReportsDimensions: A Type With No Header Probe Is Captioned by Type Alone

**Test**: `ImageReadTool_Read_MediaTypeWithNoHeaderProbe_CaptionStatesOnlyTheMediaType`

Run as a theory over `gif` and `webp`: types the family reads but has no header probe for. The
content is returned and the caption claims no size, which is the common case rather than the edge
case.

##### AgentKitToolsVisual-Image-ReadTool-ReportsDimensions: A PDF Is Captioned by Media Type Alone

**Test**: `ImageReadTool_Read_Pdf_CaptionStatesOnlyTheMediaType`

A PDF is paginated rather than a single raster image and this library reads no PDF header, so the
caption names the media type and invents no pixel size for it.

##### AgentKitToolsVisual-Image-ReadTool-ReportsDimensions: Content With an Unreadable Header Is Still Returned

**Test**: `ImageReadTool_Read_ContentWithAnUnreadableHeader_StillReturnsTheContent`

The degrade guarantee, and the load-bearing scenario of this requirement. A `.png` whose bytes are
a signature followed by junk is returned in full, captioned by media type alone. Asserts the exact
caption string, so a regression that invented a size — or that refused the file — fails here. The
tool's contract is to hand the provider what the file holds; the provider's decoder is the
authority on the bytes, and refusing because an optional enrichment failed would narrow the tool
for no safety gain.

##### AgentKitToolsVisual-Image-ReadTool-ReportsDimensions: The Caption Never States a Size It Did Not Read

**Test**: `ImageReadTool_Read_Caption_NeverStatesDimensionsItDidNotRead`

The negative form of the same promise, asserted by pattern rather than by string: nothing shaped
like a pixel size appears anywhere in the caption of a file whose size was never established.
Stated separately from the scenario above because a plausible-looking fabricated size is the
failure this requirement exists to make impossible, and a test asserting one exact string would
not catch a differently-worded one.

##### AgentKitToolsVisual-Image-ReadTool-DenyOutsideRoot: A Path Outside the Read Grant Is Refused

**Test**: `ImageReadTool_Read_PathOutsideTheReadRoot_ReturnsDenial`

Error path: a file in a sibling directory no read-capable grant permits is refused as
`PathNotPermitted`, before anything is learned about the file.

##### AgentKitToolsVisual-Image-ReadTool-UnsupportedTypeDenied: An Unsupported Type Redirects to the View Tool

**Test**: `ImageReadTool_Read_UnsupportedType_ReturnsDenialRedirectingToImageView`

Error path: a permitted `.svg` is refused as an unsupported type, the refusal states that the file is
vector content, and it names `image_view` as the tool that draws that kind of content —
confirming the tool composes the refusal through the media-type map rather than
inventing its own.

##### AgentKitToolsVisual-Image-ReadTool-DirectoryRefused: A Directory Is Refused

**Test**: `ImageReadTool_Read_DirectoryPath_ReturnsDenial`

Error path: a directory has no visual content to return, so it is refused as a malformed request with
a plain statement of that fact; the assertion confirms the refusal prescribes no course of action.

##### AgentKitToolsVisual-Image-ReadTool-MissingFileDenied: A Missing File Is Refused

**Test**: `ImageReadTool_Read_MissingFile_ReturnsDenial`

Error path: a supported-type file that does not exist is refused as `TargetNotFound` with a plain
statement of that fact and no prescribed course of action, proving the
type is judged before existence and a supported extension that names no file is refused as not found
rather than as an unsupported type.

##### AgentKitToolsVisual-Image-ReadTool-BinaryCeiling: A File Beyond the Binary Ceiling Is Refused

**Test**: `ImageReadTool_Read_FileLargerThanTheBinaryCeiling_ReturnsDenialNamingTheCeiling`

Boundary condition: asserts the ceiling is named in the refusal, which is what distinguishes a
refusal from a truncation.

##### AgentKitToolsVisual-Image-ReadTool-BinaryCeiling: A File Exactly at the Binary Ceiling Is Read

**Test**: `ImageReadTool_Read_FileAtTheBinaryCeiling_IsRead`

Boundary condition on the other side of the same ceiling, pinning it as inclusive so no caller has
to guess.

##### AgentKitToolsVisual-Image-ReadTool-MalformedRequestDenied: An Empty Path Is Refused

**Test**: `ImageReadTool_Read_EmptyPath_ReturnsDenialWithoutThrowing`

Error path: the policy is unrestricted, so only the request itself can be at fault, and the outcome
must be a returned refusal rather than an exception that would end the agent's turn.

##### AgentKitToolsVisual-Image-ReadTool-MalformedRequestDenied: A Whitespace Path Is Refused

**Test**: `ImageReadTool_Read_WhitespacePath_ReturnsDenialWithoutThrowing`

Error path: a whitespace-only path would otherwise reach the policy as malformed input. The tool
returns a refusal rather than letting an exception end the turn.

##### AgentKitToolsVisual-Image-ReadTool-RelativePath: A Bare File Name Is Read From the Working Directory

**Test**: `ImageReadTool_Read_BareFileName_ReturnsTheImageContent`

Normal operation for the request a model actually makes. Asserts the caption and real bytes come
back for a name stated with no location at all, so a name a text file listing reported is usable
here.

##### AgentKitToolsVisual-Image-ReadTool-MalformedRequestDenied: Omitting the Path Argument Is Refused

**Test**: `ImageReadTool_Read_MissingPathArgument_ReturnsDenialWithoutThrowing`

The scenario that pins the parameter as optional. A parameter with no default fails inside the
function factory before the tool body is reached, and the model then receives an opaque framework
error rather than a refusal. Asserts the outcome is an `InvalidRequest` refusal naming the form a
path should take.

##### AgentKitToolsVisual-Image-ReadTool-DenialDisclosure: A Refusal Discloses the Permitted Location

**Test**: `ImageReadTool_Read_DeniedPath_DenialDisclosesPermittedLocation`

Disclosure behavior: the refused request is echoed, and the permitted working directory is named
with its `(read-write)` access level so a confined model learns where it may look instead.

##### AgentKitToolsVisual-Image-ReadTool-LinkConfinement: Link Confinement

**Test**: `ImageInput_Open_PlainPath_IsReadAtEveryLevel`

**Test**: `ImageInput_Open_FolderLinkOutsideTheGrant_IsRefusedAtLevels3And2`

**Test**: `ImageInput_Open_FolderLinkOutsideTheGrant_IsFollowedAtLevel1`

**Test**: `ImageInput_Open_FolderLinkToAGrantedLocation_IsRefusedAtLevel3AndFollowedAtLevel2`

**Test**: `ImageInput_Open_FileSymlink_IsRefusedAtLevel3`

**Test**: `ImageInput_Open_HardLinkedFile_IsRefusedUnlessAllowed`

Each is a theory over the four image tools, and the `image_read` rows are this unit's evidence. A plain picture is
opened at all three levels; a link inside the grant to an outside location is refused at levels 3 and 2 with the
level's remedy and no host path, and followed at level 1; a link to another granted location is refused at level 3 and
followed at level 2; a file symbolic link is refused at level 3; and a hard-linked picture is refused at levels 3 and 2
by default and read when the policy allows hard links.
