package AgentKitTools_FileListTool {
    private import SoftwareItemMetadata::*;

    part def FileListTool {
        doc /* Publishes the file_list tool, listing the files of any type the access policy permits the agent to read, grouped under an absolute location header with names relative to it, mirroring the caller's dialect, reporting on discovery every permitted location including an empty one, and enumerating strictly through the call's read access, which never enters a link and applies the policy's security level, so no escaped file is ever listed (a hard-linked file is listed and refused when read), and reporting a directory the level refuses with how to resolve it. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Tools/File/FileListTool.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Tools.Tests/File/FileListToolTests.cs", "test/DemaConsulting.AgentKit.Tools.Tests/File/FileListToolLinkTests.cs");
            designFiles = ("docs/design/agent-kit-tools/file/file-list-tool.md");
            verificationFiles = ("docs/verification/agent-kit-tools/file/file-list-tool.md");
            requirementFiles = ("docs/reqstream/agent-kit-tools/file/file-list-tool.yaml");
        }
    }

    // Every listing goes through the call's read access, which the policy opens.
    dependency FileListTool to AgentKitCore_PathAccess::PathAccess;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency FileListTool to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
