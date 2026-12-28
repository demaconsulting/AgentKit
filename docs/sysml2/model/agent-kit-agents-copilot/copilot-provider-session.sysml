package AgentKitAgentsCopilot_CopilotProviderSession {
    private import SoftwareItemMetadata::*;

    part def CopilotProviderSession {
        doc /* Carries one AgentKit Core session over one GitHub Copilot session: sends each message as a single turn, carries the seeded conversation record ahead of the first message it sends so a rotation costs no extra request and the record travels on the conversation channel rather than the system one, records the turn's tool calls and results as pairs carrying the runtime's own call identifiers, reports the occupancy, the limit and the conversation split exactly as the runtime reported them rather than from any figure the application supplied - lowered by a host-stated ceiling where one is smaller, never raised - declares the per-call options the runtime honors - only the tool-turn limit, and only on a runtime version verified to honor it, never the AI-credit ceiling, which is the SDK session's and so a session-creation option of its factory - as the one profile instance its factory declared - and refuses every other option before anything is sent (a one-call completion refuses earlier, from the factory's declaration, before any session is created), returns with each turn metadata stating only what the runtime reported during that turn, so a call's metadata holds only that call's facts even when the call reported nothing (the model that answered, kept apart from the requested model and the model the session selected at start, with no model version; tokens, null unless every call reported them; the finish reason as the runtime reported it; runtime version; timing; the options requested and sent; and the AI-credit ceiling the session was created with, reported separately on every call as the configured session ceiling), refuses a turn the runtime answered without reporting usage or whose history the runtime rewrote behind AgentKit's back, accepts no further turn once the runtime has processed one this session could not record, and owns and releases its runtime session without ever disposing the client. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Agents.Copilot/CopilotProviderSession.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Agents.Copilot.Tests/CopilotProviderSessionTests.cs", "test/DemaConsulting.AgentKit.Agents.Copilot.Tests/CopilotProviderSessionCallTests.cs");
            designFiles = ("docs/design/agent-kit-agents-copilot/copilot-provider-session.md");
            verificationFiles = ("docs/verification/agent-kit-agents-copilot/copilot-provider-session.md");
            requirementFiles = ("docs/reqstream/agent-kit-agents-copilot/copilot-provider-session.yaml");
        }
    }

    // The refusals a session gives quote the runtime's error redacted with the runtime's sign-in, and
    // a turn's runtime or SDK failure is relayed as a redacted copy, so no token it knows reaches the
    // exception.
    dependency CopilotProviderSession to AgentKitAgentsCopilot_CopilotSignIn::CopilotSignIn;

    // Relies on the Microsoft.Copilot.SDK runtime OTS item.
    dependency CopilotProviderSession to OtsDependencies::MicrosoftCopilotSDK;
}
