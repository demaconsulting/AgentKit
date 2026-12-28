package AgentKitCore_StructuredOutputSchema {
    private import SoftwareItemMetadata::*;

    part def StructuredOutputSchema {
        doc /* Derives from a .NET type, with System.Text.Json's schema exporter over strict serializer options, the strict JSON schema a structured reply is checked against - objects closed, every property required, nullable values as type unions, enumerations by name, descriptions carried, dialect keywords removed - refuses before anything is sent the constructs outside that subset (recursion, dictionaries, polymorphism, unions, untyped values, a non-object or nullable root), and sanitizes the schema name. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Core/StructuredOutputSchema.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Core.Tests/StructuredOutputSchemaTests.cs");
            designFiles = ("docs/design/agent-kit-core/structured-output-schema.md");
            verificationFiles = ("docs/verification/agent-kit-core/structured-output-schema.md");
            requirementFiles = ("docs/reqstream/agent-kit-core/structured-output-schema.yaml");
        }
    }
}
