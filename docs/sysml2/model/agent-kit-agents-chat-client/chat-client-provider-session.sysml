package AgentKitAgentsChatClient_ChatClientProviderSession {
    private import SoftwareItemMetadata::*;

    part def ChatClientProviderSession {
        doc /* Carries one AgentKit Core session over any Microsoft.Extensions.AI IChatClient, seeding a message list from the instructions, tools and history a rotation supplies, resending the accumulated conversation on every turn, recording tool calls and results as paired transcript entries, and reporting the provider's own input-token count against an optional window supplied at construction - zero until the first turn, and no compaction when there is no window. It forwards per-call options (output-token ceiling, temperature, seed, JSON and JSON-schema responses) only when the factory declared the client honors them and refuses any other before a request is made, places no tool definition on any request of a session built with no tools, treats a provider that reports no usage as not reported unless the host required usage, and returns with every turn metadata describing the call. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Agents.ChatClient/ChatClientProviderSession.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Agents.ChatClient.Tests/ChatClientProviderSessionTests.cs", "test/DemaConsulting.AgentKit.Agents.ChatClient.Tests/ChatClientProviderSessionCallTests.cs");
            designFiles = ("docs/design/agent-kit-agents-chat-client/chat-client-provider-session.md");
            verificationFiles = ("docs/verification/agent-kit-agents-chat-client/chat-client-provider-session.md");
            requirementFiles = ("docs/reqstream/agent-kit-agents-chat-client/chat-client-provider-session.yaml");
        }
    }

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency ChatClientProviderSession to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
