package AgentKitCore_ProviderCallOptions {
    private import SoftwareItemMetadata::*;
    private import ScalarValues::*;

    enum def ProviderCallOption {
        doc /* One per-call option an adapter may or may not honor. */
        enum MaxOutputTokens;
        enum Temperature;
        enum Seed;
        enum JsonResponse;
        enum JsonSchemaResponse;
        enum MaxToolTurns;
        enum MaxAiCredits;
    }

    part def ProviderCallOptions {
        doc /* The per-call options a caller may ask of a provider adapter - a token ceiling, temperature, seed, reply shape, tool-turn ceiling and credit ceiling - together with the declaration of the options an adapter honors and the value limits it honors them within (a lowest and highest seed, a lowest AI-credit ceiling), which is what lets a call asking for an option the adapter does not honor, or for a value outside its limits, be refused, with a typed exception naming the options and no value and never narrowing the value, before anything is sent rather than silently ignored. The declaration is checked from the factory, before any session exists, and again from the session. Free text is the default reply shape and is not an option. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Core/ProviderCallOptions.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Core.Tests/ProviderCallOptionsTests.cs");
            designFiles = ("docs/design/agent-kit-core/provider-call-options.md");
            verificationFiles = ("docs/verification/agent-kit-core/provider-call-options.md");
            requirementFiles = ("docs/reqstream/agent-kit-core/provider-call-options.yaml");
        }

        attribute maxOutputTokens : Integer [0..1];
        attribute temperature : Real [0..1];
        attribute seed : Integer [0..1];
        attribute maxToolTurns : Integer [0..1];
        attribute maxAiCredits : Real [0..1];
        attribute minSeed : Integer;
        attribute maxSeed : Integer;
        attribute minAiCredits : Real;
    }
}
