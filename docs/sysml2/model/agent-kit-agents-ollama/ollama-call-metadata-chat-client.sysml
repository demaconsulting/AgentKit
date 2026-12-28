package AgentKitAgentsOllama_OllamaCallMetadataChatClient {
    private import SoftwareItemMetadata::*;
    private import AgentKitAgentsOllama_OllamaContextWindow::*;

    part def OllamaCallMetadataChatClient {
        doc /* Reports what the Ollama model catalog said about the model that answered each request: when the response reports its model, a catalog observation (the catalog's name, the digest, the observation time and whether it came from the cache) read from the server's installed-model listing, stamped on the response under the catalog-observation key the chat-client adapter reads and never as a model version, remembered per tagged model name for a limited lifetime, and left unreported - never a failed call - when it cannot be found. It also refuses a seed outside the 32-bit integer range before anything is forwarded, because the Ollama client narrows the seed without a range check, by preparing the call against an Ollama profile so a raw and a decorated composition raise the identical exception (defense in depth: a host that gives the chat-client session factory the profile has the seed refused before any session is created); a streamed request passes through otherwise unchanged. The unit also builds the capability profile of an Ollama composition, declaring the 32-bit seed range and any output-token and temperature ceilings the host gives. */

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

    // Stamps Core's catalog observation, and prepares calls against Core's capability profile.
    dependency OllamaCallMetadataChatClient to AgentKitCore_ProviderCallMetadata::ProviderCallMetadata;
    dependency OllamaCallMetadataChatClient to AgentKitCore_ProviderCallOptions::ProviderCallOptions;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency OllamaCallMetadataChatClient to OtsDependencies::MicrosoftExtensionsAIAbstractions;

    // Relies on the OllamaSharp runtime OTS item for the installed-model listing.
    dependency OllamaCallMetadataChatClient to OtsDependencies::OllamaSharp;
}
