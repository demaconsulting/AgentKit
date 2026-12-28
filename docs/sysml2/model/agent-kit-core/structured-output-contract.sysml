package AgentKitCore_StructuredOutputContract {
    private import SoftwareItemMetadata::*;
    private import AgentKitCore_ProviderCallOptions::*;

    part def StructuredOutputContract {
        doc /* Builds, from a .NET type and strict serializer options, the single contract a structured reply is checked against: a copy of the caller's options with unmapped members disallowed, every settable member required and numbers and enumerations strict, the strict JSON schema derived from those same options by the library schema exporter and cloned so it outlives its backing document, and the member names safe to quote; refuses before anything is sent a non-object root, extension data and serialization-only members; and applies the one schema-name rule. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Core/StructuredOutputContract.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Core.Tests/StructuredOutputContractTests.cs");
            designFiles = ("docs/design/agent-kit-core/structured-output-contract.md");
            verificationFiles = ("docs/verification/agent-kit-core/structured-output-contract.md");
            requirementFiles = ("docs/reqstream/agent-kit-core/structured-output-contract.yaml");
        }
    }

    // The one schema-name rule is defined with the capabilities preparation.
    dependency StructuredOutputContract to ProviderCallOptions;
}
