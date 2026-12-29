package OtsDependencies {
    private import SoftwareItemMetadata::*;

    doc /* Off-the-shelf (OTS) runtime dependencies shipped with the AgentKit packages. */

    part def CanvasNet {
        doc /* OTS: DemaConsulting.CanvasNet (through DemaConsulting.CanvasNet.Viewer), imaging and document drawing library. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/canvasnet.md");
            verificationFiles = ("docs/verification/ots/canvasnet.md");
            requirementFiles = ("docs/reqstream/ots/canvasnet.yaml");
        }
    }

    part def FileScope {
        doc /* OTS: DemaConsulting.FileScope, the file-scope library that opens, lists and resolves files under a set of roots and a link mode, judging the file actually opened (links, hard links, reduced guarantees), compares file identity, and resolves the files a document references. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/filescope.md");
            verificationFiles = ("docs/verification/ots/filescope.md");
            requirementFiles = ("docs/reqstream/ots/filescope.yaml");
        }
    }

    part def HelpCards {
        doc /* OTS: DemaConsulting.HelpCards (through DemaConsulting.CanvasNet.Viewer), the help-card engine that filters, finds and renders the CanvasNet Viewer's drawing help. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/helpcards.md");
            verificationFiles = ("docs/verification/ots/helpcards.md");
            requirementFiles = ("docs/reqstream/ots/helpcards.yaml");
        }
    }

    part def MicrosoftAgentsAI {
        doc /* OTS: Microsoft.Agents.AI, the Microsoft Agent Framework runtime providing ChatClientAgent. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/microsoft-agents-ai.md");
            verificationFiles = ("docs/verification/ots/microsoft-agents-ai.md");
            requirementFiles = ("docs/reqstream/ots/microsoft-agents-ai.yaml");
        }
    }

    part def MicrosoftAgentsAIAbstractions {
        doc /* OTS: Microsoft.Agents.AI.Abstractions, the Agent Framework agent, session, and context-provider base types. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/microsoft-agents-ai-abstractions.md");
            verificationFiles = ("docs/verification/ots/microsoft-agents-ai-abstractions.md");
            requirementFiles = ("docs/reqstream/ots/microsoft-agents-ai-abstractions.yaml");
        }
    }

    part def MicrosoftCopilotSDK {
        doc /* OTS: Microsoft.Copilot.SDK, the GitHub Copilot SDK. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/microsoft-copilot-sdk.md");
            verificationFiles = ("docs/verification/ots/microsoft-copilot-sdk.md");
            requirementFiles = ("docs/reqstream/ots/microsoft-copilot-sdk.yaml");
        }
    }

    part def MicrosoftExtensionsAI {
        doc /* OTS: Microsoft.Extensions.AI, the chat-client middleware (FunctionInvokingChatClient, ChatClientBuilder), shipped through Microsoft.Agents.AI. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/microsoft-extensions-ai.md");
            verificationFiles = ("docs/verification/ots/microsoft-extensions-ai.md");
            requirementFiles = ("docs/reqstream/ots/microsoft-extensions-ai.yaml");
        }
    }

    part def MicrosoftExtensionsAIAbstractions {
        doc /* OTS: Microsoft.Extensions.AI.Abstractions, the AIFunction and AIContent tool currency. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/microsoft-extensions-ai-abstractions.md");
            verificationFiles = ("docs/verification/ots/microsoft-extensions-ai-abstractions.md");
            requirementFiles = ("docs/reqstream/ots/microsoft-extensions-ai-abstractions.yaml");
        }
    }

    part def OllamaSharp {
        doc /* OTS: OllamaSharp, the Ollama client library. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/ollamasharp.md");
            verificationFiles = ("docs/verification/ots/ollamasharp.md");
            requirementFiles = ("docs/reqstream/ots/ollamasharp.yaml");
        }
    }
}
