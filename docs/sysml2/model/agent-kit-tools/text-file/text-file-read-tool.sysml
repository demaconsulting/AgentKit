package AgentKitTools_TextFileReadTool {
    private import SoftwareItemMetadata::*;

    part def TextFileReadTool {
        doc /* Publishes the text_file_read tool, returning a paged, line-numbered window of one file the access policy permits the agent to read, opening with a "path lines A-B of N" header. It opens the file through the call's read access, so the file system confines the file actually opened at the policy's security level and a link, hard link or protected name is refused with a message that says how to resolve it; it reads the open stream, paging a file larger than the read ceiling by streaming to the requested window, refusing only an unranged read of such a file with a refusal that names the total line count and directs the model to page with startLine and lineCount, and refusing a missing, directory or binary request with a plain statement of the refusal that names no other tool, redirecting only a binary file whose type an image tool can read to image_read; it ends a result read with reduced guarantees with one fixed note line. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Tools/TextFile/TextFileReadTool.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Tools.Tests/TextFile/TextFileReadToolTests.cs", "test/DemaConsulting.AgentKit.Tools.Tests/TextFile/TextFileReadToolLinkTests.cs");
            designFiles = ("docs/design/agent-kit-tools/text-file/text-file-read-tool.md");
            verificationFiles = ("docs/verification/agent-kit-tools/text-file/text-file-read-tool.md");
            requirementFiles = ("docs/reqstream/agent-kit-tools/text-file/text-file-read-tool.yaml");
        }
    }

    // Every read goes through the call's read access, which the policy opens.
    dependency TextFileReadTool to AgentKitCore_PathAccess::PathAccess;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency TextFileReadTool to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
