package AgentKitToolsVisual_DiagramHelpTool {
    private import SoftwareItemMetadata::*;

    part def DiagramHelpTool {
        doc /* Publishes the diagram_help tool, serving the rendering library's drawing help cards through the HelpCards engine, filtered to the offered languages with the cards of every other format and the cards written for the application hidden: with no topic, one line per top-level topic and its summary; with a topic id or alias, the topic's card followed by the full text of its example sources; with a topic it does not serve, a refusal suggesting served topics that contain it. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Tools.Visual/Diagram/DiagramHelpTool.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Tools.Visual.Tests/Diagram/DiagramHelpToolTests.cs");
            designFiles = ("docs/design/agent-kit-tools-visual/diagram/diagram-help-tool.md");
            verificationFiles = ("docs/verification/agent-kit-tools-visual/diagram/diagram-help-tool.md");
            requirementFiles = ("docs/reqstream/agent-kit-tools-visual/diagram/diagram-help-tool.yaml");
        }
    }

    // Relies on the CanvasNet runtime OTS item.
    dependency DiagramHelpTool to OtsDependencies::CanvasNet;

    // Relies on the HelpCards runtime OTS item.
    dependency DiagramHelpTool to OtsDependencies::HelpCards;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency DiagramHelpTool to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
