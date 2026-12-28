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
    }

    part def ProviderCallOptions {
        doc /* The per-call options a caller may ask of a provider adapter - a token ceiling, temperature, seed, reply shape (the Microsoft.Extensions.AI response format) and tool-turn ceiling - together with the capability profile an adapter declares for the options it honors and the inclusive value limits it honors them within (a lowest and highest seed, a highest output-token ceiling and a highest temperature). One preparation validates every value and the response format, clones a schema, defaults an unnamed schema to the name response, and refuses, with a typed exception naming the options and no value and never narrowing a value, an option the adapter does not honor or a value outside its limits, before anything is sent rather than silently ignored. The profile is declared, never inferred from a provider name, is checked from the factory before any session exists, and again from the session. Free text is the default reply shape and is not an option. */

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
        attribute minSeed : Integer;
        attribute maxSeed : Integer;
        attribute maxOutputTokensLimit : Integer [0..1];
        attribute maxTemperatureLimit : Real [0..1];
    }
}
