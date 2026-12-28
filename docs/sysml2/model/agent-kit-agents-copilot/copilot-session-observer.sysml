package AgentKitAgentsCopilot_CopilotSessionObserver {
    private import SoftwareItemMetadata::*;

    part def CopilotSessionObserver {
        doc /* Watches one Copilot session's event stream, which is the only place a Copilot turn reveals what it did: holds the latest usage reading as cumulative session state, and the model and runtime version the session started with, rather than clearing them each turn; captures each turn in a capture of its own, opened when the turn begins and closed into an immutable record when it ends, so that nothing a turn reported can reach the next turn and an event arriving while no turn is open is dropped - the record holds the turn's tool calls, results and assistant messages in arrival order, the runtime's last session error so a silent turn can name its cause, whether usage was reported, and the tokens its model calls reported (summed, and absent when any call omitted a counter) with the model, finish reason and returned model of the last call (a model the last call omits is absent, not an earlier call's) - while skipping every event a nested agent reports, and records whether the runtime compacted, truncated, cleared or rewound the history AgentKit asked it not to. Guarded by one lock because events arrive on a background thread. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Agents.Copilot/CopilotSessionObserver.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Agents.Copilot.Tests/CopilotSessionObserverTests.cs");
            designFiles = ("docs/design/agent-kit-agents-copilot/copilot-session-observer.md");
            verificationFiles = ("docs/verification/agent-kit-agents-copilot/copilot-session-observer.md");
            requirementFiles = ("docs/reqstream/agent-kit-agents-copilot/copilot-session-observer.yaml");
        }
    }

    // Relies on the Microsoft.Copilot.SDK runtime OTS item.
    dependency CopilotSessionObserver to OtsDependencies::MicrosoftCopilotSDK;
}
