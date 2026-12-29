package AgentKitToolsVisual_ImageSubsystem {
    private import SoftwareItemMetadata::*;
    public import AgentKitToolsVisual_ImageMediaTypes::*;
    public import AgentKitToolsVisual_ImageReadTool::*;
    public import AgentKitToolsVisual_ImageCropTool::*;
    public import AgentKitToolsVisual_ImageAutoCropTool::*;
    public import AgentKitToolsVisual_ImageViewTool::*;
    public import AgentKitToolsVisual_ImagePack::*;

    part def Image {
        doc /* The image tool family: policy-governed reading of images and PDF documents, each input opened through the policy's per-call read access so the file system confines it at the policy's security level, reporting an image's declared pixel dimensions wherever it can establish them, and returning a rectangular region of one — either named in pixels by the caller, or found by trimming the image to the region its own content occupies — inline or written to a destination the policy's write decision permits, and drawing a document, drawing or diagram file a provider cannot render as an opaque picture, published as one pack under the image family prefix and gated on the host's vision capability. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.AgentKit.Tools.Visual.Tests/Image/ImageTests.cs", "test/DemaConsulting.AgentKit.Tools.Visual.Tests/Image/ImageInputLinkTests.cs");
            designFiles = ("docs/design/agent-kit-tools-visual/image.md");
            verificationFiles = ("docs/verification/agent-kit-tools-visual/image.md");
            requirementFiles = ("docs/reqstream/agent-kit-tools-visual/image.yaml");
        }

        part imageMediaTypes : ImageMediaTypes;
        part imageReadTool : ImageReadTool;
        part imageCropTool : ImageCropTool;
        part imageAutoCropTool : ImageAutoCropTool;
        part imageViewTool : ImageViewTool;
        part imagePack : ImagePack;
    }
}
