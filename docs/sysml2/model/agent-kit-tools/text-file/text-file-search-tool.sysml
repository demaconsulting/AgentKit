package AgentKitTools_TextFileSearchTool {
    private import SoftwareItemMetadata::*;

    part def TextFileSearchTool {
        doc /* Publishes the text_file_search tool, finding a pattern across the text files the access policy permits the agent to read, reporting matches grep-style as path:line:content, drawing every candidate from the call's read access and opening it through the same access so no file the policy, a protected name, a link or a hard link would refuse is ever surfaced, searching a single named file alone when the path names one, searching literally by default or as a regular expression, bounding the result by the policy's ceilings, and ending a result that matched in a file read with reduced guarantees with one fixed note line. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Tools/TextFile/TextFileSearchTool.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Tools.Tests/TextFile/TextFileSearchToolTests.cs", "test/DemaConsulting.AgentKit.Tools.Tests/TextFile/TextFileSearchToolLinkTests.cs");
            designFiles = ("docs/design/agent-kit-tools/text-file/text-file-search-tool.md");
            verificationFiles = ("docs/verification/agent-kit-tools/text-file/text-file-search-tool.md");
            requirementFiles = ("docs/reqstream/agent-kit-tools/text-file/text-file-search-tool.yaml");
        }
    }

    // Every listing and every open goes through the call's read access, which the policy opens.
    dependency TextFileSearchTool to AgentKitCore_PathAccess::PathAccess;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency TextFileSearchTool to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
