package AgentKitTools_TextFileCopyLinesTool {
    private import SoftwareItemMetadata::*;

    part def TextFileCopyLinesTool {
        doc /* Publishes the text_file_copy_lines tool, capturing a range of lines from a permitted file into a named buffer slot while leaving the source byte-identical, the non-destructive sibling of text_file_cut_lines, reporting the count and the first and last captured line, and consulting the read decision alone, which is the call's read access: the lexical decision and then the file system's confinement of the file actually opened at the policy's security level. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Tools/TextFile/TextFileCopyLinesTool.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Tools.Tests/TextFile/TextFileCopyLinesToolTests.cs", "test/DemaConsulting.AgentKit.Tools.Tests/TextFile/TextFileCopyLinesToolLinkTests.cs");
            designFiles = ("docs/design/agent-kit-tools/text-file/text-file-copy-lines-tool.md");
            verificationFiles = ("docs/verification/agent-kit-tools/text-file/text-file-copy-lines-tool.md");
            requirementFiles = ("docs/reqstream/agent-kit-tools/text-file/text-file-copy-lines-tool.yaml");
        }
    }

    // The source is opened through the call's read access, which the policy opens.
    dependency TextFileCopyLinesTool to AgentKitCore_PathAccess::PathAccess;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency TextFileCopyLinesTool to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
