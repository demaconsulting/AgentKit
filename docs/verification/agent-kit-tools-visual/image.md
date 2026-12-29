## Image Subsystem Verification Design

This document describes the subsystem-level verification strategy for the Image tool family.

### Verification Approach

The subsystem is verified through integration tests that exercise the family the way an application
does: composed through the AgentKitCore `ToolPackBuilder` under one access policy and a declared
host capability, then invoked through the published tool list by name and argument dictionary,
exactly as an agent runtime invokes it. Nothing is mocked. The access policy and the file system
are real, because the properties under verification — that a path outside the permitted location
cannot be read, that image content reaches a caller as content rather than as serialized JSON, and
that a non-vision host is never even asked for the family — are properties of the real thing and a
test double would prove only that the double behaves.

The scenarios here assert what belongs to the family as a whole: one family prefix, one policy
governing the tool, content delivered unserialized, refusals that are returned rather than thrown,
policy refusals that disclose the permitted location, and the capability gate withholding the family without
consulting the pack. The algorithm of any single tool is verified in that unit's own document.

Two scenarios carry the weight of the increment. The first proves the guarded construction path is
load-bearing: image content invoked through the composed tool arrives as a `List<AIContent>` and
specifically not as a `JsonElement`, which is the difference between the model seeing the image and
fabricating a description of one it never received. The second proves the capability gate withholds
the family by *not consulting* the pack, using a recording decorator that would set a flag the
moment its `CreateTools` were called — a distinction an empty tool list alone cannot make, because a
pack that was consulted and returned nothing and a pack that was never consulted both yield an empty
list.

The input file of every image tool is opened through a per-call `PathAccess`, so a link is judged by the file system
and the policy's security level, and the same access resolves the files a viewed document references. The family-level
scenarios below run under real policies; the link, hard-link and protected-name scenarios under all three levels are
verified once for the four image tools in `Image/ImageInputLinkTests.cs` and the reference scenarios for every
reference format in `Rendering/ReferenceConfinementTests.cs`, which the unit verification designs
(*ImageReadTool*, *ImageViewTool*, *ImageCropTool* and *ImageAutoCropTool Unit Verification Design*) name. The
destinations the crop tools write to are the write side and are still decided lexically.

