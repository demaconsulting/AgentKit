package AgentKitCore_ProviderCallMetadata {
    private import SoftwareItemMetadata::*;
    private import AgentKitCore_ProviderCallOptions::*;
    private import ScalarValues::*;

    enum def ProviderFinishReason {
        doc /* Why a call's reply ended, or that the provider did not say. */

        enum NotReported;
        enum Stop;
        enum Length;
        enum ContentFilter;
        enum ToolCalls;
        enum Error;
        enum Other;
    }

    enum def StructuredOutputMode {
        doc /* How a call's structured output was enforced: not asked for, stated in the instructions only, or enforced by the provider as well. */

        enum None;
        enum Prompt;
        enum Native;
    }

    part def ProviderCallMetadata {
        doc /* The record of what one call to a provider did, kept so the call can be audited: the provider, the model and version where revealed, the tokens, the finish reason, the timing, the options the call actually ran with and how structured output was enforced. Every fact the provider did not reveal is explicitly not reported rather than guessed, token counts are absent rather than zero, and the record carries no message text so it can be logged without carrying untrusted text. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Core/ProviderCallMetadata.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Core.Tests/ProviderCallMetadataTests.cs");
            designFiles = ("docs/design/agent-kit-core/provider-call-metadata.md");
            verificationFiles = ("docs/verification/agent-kit-core/provider-call-metadata.md");
            requirementFiles = ("docs/reqstream/agent-kit-core/provider-call-metadata.yaml");
        }

        attribute provider : String;
        attribute modelId : String [0..1];
        attribute modelVersion : String [0..1];
        attribute runtimeVersion : String [0..1];
        attribute inputTokens : Integer [0..1];
        attribute outputTokens : Integer [0..1];
        attribute finishReason : ProviderFinishReason;
        attribute rawFinishReason : String [0..1];
        attribute startedAt : String;
        attribute durationSeconds : Real;
        attribute structuredOutput : StructuredOutputMode;
    }

    // EffectiveOptions is the options record the call actually ran with.
    dependency ProviderCallMetadata to ProviderCallOptions;
}
