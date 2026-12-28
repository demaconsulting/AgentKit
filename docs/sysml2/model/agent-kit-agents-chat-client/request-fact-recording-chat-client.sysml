package AgentKitAgentsChatClient_RequestFactRecordingChatClient {
    private import SoftwareItemMetadata::*;

    part def RequestFactRecordingChatClient {
        doc /* Records, for each individual request a turn makes, the facts that request reported - input and output tokens, model identifier, finish reason, stamped model version and catalog observation - as one immutable record appended to the per-turn capture the request's options carry, so a session reads occupancy as the last request's prompt rather than as the usage a tool-calling loop sums across every request it made. It holds no state of its own and forwards the options without the capture's key. The unit also owns the capture (an ordered list of the turn's per-request records, with the usage summed only where every request reported each counter) and the record type. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Agents.ChatClient/RequestFactRecordingChatClient.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Agents.ChatClient.Tests/RequestFactRecordingChatClientTests.cs");
            designFiles = ("docs/design/agent-kit-agents-chat-client/request-fact-recording-chat-client.md");
            verificationFiles = ("docs/verification/agent-kit-agents-chat-client/request-fact-recording-chat-client.md");
            requirementFiles = ("docs/reqstream/agent-kit-agents-chat-client/request-fact-recording-chat-client.yaml");
        }
    }

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency RequestFactRecordingChatClient to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