Subsystem tests reside in `Image/ImageTests.cs`, with the capability-gate recording decorator in
`Image/RecordingToolPack.cs`, the shared fixture builder in `Image/ImageTestImages.cs` and the
shared temporary-directory test fixture in `TempDirectoryFixture.cs`, all within the
`DemaConsulting.AgentKit.Tools.Visual.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **Dependencies**: No external services, databases, or network access required
- **File system**: Each scenario that reads a file creates its own temporary directory tree — a
  permitted root and a sibling directory outside it — writing binary files directly, and deletes it
  afterwards
- **Isolation**: Each test constructs its own policy, composition and temporary tree; no state is
  shared between tests

### Acceptance Criteria

A subsystem test run passes when all twenty-three scenarios below pass without error or exception
beyond those explicitly asserted. A tool published outside the family prefix, image content
arriving as a `JsonElement`, a family registered for a non-vision host, a pack consulted despite
an unmet capability, a refusal raised as an exception rather than returned, a policy refusal that
fails to disclose the permitted location, a relative name that is not resolved against the
workspace, a permitted read that fails, a caption that omits a size the family could establish, an
out-of-bounds region answered with content rather than a refusal, an image trimmed against an
assumed background rather than its own, an entirely-background image answered with the whole
picture or answered with a file written, an oversized declared image
decoded before being refused, and a truncated result where a refusal was required each constitute
a failure.

### Test Scenarios

#### AgentKitToolsVisual-Image-FamilyComposition: The Family Publishes Every Tool

**Test**: `Image_Family_ComposedThroughBuilder_PublishesEveryTool`

Normal operation: composes the pack through a `ToolPackBuilder` on a vision host and asserts every
tool name, confirming the family is attached as one unit and publishes what it promises. They
are asserted together because they are one capability: the read tool states the coordinate space
the crop tool consumes, and the auto-crop tool answers the region question a model cannot state in
that space at all.

#### AgentKitToolsVisual-Image-FamilyComposition: A Host Declaring Vision Receives the Family

**Test**: `Image_Family_HostDeclaringVision_ReceivesTheFamily`

Normal operation: a host that declares the vision capability receives the family's tools, confirming
the gate admits a host that meets the requirement.

#### AgentKitToolsVisual-Image-CapabilityGated: A Host Without Vision Receives No Tools

**Test**: `Image_Family_HostWithoutVision_ReceivesNoTools`

Boundary condition: a host that declares no capability receives none of the family's tools,
confirming the family is withheld from a host that cannot present its content.

#### AgentKitToolsVisual-Image-CapabilityGated: The Pack Is Not Consulted Without Vision

**Test**: `Image_Family_HostWithoutVision_PackIsNotConsulted`

Security control: the real pack is wrapped in a recording decorator and added to a builder that
declares no capability. After building, the decorator's consultation flag is asserted false and the
tool list empty. The recording decorator is what distinguishes "not consulted" from "consulted but
produced nothing" — an empty list is produced by both, and only the first is the gate's promise.

#### AgentKitToolsVisual-Image-GuardedConstruction: Every Tool Carries a Validated Name and a Description

**Test**: `Image_Family_EveryTool_CarriesAValidatedNameAndDescription`

Runs each published name through the naming convention's own validation and asserts a non-empty
description, confirming no tool is offered to a model that the model cannot identify or choose.

#### AgentKitToolsVisual-Image-GuardedConstruction: A Result Reaches the Caller Unserialized

**Test**: `Image_Family_ToolResult_ReachesTheCallerUnserialized`

The load-bearing proof of the increment: reads a permitted image through the composed tool and
asserts the result is a `List<AIContent>` and specifically not a `JsonElement`, then that the
content's bytes are the real file's. Without the guarded construction path the content would be
flattened into JSON, the provider would never receive the image, and the failure would be silent.

#### AgentKitToolsVisual-Image-PolicyGoverned: A Permitted Image Is Returned as Image Content

**Test**: `Image_Family_PermittedImage_IsReturnedAsImageContent`

Normal operation: reads a permitted PNG and asserts the returned data content carries the
`image/png` media type and the file's real bytes, so the model is handed the image the request
named.

#### AgentKitToolsVisual-Image-DimensionReporting: The Read Caption States the Image's Pixel Dimensions

**Test**: `Image_Family_ReadCaption_StatesTheImagesPixelDimensions`

Normal operation for the capability a region request depends on: a real image of 53 by 29 pixels
is read through the composed family, and the caption states that size. The dimensions are
asymmetric so a transposition cannot pass, and the image is built by the test so the expected
answer is known independently of the library that reports it.

#### AgentKitToolsVisual-Image-RegionExtraction: A Cropped Region Is Returned as Image Content

**Test**: `Image_Family_CroppedRegion_IsReturnedAsImageContent`

Normal operation: a region is asked for through the composed family and comes back as image
content carrying `image/png`, with the decoded result's dimensions equal to the region requested.
No file is produced, because the scenario names no destination, and no JSON copy is produced.

#### AgentKitToolsVisual-Image-RegionExtraction: The Read Caption States the Dimensions a Region Is Aimed With

**Test**: `Image_Family_ReadCaption_StatesTheDimensionsACropCanBeAimedWith`

**The increment's thesis, in one scenario.** The family states an image's size; the region named
within exactly that size is accepted; the region one pixel beyond it is refused, naming the same
size. The read tool and the crop tool are one capability, and this is the scenario that observes
the join rather than
each half separately.

#### AgentKitToolsVisual-Image-RegionDestination: A Region Is Written to a Permitted Destination

**Test**: `Image_Family_CroppedRegion_WrittenToAPermittedDestination_ConfirmsInText`

Normal operation for the written outcome, reached through the pack an application attaches and
under the one policy it configured rather than through a tool built in isolation. The confirmation
is asserted to name the file, and the file itself is read back and decoded at the region's size.

#### AgentKitToolsVisual-Image-RegionDestination: One Call Is Judged by Both Decisions Independently

**Test**: `Image_Family_CropDestinationUnderAReadOnlyGrant_IsRefusedNamingTheWritableLocation`

**The increment's thesis, in one scenario.** The image is admitted by the read decision and the
destination beside it refused by the write decision, in a single composed call — which is what
keeps a read-wide, write-narrow configuration meaningful rather than decorative, and it is exactly
the configuration an application granting a read-only workspace and a writable session folder
produces. The refusal is asserted to name the writable location with its access level, and the
read-only location is asserted to hold no new file.

#### AgentKitToolsVisual-Image-DecodeBounded: An Oversized Declared Image Is Refused Before Decoding

**Test**: `Image_Family_OversizedDeclaredImage_IsRefusedBeforeDecoding`

Security control and boundary condition: the fixture declares far more pixels than the host's
budget and carries no pixel data at all, so a family that decoded before triaging would refuse it
as undecodable instead. The scenario asserts the oversized refusal and explicitly asserts the
undecodable wording is absent, which is how "before decoding" is observed rather than assumed.

#### AgentKitToolsVisual-Image-PolicyGoverned: A Path Outside the Root Is Refused

**Test**: `Image_Family_PathOutsideRoot_IsRefused`

Error path and security control: a request for a location outside the permitted one is refused as
`PathNotPermitted`, confirming the read decision governs the composed tool.

#### AgentKitToolsVisual-Image-PolicyGoverned: A Relative Path From a Model Is Resolved Against the Workspace

**Test**: `Image_Family_RelativePathFromAModel_IsResolvedAgainstTheWorkspace`

Normal operation for the request a model actually makes: the image is asked for by name alone and
the real bytes come back. The family shares the access policy the text file family uses, so a name
a text file listing reported is directly usable here; a family that read names differently would
make a discovered name unusable.

#### AgentKitToolsVisual-Image-DenialsAreResults: A Refused Request Returns a Result

**Test**: `Image_Family_DeniedRequest_ReturnsAResultWithoutThrowing`

Error path: a request for a location outside the permitted one returns text naming a denial reason
rather than raising an exception, confirming a refused agent is told why rather than stranded.

#### AgentKitToolsVisual-Image-ContentTrimming: A Trimmed Image Is Returned as Image Content

**Test**: `Image_Family_TrimmedImage_IsReturnedAsImageContent`

Normal operation for the capability neither reading nor a named region provides, reached through
the pack an application attaches. The model can see that a picture is mostly margin; it cannot
measure where the margin stops, so a region it named would be a guess. The scenario asserts the
exact returned size — the content block, not the whole picture — and that it is smaller than the
source on both axes. The fixture's background is dark, so a composition that assumed white would
return the whole picture and fail here rather than passing with a weaker answer.

#### AgentKitToolsVisual-Image-ContentTrimming: An Entirely Background Image Is Refused Without Writing

**Test**: `Image_Family_EntirelyBackgroundImage_IsRefusedWithoutWriting`

Error path: an image with no content has no honest region to return, and answering with the whole
picture would be a different question answered while reporting success. The destination named here
would have been permitted, so the absence of the file is what proves the write is genuinely the
last step rather than one that happens to be skipped.

#### AgentKitToolsVisual-Image-DenialsAreResults: A Refusal Discloses the Permitted Location

**Test**: `Image_Family_DenialText_DisclosesPermittedLocation`

Disclosure behavior: asserts the refusal names the permitted location so a confined model learns
where it may work. The transcript leaves the process, so this disclosure is a deliberate control —
the rule that once redacted these refusals is dropped.

#### AgentKitToolsVisual-Image-DenialsAreResults: An Unsupported Type Is Refused, Stating What the File Is

**Test**: `Image_Family_UnsupportedType_IsRefusedWithRedirectWhereUseful`

Error path: an `.svg` — which is vector content, not a raster image — is refused by the read tool as
an unsupported type, the refusal states that, and it names `image_view`, the tool of this family
that draws vector content. The naming is a classification of the file rather than a prescribed way
around the refusal, on the same basis as the text file read tool's own binary-content refusal naming
`image_read`.

#### AgentKitToolsVisual-Image-ObservesPolicyLimits: A File Beyond the Binary Ceiling Is Refused, Not Truncated

**Test**: `Image_Family_FileBeyondTheBinaryCeiling_IsRefusedNotTruncated`

Boundary condition: composes the family under a policy carrying a small binary ceiling and asserts
the result is a refusal naming that ceiling, containing no content.

#### AgentKitToolsVisual-Image-DocumentViewing: A Vector Document Is Drawn by the Tool the Read Refusal Names

**Test**: `Image_Family_VectorDocument_IsDrawnByTheToolTheReadRefusalNames`

Composes the family through the builder, asks `image_read` for an SVG and receives a refusal naming
`image_view`, then asks `image_view` for the same file and receives PNG image content — the two
tools of the family agree on what the file is and which of them draws it.

#### AgentKitToolsVisual-Image-DocumentViewing: A Viewed Document Referencing Outside the Policy Is Not Drawn

**Test**: `Image_Family_ViewedDocumentReferencingOutsideThePolicy_IsNotDrawn`

Error path through the composed family: a permitted SVG embedding a picture from outside the
policy's location is reported as a `file-access-denied` failure rather than drawn with a hole, so
the confinement holds for the view tool as composed, not only for the Rendering units in isolation.
