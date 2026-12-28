package AgentKitCore_ProviderCallMetadata {
    private import SoftwareItemMetadata::*;
    private import AgentKitCore_ProviderCallOptions::*;
    private import ScalarValues::*;

    enum def StructuredOutputMode {
        doc /* How a call's structured output was enforced: not asked for, stated in the instructions only, or requested of the provider as well. */

        enum None;
        enum Prompt;
        enum Native;
    }

    part def ProviderCatalogObservation {
        doc /* What a model catalog said about a model at one moment: the catalog's name for it, the digest it listed, when it was read and whether the observation came from a cache. It is a separate fact from the model that answered a call and from its version. */

        attribute modelId : String;
        attribute digest : String;
        attribute observedAt : String;
        attribute fromCache : Boolean;
    }

    part def ProviderCallMetadata {
        doc /* The record of what one call to a provider did, kept so the call can be audited: the provider; the requested model, the model that answered, a genuinely reported revision, the model the runtime selected for the session and a separate catalog observation, none substituted for another; the tokens, the finish reason exactly as reported, the timing, the options requested and the options sent, the session's configured AI-credit ceiling and how structured output was enforced. Every fact the provider did not reveal is explicitly not reported rather than guessed, a token figure is a complete total or absent rather than a partial sum or zero, and the record carries no message text so it can be logged without carrying untrusted text. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Core/ProviderCallMetadata.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Core.Tests/ProviderCallMetadataTests.cs");
            designFiles = ("docs/design/agent-kit-core/provider-call-metadata.md");
            verificationFiles = ("docs/verification/agent-kit-core/provider-call-metadata.md");
            requirementFiles = ("docs/reqstream/agent-kit-core/provider-call-metadata.yaml");
        }

        attribute provider : String;
        attribute requestedModelId : String [0..1];
        attribute modelId : String [0..1];
        attribute modelVersion : String [0..1];
        attribute sessionSelectedModelId : String [0..1];
        attribute runtimeVersion : String [0..1];
        attribute inputTokens : Integer [0..1];
        attribute outputTokens : Integer [0..1];
        attribute finishReason : String [0..1];
        attribute startedAt : String [0..1];
        attribute durationSeconds : Real [0..1];
        attribute configuredSessionMaxAiCredits : Real [0..1];
        attribute structuredOutput : StructuredOutputMode;
        part catalogObservation : ProviderCatalogObservation [0..1];
    }

    // RequestedOptions and SentOptions are options records.
    dependency ProviderCallMetadata to ProviderCallOptions;
}
