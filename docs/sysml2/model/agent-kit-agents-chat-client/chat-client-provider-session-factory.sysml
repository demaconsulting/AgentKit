package AgentKitAgentsChatClient_ChatClientProviderSessionFactory {
    private import SoftwareItemMetadata::*;

    part def ChatClientProviderSessionFactory {
        doc /* Creates ChatClientProviderSession instances from a seed - once at the start of a conversation and again at every rotation - holding the chat client and the optional context window the application stated once where it configured its provider, and never disposing that client. A factory with no window creates sessions that perform no compaction. It declares which per-call options the client honors (a default set the host can narrow or widen, with the 32-bit seed range added for an Ollama client), readable without a session so a one-shot call is refused before any session is created, names the provider from the client's metadata, and requires usage by default whenever a finite window is stated (the host can opt out, and then the session never rotates). A model selection whose context window differs from a stated window is refused, so a session accounts against the window the provider runs at. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Agents.ChatClient/ChatClientProviderSessionFactory.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Agents.ChatClient.Tests/ChatClientProviderSessionFactoryTests.cs", "test/DemaConsulting.AgentKit.Agents.ChatClient.Tests/ChatClientProviderSessionCallTests.cs");
            designFiles = ("docs/design/agent-kit-agents-chat-client/chat-client-provider-session-factory.md");
            verificationFiles = ("docs/verification/agent-kit-agents-chat-client/chat-client-provider-session-factory.md");
            requirementFiles = ("docs/reqstream/agent-kit-agents-chat-client/chat-client-provider-session-factory.yaml");
        }
    }

    // A supplied model selection is applied to every request each session sends through Core's
    // settings decorator.
    dependency ChatClientProviderSessionFactory to AgentKitCore_ModelSettingsChatClient::ModelSettingsChatClient;

    // Relies on the Microsoft.Extensions.AI runtime OTS item.
    dependency ChatClientProviderSessionFactory to OtsDependencies::MicrosoftExtensionsAI;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency ChatClientProviderSessionFactory to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
