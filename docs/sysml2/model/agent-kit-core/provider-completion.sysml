package AgentKitCore_ProviderCompletion {
    private import SoftwareItemMetadata::*;
    private import AgentKitCore_ProviderSession::*;
    private import AgentKitCore_ProviderCallOptions::*;
    private import AgentKitCore_ProviderCallMetadata::*;
    private import AgentKitCore_StructuredOutput::*;
    private import AgentKitCore_StructuredOutputContract::*;
    private import AgentKitCore_StructuredOutputValidation::*;

    part def ProviderCompletion {
        doc /* Single, tool-free model calls over any provider session factory, built for untrusted input: a session is created with an empty tool list and no history, the input is sent once as the user message and never as part of the instructions, and the session is always disposed. Options are prepared once against the factory's declaration before any session is created, and again against the session's as defense in depth, so a refused call creates no session and sends nothing; the result carries the call's metadata. The typed form builds the strict contract, states its schema in the trusted instructions, asks a provider whose factory declares native schema support to enforce it (chosen from the declaration), and reads the reply as a validated object, correcting an invalid reply in the same session a bounded number of times with a bounded message that holds no text from the input or the reply. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Core/ProviderCompletion.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Core.Tests/ProviderCompletionTests.cs", "test/DemaConsulting.AgentKit.Core.Tests/ProviderCompletionStructuredTests.cs", "test/DemaConsulting.AgentKit.Core.Tests/CompletionTestDoubles.cs");
            designFiles = ("docs/design/agent-kit-core/provider-completion.md");
            verificationFiles = ("docs/verification/agent-kit-core/provider-completion.md");
            requirementFiles = ("docs/reqstream/agent-kit-core/provider-completion.yaml");
        }
    }

    // Creates a session from a seed, sends through it, and reads the turn it returns.
    dependency ProviderCompletion to ProviderSession;

    // Prepares the options once, with their limits, against the factory's capabilities before any session
    // exists (the session prepares them again against its own), and supplies the schema response format.
    dependency ProviderCompletion to ProviderCallOptions;

    // Returns each call's metadata and stamps the structured-output mode on every attempt.
    dependency ProviderCompletion to ProviderCallMetadata;

    // Uses the structured-output options, attempt and result types, the strict contract and the reply
    // validation with its fixed correction text.
    dependency ProviderCompletion to StructuredOutput;
    dependency ProviderCompletion to StructuredOutputContract;
    dependency ProviderCompletion to StructuredOutputValidation;
}
