package AgentKitCore_StructuredOutputValidation {
    private import SoftwareItemMetadata::*;
    private import AgentKitCore_StructuredOutput::*;
    private import AgentKitCore_StructuredOutputSchema::*;

    part def StructuredOutputValidation {
        doc /* Checks a model's reply against a strict schema in two gates - a schema-guided walk reporting every structural problem with its path, location and expectation, then strict System.Text.Json deserialization as the authoritative gate - and then an optional bounded business-rule check, composing the fixed correction message, without ever placing text from the reply or the input in an error or a message. Work and output are bounded: a reply over 1,048,576 characters is refused before it is parsed, the walk stops at twenty errors, and the correction describes at most 4,000 characters of them. */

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

    // The reply is walked against the schema this unit derives.
    dependency StructuredOutputValidation to StructuredOutputSchema;
}
