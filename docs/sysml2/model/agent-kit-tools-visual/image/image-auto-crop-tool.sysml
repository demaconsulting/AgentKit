package AgentKitToolsVisual_ImageAutoCropTool {
    private import SoftwareItemMetadata::*;

    part def ImageAutoCropTool {
        doc /* Publishes the image_auto_crop tool, trimming one image the access policy permits the agent to read - opened through the call's read access so the file system confines the file actually opened at the policy's security level - down to the region its content occupies — determining what counts as background from the image's own border rather than assuming a color, tolerating pixels within a small fixed tolerance of it so anti-aliasing and compression artifacts do not defeat the trim, expanding the result by a padding the caller may state and clamping that padding to the image's edges rather than refusing it — returned inline as image content carrying the source's pixels unaltered, or written as a new PNG file to a destination a read-write grant permits, resolved independently of the grant that admitted the source and never replacing an existing file; refusing an image that is entirely background without writing anything, and refusing an image whose declared dimensions exceed the host's decode budget before any pixel data is allocated. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Tools.Visual/Image/ImageAutoCropTool.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Tools.Visual.Tests/Image/ImageAutoCropToolTests.cs");
            designFiles = ("docs/design/agent-kit-tools-visual/image/image-auto-crop-tool.md");
            verificationFiles = ("docs/verification/agent-kit-tools-visual/image/image-auto-crop-tool.md");
            requirementFiles = ("docs/reqstream/agent-kit-tools-visual/image/image-auto-crop-tool.yaml");
        }
    }

    // The input is opened through the call's read access, which the policy opens.
    dependency ImageAutoCropTool to AgentKitCore_PathAccess::PathAccess;

    // Relies on the CanvasNet runtime OTS item.
    dependency ImageAutoCropTool to OtsDependencies::CanvasNet;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency ImageAutoCropTool to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
