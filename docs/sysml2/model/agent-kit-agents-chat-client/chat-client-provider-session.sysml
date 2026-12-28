package AgentKitAgentsChatClient_ChatClientProviderSession {
    private import SoftwareItemMetadata::*;

    part def ChatClientProviderSession {
        doc /* Carries one AgentKit Core session over any Microsoft.Extensions.AI IChatClient, seeding a message list from the instructions, tools and history a rotation supplies, resending the accumulated conversation on every turn, recording tool calls and results as paired transcript entries, and reporting the provider's own input-token count against an optional window supplied at construction - zero until the first turn, and no compaction when there is no window. It prepares per-call options against the capability profile the host declared on the factory, forwarding the output-token ceiling, temperature, seed and JSON or JSON-schema response (a schema always strict, under the key the OpenAI-compatible mapping reads) only when the profile declares them and within its limits, and refuses any other before a request is made. It places no tool definition on any request of a session built with no tools, refuses a provider that reports no usage when usage is required (the default for a finite window), retiring itself because the provider has by then completed the turn, and otherwise records it as not reported, retires itself on any other failure recording a turn the provider completed so that no later send repeats its work, and returns with every turn metadata describing the call: the requested model, the model that answered as the last response reported it, any genuine model version, any catalog observation, the finish reason, and the options requested and sent. */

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

    // Prepares each call's options against the profile and describes the call in Core's metadata.
    dependency ChatClientProviderSession to AgentKitCore_ProviderCallOptions::ProviderCallOptions;
    dependency ChatClientProviderSession to AgentKitCore_ProviderCallMetadata::ProviderCallMetadata;
}
