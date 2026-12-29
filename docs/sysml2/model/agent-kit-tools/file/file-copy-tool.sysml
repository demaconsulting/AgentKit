package AgentKitTools_FileCopyTool {
    private import SoftwareItemMetadata::*;

    part def FileCopyTool {
        doc /* Publishes the file_copy tool, copying a file the access policy permits the agent to read to a destination it permits the agent to write, judging the source by the read decision, opened through the call's confined read so a link the security level does not follow is never copied, and the destination by the write decision, refusing a destination that is a link, a copy onto itself, and an existing destination unless overwrite is explicitly permitted. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Tools/File/FileCopyTool.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Tools.Tests/File/FileCopyToolTests.cs", "test/DemaConsulting.AgentKit.Tools.Tests/File/FileCopyToolLinkTests.cs");
            designFiles = ("docs/design/agent-kit-tools/file/file-copy-tool.md");
            verificationFiles = ("docs/verification/agent-kit-tools/file/file-copy-tool.md");
            requirementFiles = ("docs/reqstream/agent-kit-tools/file/file-copy-tool.yaml");
        }
    }

    // The source is opened through the call's read access, which the policy opens.
    dependency FileCopyTool to AgentKitCore_PathAccess::PathAccess;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency FileCopyTool to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
