package AgentKitCore_StructuredOutputValidation {
    private import SoftwareItemMetadata::*;
    private import AgentKitCore_StructuredOutput::*;
    private import AgentKitCore_StructuredOutputContract::*;

    part def StructuredOutputValidation {
        doc /* Reads a model's reply through the strict contract - strict System.Text.Json deserialization of the whole reply is the single gate - and reports a failure as one located error (sanitized path, one-based line and byte column) with fixed text, then runs an optional bounded business-rule check, composing the fixed correction message, without ever placing text from the reply or the input in an error or a message. Work and output are bounded: a reply over 1,048,576 characters is refused before it is deserialized, at most twenty rule messages are taken from at most 1,000 inspected entries, a longer list being refused, and the correction describes at most 4,000 characters of errors. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Core/StructuredOutputValidation.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Core.Tests/StructuredOutputValidationTests.cs");
            designFiles = ("docs/design/agent-kit-core/structured-output-validation.md");
            verificationFiles = ("docs/verification/agent-kit-core/structured-output-validation.md");
            requirementFiles = ("docs/reqstream/agent-kit-core/structured-output-validation.yaml");
        }
    }

    // The errors it reports are the StructuredOutput error type.
    dependency StructuredOutputValidation to StructuredOutput;

    // The reply is read with the strict metadata and safe names this unit builds.
    dependency StructuredOutputValidation to StructuredOutputContract;
}
