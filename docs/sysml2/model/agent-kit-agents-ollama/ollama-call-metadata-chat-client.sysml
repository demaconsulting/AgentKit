package AgentKitAgentsOllama_OllamaCallMetadataChatClient {
    private import SoftwareItemMetadata::*;
    private import AgentKitAgentsOllama_OllamaContextWindow::*;

    part def OllamaCallMetadataChatClient {
        doc /* Reports the content digest of the Ollama model that answered each request, read from the server's installed-model listing and stamped on the response under the model-version key the chat-client adapter reads, remembered per tagged model name for a limited lifetime, and left unreported - never a failed call - when it cannot be found. It also refuses a seed outside the 32-bit integer range before anything is forwarded, because the Ollama client narrows the seed without a range check (defense in depth: the chat-client session factory declares the same range for an Ollama client and refuses first, before any session is created); a streamed request passes through otherwise unchanged. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Agents.Ollama/OllamaCallMetadataChatClient.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Agents.Ollama.Tests/OllamaCallMetadataChatClientTests.cs");
            designFiles = ("docs/design/agent-kit-agents-ollama/ollama-call-metadata-chat-client.md");
            verificationFiles = ("docs/verification/agent-kit-agents-ollama/ollama-call-metadata-chat-client.md");
            requirementFiles = ("docs/reqstream/agent-kit-agents-ollama/ollama-call-metadata-chat-client.yaml");
        }
    }

    // Shares the tag-normalization helper, so a bare model name resolves the same way as in the reading.
    dependency OllamaCallMetadataChatClient to OllamaContextWindow;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency OllamaCallMetadataChatClient to OtsDependencies::MicrosoftExtensionsAIAbstractions;

    // Relies on the OllamaSharp runtime OTS item for the installed-model listing.
    dependency OllamaCallMetadataChatClient to OtsDependencies::OllamaSharp;
}
