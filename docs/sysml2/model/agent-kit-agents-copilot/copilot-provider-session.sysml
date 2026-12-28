package AgentKitAgentsCopilot_CopilotProviderSession {
    private import SoftwareItemMetadata::*;

    part def CopilotProviderSession {
        doc /* Carries one AgentKit Core session over one GitHub Copilot session: sends each message as a single turn, carries the seeded conversation record ahead of the first message it sends so a rotation costs no extra request and the record travels on the conversation channel rather than the system one, records the turn's tool calls and results as pairs carrying the runtime's own call identifiers, reports the occupancy, the limit and the conversation split exactly as the runtime reported them rather than from any figure the application supplied - lowered by a host-stated ceiling where one is smaller, never raised - declares the per-call options the runtime honors - the AI-credit limit, applied on the session just before the prompt and at least 30 as a limit of the declaration, and the tool-turn limit only on a runtime version verified to honor it - built by the same function as its factory's declaration - and refuses every other option before anything is sent (a one-call completion refuses earlier, from the factory's declaration, before any session is created), returns with each turn metadata stating only what the runtime reported (model, tokens, finish reason, runtime version, timing, options - including the credit ceiling an earlier call set on the session, which the SDK cannot clear), refuses a turn the runtime answered without reporting usage or whose history the runtime rewrote behind AgentKit's back, accepts no further turn once the runtime has processed one this session could not record, and owns and releases its runtime session without ever disposing the client. */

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
