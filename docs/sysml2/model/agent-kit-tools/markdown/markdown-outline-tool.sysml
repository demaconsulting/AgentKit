package AgentKitTools_MarkdownOutlineTool {
    private import SoftwareItemMetadata::*;

    part def MarkdownOutlineTool {
        doc /* Publishes the markdown_outline tool, reporting the heading structure of a Markdown file the access policy permits the agent to read, opened through the call's read access so the file system confines the file actually opened at the policy's security level, as sections carrying a level, a title and a 1-based line range, computing a section's end as the line before the next heading of the same or higher level, filtering by maxDepth, and skipping a hash inside a fenced or indented code block, so the ranges compose into the text read and cut tools; a file read with reduced guarantees adds a reducedGuarantees property to the result. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Tools/Markdown/MarkdownOutlineTool.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Tools.Tests/Markdown/MarkdownOutlineToolTests.cs", "test/DemaConsulting.AgentKit.Tools.Tests/Markdown/MarkdownOutlineToolLinkTests.cs");
            designFiles = ("docs/design/agent-kit-tools/markdown/markdown-outline-tool.md");
            verificationFiles = ("docs/verification/agent-kit-tools/markdown/markdown-outline-tool.md");
            requirementFiles = ("docs/reqstream/agent-kit-tools/markdown/markdown-outline-tool.yaml");
        }
    }

    // The file is opened through the call's read access, which the policy opens.
    dependency MarkdownOutlineTool to AgentKitCore_PathAccess::PathAccess;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency MarkdownOutlineTool to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
