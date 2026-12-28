package AgentKitCore_ProviderSession {
    private import SoftwareItemMetadata::*;
    private import AgentKitCore_ProviderCallOptions::*;
    private import AgentKitCore_ProviderCallMetadata::*;

    part def ProviderSession {
        doc /* The whole interface between the compaction engine and a provider adapter: the seed a fresh session is created from, what one turn produced, the minimal disposable session contract - which also answers how much of its provider's window it occupies and out of how much - and the factory that produces a replacement session at every rotation. A turn also carries call metadata, and the session declares the per-call options it honors through default interface members that fail safe for an adapter written before options existed. The engine never touches a provider API directly. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Core/ProviderSession.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Core.Tests/ProviderSessionTests.cs", "test/DemaConsulting.AgentKit.Core.Tests/ProviderCallOptionsTests.cs", "test/DemaConsulting.AgentKit.Core.Tests/ProviderCallMetadataTests.cs");
            designFiles = ("docs/design/agent-kit-core/provider-session.md");
            verificationFiles = ("docs/verification/agent-kit-core/provider-session.md");
            requirementFiles = ("docs/reqstream/agent-kit-core/provider-session.yaml");
        }
    }

    // A session declares the options it honors and a turn carries the metadata of the call.
    dependency ProviderSession to ProviderCallOptions;
    dependency ProviderSession to ProviderCallMetadata;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency ProviderSession to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
