package AgentKitCore_StructuredOutput {
    private import SoftwareItemMetadata::*;
    private import AgentKitCore_ProviderCallMetadata::*;

    part def StructuredOutput {
        doc /* The public types of a structured completion - the enforcement preference, the located error kinds and errors that never quote the reply, the recorded attempt, the completion result, the options a caller states (correction budget, preference, business-rule check, serializer options and schema name) and the exception raised, with a fixed message holding counts only, when no reply within the allowed corrections was valid. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Core/StructuredOutput.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Core.Tests/ProviderCompletionStructuredTests.cs", "test/DemaConsulting.AgentKit.Core.Tests/StructuredOutputValidationTests.cs");
            designFiles = ("docs/design/agent-kit-core/structured-output.md");
            verificationFiles = ("docs/verification/agent-kit-core/structured-output.md");
            requirementFiles = ("docs/reqstream/agent-kit-core/structured-output.yaml");
        }
    }

    // Every attempt records the metadata of the call that produced the reply.
    dependency StructuredOutput to ProviderCallMetadata;
}
