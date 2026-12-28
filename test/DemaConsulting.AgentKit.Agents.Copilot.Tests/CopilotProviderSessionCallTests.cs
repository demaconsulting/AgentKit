using System.Text.Json;
using DemaConsulting.AgentKit.Core;
using Microsoft.Copilot;

namespace DemaConsulting.AgentKit.Agents.Copilot.Tests;

/// <summary>
///     Unit tests for what a <see cref="CopilotProviderSession"/> offers a single tool-free call: the
///     per-call options it honors and the ones it refuses before anything is sent, the credit limit and
///     tool-turn limit it passes to the runtime, the metadata it reports for the call, and the
///     structured-output mode it runs in.
/// </summary>
/// <remarks>
///     Every session is opened through <see cref="CopilotProviderSessionFactory"/> over a fake channel,
///     which records the order of its operations, so "nothing was sent" and "the limit was set before the
///     prompt" are assertions about what the runtime was actually asked. No runtime is started and no
///     credential is used.
/// </remarks>
public class CopilotProviderSessionCallTests
{
    /// <summary>
    ///     The runtime version the sessions under test report.
    /// </summary>
    private const string RuntimeVersion = "1.0.129";

    /// <summary>
    ///     Proves a runtime not verified to honor the tool-turn limit declares only the credit limit: an
    ///     option the runtime could ignore is never offered.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Capabilities_UnverifiedRuntime_DeclaresOnlyMaxAiCredits()
    {
        // Arrange / Act
        await using var session = await OpenAsync(Runtime(Turn()));

        // Assert
        Assert.Equal(CopilotModelCatalog.ProviderId, session.Capabilities.Provider);
        Assert.Equal([ProviderCallOption.MaxAiCredits], session.Capabilities.Supported.Order());
    }

    /// <summary>
    ///     Proves a runtime verified to honor the tool-turn limit declares it as well.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Capabilities_VerifiedRuntime_AlsoDeclaresMaxToolTurns()
    {
        // Arrange / Act
        await using var session = await OpenAsync(Runtime(Turn()), honorsMaxToolTurns: true);

        // Assert
        Assert.True(session.Capabilities.Supports(ProviderCallOption.MaxAiCredits));
        Assert.True(session.Capabilities.Supports(ProviderCallOption.MaxToolTurns));
        Assert.False(session.Capabilities.Supports(ProviderCallOption.MaxOutputTokens));
    }

    /// <summary>
    ///     Proves the factory derives the tool-turn capability from the runtime's version through the
    ///     gate, and fails closed for a version the gate does not verify, an unknown version, and an
    ///     unset gate.
    /// </summary>
    [Fact]
    public void CopilotCli_HonorsMaxToolTurns_FailsClosedBelowUnknownOrUnsetGate()
    {
        // Arrange
        var gate = new Version(1, 0, 129);

        // Assert
        Assert.True(CopilotCli.HonorsMaxToolTurns("1.0.129", gate));
        Assert.True(CopilotCli.HonorsMaxToolTurns("1.0.130", gate));
        Assert.True(CopilotCli.HonorsMaxToolTurns("1.1.0", gate));
        Assert.False(CopilotCli.HonorsMaxToolTurns("1.0.128", gate));
        Assert.False(CopilotCli.HonorsMaxToolTurns("1.0.114", gate));
        Assert.False(CopilotCli.HonorsMaxToolTurns(string.Empty, gate));
        Assert.False(CopilotCli.HonorsMaxToolTurns(null, gate));
        Assert.False(CopilotCli.HonorsMaxToolTurns("not a version", gate));
        Assert.False(CopilotCli.HonorsMaxToolTurns("1.0.129", gate: null));
    }

    /// <summary>
    ///     Proves the gate shipped in the package is the first version the live probe verified, and that
    ///     the CLI the probe found ignoring the limit is below it.
    /// </summary>
    [Fact]
    public void CopilotCli_MaxToolTurnsMinimumVersion_IsTheVerifiedVersion_AndExcludesTheCliThatIgnoredIt()
    {
        // Assert
        Assert.Equal(new Version(1, 0, 129), CopilotCli.MaxToolTurnsMinimumVersion);
        Assert.False(CopilotCli.HonorsMaxToolTurns("1.0.114"));
        Assert.True(CopilotCli.HonorsMaxToolTurns("1.0.129"));
    }

    /// <summary>
    ///     Proves each option the Copilot SDK has no setting for is refused with the typed exception
    ///     before anything is sent — not dropped — and that the refusal leaves the session usable.
    /// </summary>
    /// <param name="option">The option under test.</param>
    [Theory]
    [InlineData(ProviderCallOption.MaxOutputTokens)]
    [InlineData(ProviderCallOption.Temperature)]
    [InlineData(ProviderCallOption.Seed)]
    [InlineData(ProviderCallOption.JsonResponse)]
    [InlineData(ProviderCallOption.JsonSchemaResponse)]
    public async Task CopilotProviderSession_Send_OptionTheSdkCannotSet_IsRefusedBeforeAnythingIsSent(ProviderCallOption option)
    {
        // Arrange
        var runtime = Runtime(Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("ok")));
        await using var session = await OpenAsync(runtime, honorsMaxToolTurns: true);
        var channel = runtime.Channels[0];

        // Act
        var failure = await Assert.ThrowsAsync<ProviderOptionNotSupportedException>(
            () => session.SendAsync("question", OptionsFor(option), TestContext.Current.CancellationToken));

        // Assert: named, nothing sent, nothing asked of the runtime, and the session still answers
        Assert.Equal(CopilotModelCatalog.ProviderId, failure.Provider);
        Assert.Equal([option], failure.Options);
        Assert.Empty(channel.Prompts);
        Assert.Empty(channel.Operations);
        var turn = await session.SendAsync("question", TestContext.Current.CancellationToken);
        Assert.Equal("ok", turn.ResponseText);
    }

    /// <summary>
    ///     Proves an unsupported option reaches the caller of the high-level API as the typed refusal
    ///     from the factory's declaration alone: no runtime session is created (no create RPC, no
    ///     channel), nothing is prompted, and nothing is asked of the runtime. Covers every option
    ///     Copilot cannot honor, including the tool-turn limit on a runtime that is not verified.
    /// </summary>
    /// <param name="option">The option under test.</param>
    [Theory]
    [InlineData(ProviderCallOption.MaxOutputTokens)]
    [InlineData(ProviderCallOption.Temperature)]
    [InlineData(ProviderCallOption.Seed)]
    [InlineData(ProviderCallOption.JsonResponse)]
    [InlineData(ProviderCallOption.JsonSchemaResponse)]
    [InlineData(ProviderCallOption.MaxToolTurns)]
    public async Task ProviderCompletion_CompleteAsync_OnCopilot_UnsupportedOption_CreatesNoSessionAndSendsNothing(ProviderCallOption option)
    {
        // Arrange: a factory on an unverified runtime
        var runtime = Runtime(Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("ok")));
        var factory = new CopilotProviderSessionFactory(runtime.Opener, model: null);

        // Act
        var failure = await Assert.ThrowsAsync<ProviderOptionNotSupportedException>(() => factory.CompleteAsync(
            "instructions",
            "input",
            OptionsFor(option),
            TestContext.Current.CancellationToken));

        // Assert: the option is named, and no model session was ever created or asked anything
        Assert.Equal([option], failure.Options);
        Assert.Empty(runtime.Configs);
        Assert.Empty(runtime.Channels);
    }

    /// <summary>
    ///     Proves several unsupported options are all named, again with no session created.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsync_OnCopilot_SeveralUnsupportedOptions_AreAllNamedAndCreateNoSession()
    {
        // Arrange
        var runtime = Runtime(Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("ok")));
        var factory = new CopilotProviderSessionFactory(runtime.Opener, model: null);

        // Act
        var failure = await Assert.ThrowsAsync<ProviderOptionNotSupportedException>(() => factory.CompleteAsync(
            "instructions",
            "input",
            new ProviderCallOptions { Temperature = 0f, Seed = 7 },
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            [ProviderCallOption.Temperature, ProviderCallOption.Seed],
            failure.Options.Order());
        Assert.Empty(runtime.Configs);
        Assert.Empty(runtime.Channels);
    }

    /// <summary>
    ///     Proves an AI-credit ceiling below the runtime's minimum is refused from the factory's
    ///     declaration, naming the minimum, before any session is created.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsync_OnCopilot_MaxAiCreditsBelowTheMinimum_CreatesNoSession()
    {
        // Arrange
        var runtime = Runtime(Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("ok")));
        var factory = new CopilotProviderSessionFactory(runtime.Opener, model: null);

        // Act
        var failure = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => factory.CompleteAsync(
            "instructions",
            "input",
            new ProviderCallOptions { MaxAiCredits = 29.9 },
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Contains("30", failure.Message, StringComparison.Ordinal);
        Assert.Empty(runtime.Configs);
        Assert.Empty(runtime.Channels);
    }

    /// <summary>
    ///     Proves the options Copilot does honor are not refused by the preflight: each call creates
    ///     exactly one session and sends exactly once.
    /// </summary>
    /// <param name="verified">Whether the runtime is verified to honor the tool-turn limit.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProviderCompletion_CompleteAsync_OnCopilot_SupportedOptions_CreateExactlyOneSession(bool verified)
    {
        // Arrange
        var runtime = Runtime(Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("ok")));
        var factory = new CopilotProviderSessionFactory(
            runtime.Opener,
            model: null,
            runtimeVersion: RuntimeVersion,
            honorsMaxToolTurns: verified);
        var options = verified
            ? new ProviderCallOptions { MaxAiCredits = 30, MaxToolTurns = 2 }
            : new ProviderCallOptions { MaxAiCredits = 30 };

        // Act
        var result = await factory.CompleteAsync(
            "instructions",
            "input",
            options,
            TestContext.Current.CancellationToken);

        // Assert: one session, one prompt, and the answer came back
        Assert.Equal("ok", result.Text);
        Assert.Single(runtime.Configs);
        Assert.Single(Assert.Single(runtime.Channels).Prompts);
    }

    /// <summary>
    ///     Proves the tool-turn limit is refused before anything is sent on a runtime that is not verified
    ///     to honor it, rather than being sent to a runtime that would ignore it.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Send_MaxToolTurns_OnAnUnverifiedRuntime_IsRefusedBeforeAnythingIsSent()
    {
        // Arrange
        var runtime = Runtime(Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("ok")));
        await using var session = await OpenAsync(runtime);

        // Act
        var failure = await Assert.ThrowsAsync<ProviderOptionNotSupportedException>(
            () => session.SendAsync("question", new ProviderCallOptions { MaxToolTurns = 1 }, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal([ProviderCallOption.MaxToolTurns], failure.Options);
        Assert.Empty(runtime.Channels[0].Operations);
    }

    /// <summary>
    ///     Proves a tool-turn limit reaches the runtime on the request itself, and that a call without
    ///     one sends none, so the session's own default is left in force.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Send_MaxToolTurns_TravelsOnTheRequest()
    {
        // Arrange
        var runtime = Runtime(
            Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("one")),
            Turn(CopilotEvents.Usage(200, 8000), CopilotEvents.Assistant("two")));
        await using var session = await OpenAsync(runtime, honorsMaxToolTurns: true);

        // Act
        await session.SendAsync("first", new ProviderCallOptions { MaxToolTurns = 3 }, TestContext.Current.CancellationToken);
        await session.SendAsync("second", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(3u, runtime.Channels[0].Messages[0].MaxToolTurns);
        Assert.Null(runtime.Channels[0].Messages[1].MaxToolTurns);
    }

    /// <summary>
    ///     Proves the credit limit is set on the session immediately before the prompt is sent — the SDK's
    ///     limit is the session's, so a per-call ceiling is applied on the session just in time — and that
    ///     a call without one touches no limit.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Send_MaxAiCredits_IsSetOnTheSessionBeforeThePromptIsSent()
    {
        // Arrange
        var runtime = Runtime(
            Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("one")),
            Turn(CopilotEvents.Usage(200, 8000), CopilotEvents.Assistant("two")));
        await using var session = await OpenAsync(runtime);

        // Act
        await session.SendAsync("first", new ProviderCallOptions { MaxAiCredits = 45.5 }, TestContext.Current.CancellationToken);
        await session.SendAsync("second", TestContext.Current.CancellationToken);

        // Assert
        var channel = runtime.Channels[0];
        Assert.Equal([45.5], channel.Limits);
        Assert.Equal(["limits", "send", "send"], channel.Operations);
    }

    /// <summary>
    ///     Proves the credit ceiling, which the SDK keeps on the session and never clears, is reported on
    ///     the effective options of every later call that ran under it, is replaced by a later call that
    ///     sets another, and is not claimed when the runtime refused it.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Send_MaxAiCredits_StaysTheSessionsCeilingAndIsReportedOnLaterCalls()
    {
        // Arrange: four turns; the third call's limit is refused by the runtime
        var runtime = Runtime(
            Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("one")),
            Turn(CopilotEvents.Usage(200, 8000), CopilotEvents.Assistant("two")),
            Turn(CopilotEvents.Usage(300, 8000), CopilotEvents.Assistant("three")),
            Turn(CopilotEvents.Usage(400, 8000), CopilotEvents.Assistant("four")));
        await using var session = await OpenAsync(runtime);
        var channel = runtime.Channels[0];

        // Act
        var first = await session.SendAsync("first", new ProviderCallOptions { MaxAiCredits = 45 }, TestContext.Current.CancellationToken);
        var second = await session.SendAsync("second", TestContext.Current.CancellationToken);
        var third = await session.SendAsync("third", new ProviderCallOptions { MaxAiCredits = 90 }, TestContext.Current.CancellationToken);
        channel.SetLimitsFailure = new InvalidOperationException("refused");
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.SendAsync("refused", new ProviderCallOptions { MaxAiCredits = 35 }, TestContext.Current.CancellationToken));
        channel.SetLimitsFailure = null;
        var fourth = await session.SendAsync("fourth", TestContext.Current.CancellationToken);

        // Assert: a call without the option reports the ceiling it actually ran under; a refused one is not claimed
        Assert.Equal(45, first.Metadata.EffectiveOptions.MaxAiCredits);
        Assert.Equal(45, second.Metadata.EffectiveOptions.MaxAiCredits);
        Assert.Equal(90, third.Metadata.EffectiveOptions.MaxAiCredits);
        Assert.Equal(90, fourth.Metadata.EffectiveOptions.MaxAiCredits);
        Assert.Equal([45, 90, 35], channel.Limits);
    }

    /// <summary>
    ///     Proves a session no call has set a ceiling on reports none.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Send_NoCeilingEverSet_ReportsNone()
    {
        // Arrange
        var runtime = Runtime(Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("one")));
        await using var session = await OpenAsync(runtime);

        // Act
        var turn = await session.SendAsync("first", TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(turn.Metadata.EffectiveOptions.MaxAiCredits);
    }

    /// <summary>
    ///     Proves a credit limit below the smallest the SDK documents is refused before anything is
    ///     asked of the runtime, naming the minimum, and the session stays usable.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Send_MaxAiCredits_BelowTheRuntimeMinimum_IsRefusedBeforeAnythingIsSent()
    {
        // Arrange
        var runtime = Runtime(Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("ok")));
        await using var session = await OpenAsync(runtime);

        // Act
        var failure = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => session.SendAsync("question", new ProviderCallOptions { MaxAiCredits = 29.9 }, TestContext.Current.CancellationToken));

        // Assert
        Assert.Contains("30", failure.Message, StringComparison.Ordinal);
        Assert.Empty(runtime.Channels[0].Operations);
        var turn = await session.SendAsync("question", TestContext.Current.CancellationToken);
        Assert.Equal("ok", turn.ResponseText);
    }

    /// <summary>
    ///     Proves a runtime that refuses the credit limit fails the call before the prompt is sent, and
    ///     that the session is left exactly as it was: the seeded record has not been consumed, so the next
    ///     call still carries it.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Send_MaxAiCredits_RefusedByTheRuntime_SendsNothingAndKeepsTheSession()
    {
        // Arrange: a seeded record that rides the first message
        var runtime = Runtime(Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("ok")));
        var seed = new ProviderSessionSeed(
            null,
            [],
            [TranscriptEntry.User("an earlier question")]);
        await using var session = await OpenAsync(runtime, seed);
        var channel = runtime.Channels[0];
        channel.SetLimitsFailure = new InvalidOperationException("the limit is below what the session has used");

        // Act
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.SendAsync("question", new ProviderCallOptions { MaxAiCredits = 40 }, TestContext.Current.CancellationToken));
        channel.SetLimitsFailure = null;
        var turn = await session.SendAsync("question", TestContext.Current.CancellationToken);

        // Assert: nothing was sent by the failed call, the session was not retired, and the record is intact
        Assert.Contains("below what the session has used", failure.Message, StringComparison.Ordinal);
        Assert.Equal(["limits", "send"], channel.Operations);
        Assert.Equal("ok", turn.ResponseText);
        Assert.Contains("an earlier question", Assert.Single(channel.Prompts), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a failure setting the credit limit is relayed redacted, as every runtime failure is: the
    ///     text of an RPC error can quote a token.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Send_MaxAiCredits_FailureQuotingASecret_IsRedacted()
    {
        // Arrange
        const string secret = "s3cr3t-provider-xyz";
        var runtime = Runtime(Turn());
        var factory = new CopilotProviderSessionFactory(runtime.Opener, model: null, signIn: CopilotSignInTests.PlanKnowing(secret));
        await using var session = Assert.IsType<CopilotProviderSession>(
            await factory.CreateAsync(new ProviderSessionSeed(null, [], []), TestContext.Current.CancellationToken));
        runtime.Channels[0].SetLimitsFailure = new InvalidOperationException($"refused with {secret}");

        // Act
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.SendAsync("question", new ProviderCallOptions { MaxAiCredits = 40 }, TestContext.Current.CancellationToken));

        // Assert
        SecretAssert.NoSecret(failure, secret);
    }

    /// <summary>
    ///     Proves a call reports what the runtime revealed: the provider, the model it used, the runtime's
    ///     version, tokens summed over the turn's model calls, the finish reason of the last call, when it
    ///     started and how long it took, and the options it ran with.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Send_ReportsTheCallMetadata()
    {
        // Arrange: a tool loop of two model calls, the second finishing the turn
        var runtime = Runtime(Turn(
            CopilotEvents.Usage(900, 8000),
            CopilotEvents.AssistantUsage(1000, 20, model: "gpt-test", finishReason: "tool_calls"),
            CopilotEvents.AssistantUsage(1500, 30, model: "gpt-test", responseModel: "gpt-test-2026-01-15", finishReason: "stop"),
            CopilotEvents.Assistant("the answer")));
        var clock = new SteppingTimeProvider(new DateTimeOffset(2026, 12, 27, 3, 4, 5, TimeSpan.Zero), TimeSpan.FromMilliseconds(250));
        await using var session = await OpenAsync(runtime, honorsMaxToolTurns: true, timeProvider: clock);
        var options = new ProviderCallOptions { MaxToolTurns = 2, MaxAiCredits = 60 };

        // Act
        var turn = await session.SendAsync("question", options, TestContext.Current.CancellationToken);

        // Assert
        var metadata = turn.Metadata;
        Assert.Equal("copilot", metadata.Provider);
        Assert.Equal("gpt-test", metadata.ModelId);
        Assert.Equal("gpt-test-2026-01-15", metadata.ModelVersion);
        Assert.Equal(RuntimeVersion, metadata.RuntimeVersion);
        Assert.Equal(new ProviderTokenUsage(2500, 50), metadata.Usage);
        Assert.Equal(ProviderFinishReason.Stop, metadata.FinishReason);
        Assert.Null(metadata.RawFinishReason);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 3, 4, 5, TimeSpan.Zero), metadata.StartedAt);
        Assert.Equal(TimeSpan.FromMilliseconds(250), metadata.Duration);
        Assert.Equal(options, metadata.EffectiveOptions);
        Assert.Equal(StructuredOutputMode.None, metadata.StructuredOutput);
    }

    /// <summary>
    ///     Proves what the runtime did not report is recorded as not reported — never as zero and never
    ///     estimated — and that the model falls back to the one the session started with, the only
    ///     other model the runtime itself reported.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Send_NoUsageEvent_ReportsNotReported_AndFallsBackForTheModel()
    {
        // Arrange: a session start naming a model, and a turn with no model-call usage at all
        var runtime = Runtime(Turn(
            CopilotEvents.SessionStart("started-model", "9.9.9"),
            CopilotEvents.Usage(100, 8000),
            CopilotEvents.Assistant("ok")));
        await using var session = await OpenAsync(runtime, requestedModel: "asked-model");
        runtime.Channels[0].Operations.Clear();

        // Act
        var turn = await session.SendAsync("question", TestContext.Current.CancellationToken);

        // Assert
        Assert.False(turn.Metadata.Usage.IsReported);
        Assert.Null(turn.Metadata.Usage.InputTokens);
        Assert.Equal(ProviderFinishReason.NotReported, turn.Metadata.FinishReason);
        Assert.Equal("started-model", turn.Metadata.ModelId);
        Assert.Null(turn.Metadata.ModelVersion);
    }

    /// <summary>
    ///     Proves the model the host asked for is never recorded as the model that answered: when the
    ///     runtime names none, the model is not reported, and the runtime version falls back to the one
    ///     the runtime states at session start when the host's runtime reported none.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Send_NothingNamed_ModelIsNotReportedAndTheVersionFallsBackToStart()
    {
        // Arrange
        var runtime = Runtime(Turn(
            CopilotEvents.SessionStart(null, "9.9.9"),
            CopilotEvents.Usage(100, 8000),
            CopilotEvents.Assistant("ok")));
        await using var session = await OpenAsync(runtime, requestedModel: "asked-model", runtimeVersion: null);

        // Act
        var turn = await session.SendAsync("question", TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(turn.Metadata.ModelId);
        Assert.Equal("9.9.9", turn.Metadata.RuntimeVersion);
    }

    /// <summary>
    ///     Proves the figures are those of the turn: a second turn that reported nothing does not inherit
    ///     the first turn's tokens, model or finish reason.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Send_SecondTurn_DoesNotInheritTheFirstTurnsFacts()
    {
        // Arrange
        var runtime = Runtime(
            Turn(
                CopilotEvents.Usage(100, 8000),
                CopilotEvents.AssistantUsage(100, 10, model: "first-model", finishReason: "length"),
                CopilotEvents.Assistant("one")),
            Turn(CopilotEvents.Usage(200, 8000), CopilotEvents.Assistant("two")));
        await using var session = await OpenAsync(runtime);

        // Act
        var first = await session.SendAsync("one", TestContext.Current.CancellationToken);
        var second = await session.SendAsync("two", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(ProviderFinishReason.Length, first.Metadata.FinishReason);
        Assert.Equal("first-model", first.Metadata.ModelId);
        Assert.False(second.Metadata.Usage.IsReported);
        Assert.Equal(ProviderFinishReason.NotReported, second.Metadata.FinishReason);
        Assert.Null(second.Metadata.ModelId);
    }

    /// <summary>
    ///     Proves a nested agent's model calls do not count towards this call's tokens or name its model:
    ///     they are another conversation's, billed and reported on its own.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSession_Send_NestedAgentUsage_IsNotCounted()
    {
        // Arrange
        var runtime = Runtime(Turn(
            CopilotEvents.Usage(100, 8000),
            CopilotEvents.AssistantUsage(5000, 500, model: "nested-model", agentId: "call-1"),
            CopilotEvents.AssistantUsage(100, 10, model: "root-model"),
            CopilotEvents.Assistant("ok")));
        await using var session = await OpenAsync(runtime);

        // Act
        var turn = await session.SendAsync("question", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new ProviderTokenUsage(100, 10), turn.Metadata.Usage);
        Assert.Equal("root-model", turn.Metadata.ModelId);
    }

    /// <summary>
    ///     Proves the finish reasons the runtime reports map to the library's, keeping the raw string for
    ///     one with no name, and that a content-filter flag wins.
    /// </summary>
    /// <param name="raw">The runtime's finish reason.</param>
    /// <param name="filtered">Whether the call was flagged as cut by content filtering.</param>
    /// <param name="expected">The mapped reason.</param>
    /// <param name="expectedRaw">The raw string kept, if any.</param>
    [Theory]
    [InlineData("stop", false, ProviderFinishReason.Stop, null)]
    [InlineData("STOP", false, ProviderFinishReason.Stop, null)]
    [InlineData("length", false, ProviderFinishReason.Length, null)]
    [InlineData("content_filter", false, ProviderFinishReason.ContentFilter, null)]
    [InlineData("tool_calls", false, ProviderFinishReason.ToolCalls, null)]
    [InlineData("error", false, ProviderFinishReason.Error, null)]
    [InlineData("refusal", false, ProviderFinishReason.Other, "refusal")]
    [InlineData("stop", true, ProviderFinishReason.ContentFilter, null)]
    [InlineData(null, false, ProviderFinishReason.NotReported, null)]
    [InlineData("  ", false, ProviderFinishReason.NotReported, null)]
    public void CopilotProviderSession_MapFinishReason_MapsTheRuntimesVocabulary(
        string? raw,
        bool filtered,
        ProviderFinishReason expected,
        string? expectedRaw)
    {
        // Act
        var (reason, kept) = CopilotProviderSession.MapFinishReason(raw, filtered);

        // Assert
        Assert.Equal(expected, reason);
        Assert.Equal(expectedRaw, kept);
    }

    /// <summary>
    ///     Proves a typed call over Copilot runs in prompt mode — Copilot cannot be asked to enforce a
    ///     schema — states the schema in the instructions of a session created with no tools, validates the
    ///     reply, and records the mode on the metadata.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_OnCopilot_RunsInPromptModeOnAToolFreeSession()
    {
        // Arrange
        var runtime = Runtime(Turn(
            CopilotEvents.Usage(100, 8000),
            CopilotEvents.AssistantUsage(100, 10, model: "gpt-test", finishReason: "stop"),
            CopilotEvents.Assistant("""{"Label":"positive"}""")));
        var factory = new CopilotProviderSessionFactory(runtime.Opener, model: null, runtimeVersion: RuntimeVersion);

        // Act
        var result = await factory.CompleteAsync<Verdict>(
            "Classify the text.",
            "I love it.",
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert: validated value, prompt mode on the metadata, and the session had no tools at all
        Assert.Equal("positive", result.Value.Label);
        Assert.Equal(StructuredOutputMode.Prompt, result.Metadata.StructuredOutput);
        Assert.Equal("copilot", result.Metadata.Provider);
        var config = Assert.Single(runtime.Configs);
        Assert.Empty(config.Tools.AvailableTools!);
        Assert.NotEmpty(config.Tools.ExcludedTools!);
        Assert.Contains("JSON schema", config.SystemMessage!.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("I love it.", config.SystemMessage.Content, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a typed call that insists on native schema enforcement is refused on Copilot before
    ///     any session is created, since Copilot declares no schema mode.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_OnCopilot_NativeRequired_CreatesNoSession()
    {
        // Arrange
        var runtime = Runtime(Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("""{"Label":"x"}""")));
        var factory = new CopilotProviderSessionFactory(runtime.Opener, model: null);

        // Act
        var failure = await Assert.ThrowsAsync<ProviderOptionNotSupportedException>(() => factory.CompleteAsync<Verdict>(
            "Classify the text.",
            "input",
            new StructuredOutputOptions<Verdict> { Preference = StructuredOutputPreference.Native },
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal([ProviderCallOption.JsonSchemaResponse], failure.Options);
        Assert.Empty(runtime.Configs);
        Assert.Empty(runtime.Channels);
    }

    /// <summary>
    ///     Proves the factory declares its capabilities without a session, from the runtime version's
    ///     gate: the tool-turn limit only for a verified runtime, never for an empty or unreadable
    ///     version, the credit limit with its minimum always, and the same as each session it creates.
    /// </summary>
    /// <param name="version">The runtime version the host's started runtime reported.</param>
    /// <param name="expectMaxToolTurns">Whether the gate verifies it.</param>
    [Theory]
    [InlineData("1.0.129", true)]
    [InlineData("1.0.130", true)]
    [InlineData("1.0.128", false)]
    [InlineData("", false)]
    [InlineData("garbage", false)]
    public async Task CopilotProviderSessionFactory_Capabilities_FollowTheRuntimeVersionGate(string version, bool expectMaxToolTurns)
    {
        // Arrange: built from the same flag the public constructor derives from the runtime's version
        var runtime = Runtime(Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("ok")));
        var factory = new CopilotProviderSessionFactory(
            runtime.Opener,
            model: null,
            runtimeVersion: version,
            honorsMaxToolTurns: CopilotCli.HonorsMaxToolTurns(version));

        // Act: read without creating anything
        var capabilities = ((IProviderSessionFactory)factory).Capabilities;

        // Assert
        Assert.Equal(CopilotModelCatalog.ProviderId, capabilities.Provider);
        Assert.True(capabilities.Supports(ProviderCallOption.MaxAiCredits));
        Assert.Equal(expectMaxToolTurns, capabilities.Supports(ProviderCallOption.MaxToolTurns));
        Assert.False(capabilities.Supports(ProviderCallOption.Seed));
        Assert.Equal(CopilotProviderSession.MinimumAiCredits, capabilities.Limits.MinAiCredits);
        Assert.Empty(runtime.Configs);
        Assert.Empty(runtime.Channels);

        // And a session it creates declares exactly the same options
        await using var session = await factory.CreateAsync(
            new ProviderSessionSeed(null, [], []),
            TestContext.Current.CancellationToken);
        Assert.Equal(capabilities.Supported.Order(), session.Capabilities.Supported.Order());
    }

    /// <summary>
    ///     Proves the factory built over a runtime reports the runtime's version on the sessions it creates
    ///     and applies the gate: the public constructor derives both from the runtime it is given.
    /// </summary>
    [Fact]
    public async Task CopilotProviderSessionFactory_InternalConstructor_CarriesTheVersionAndTheGateIntoTheSession()
    {
        // Arrange
        var runtime = Runtime(Turn(CopilotEvents.Usage(100, 8000), CopilotEvents.Assistant("ok")));
        var factory = new CopilotProviderSessionFactory(
            runtime.Opener,
            model: null,
            runtimeVersion: "2.3.4",
            honorsMaxToolTurns: true);

        // Act
        await using var session = await factory.CreateAsync(new ProviderSessionSeed(null, [], []), TestContext.Current.CancellationToken);
        var turn = await session.SendAsync("question", new ProviderCallOptions { MaxToolTurns = 1 }, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("2.3.4", turn.Metadata.RuntimeVersion);
        Assert.True(session.Capabilities.Supports(ProviderCallOption.MaxToolTurns));
    }

    /// <summary>
    ///     Builds the options that set only the given option.
    /// </summary>
    /// <param name="option">The option to set.</param>
    /// <returns>The options.</returns>
    private static ProviderCallOptions OptionsFor(ProviderCallOption option) => option switch
    {
        ProviderCallOption.MaxOutputTokens => new ProviderCallOptions { MaxOutputTokens = 100 },
        ProviderCallOption.Temperature => new ProviderCallOptions { Temperature = 0.2f },
        ProviderCallOption.Seed => new ProviderCallOptions { Seed = 42 },
        ProviderCallOption.JsonResponse => new ProviderCallOptions { ResponseFormat = ProviderResponseFormat.Json },
        ProviderCallOption.JsonSchemaResponse => new ProviderCallOptions
        {
            ResponseFormat = ProviderResponseFormat.JsonSchema("verdict", JsonDocument.Parse("{\"type\":\"object\"}").RootElement),
        },
        ProviderCallOption.MaxToolTurns => new ProviderCallOptions { MaxToolTurns = 2 },
        _ => throw new ArgumentOutOfRangeException(nameof(option), option, "No options are built for this one."),
    };

    /// <summary>
    ///     Builds a scripted turn that answers with its last root assistant message.
    /// </summary>
    /// <param name="events">The events the turn dispatches, in order.</param>
    /// <returns>The scripted turn.</returns>
    private static ScriptedTurn Turn(params SessionEvent[] events) =>
        new(events, events.OfType<AssistantMessageEvent>().LastOrDefault(message => message.AgentId is null));

    /// <summary>
    ///     Builds a fake runtime whose one session performs the given turns.
    /// </summary>
    /// <param name="turns">The turns the session performs, in order.</param>
    /// <returns>The fake runtime.</returns>
    private static FakeCopilotRuntime Runtime(params ScriptedTurn[] turns) => new(_ => turns);

    /// <summary>
    ///     Opens a provider session on a fake runtime, the only way one exists.
    /// </summary>
    /// <param name="runtime">The fake runtime to open on.</param>
    /// <param name="seed">What the session starts from, or <see langword="null"/> for a bare seed.</param>
    /// <param name="honorsMaxToolTurns">Whether the runtime is verified to honor the tool-turn limit.</param>
    /// <param name="requestedModel">The model the host asked for.</param>
    /// <param name="runtimeVersion">The version the runtime reported.</param>
    /// <param name="timeProvider">The clock timing each call, or <see langword="null"/> for the system clock.</param>
    /// <returns>The opened session.</returns>
    private static async Task<CopilotProviderSession> OpenAsync(
        FakeCopilotRuntime runtime,
        ProviderSessionSeed? seed = null,
        bool honorsMaxToolTurns = false,
        string? requestedModel = null,
        string? runtimeVersion = RuntimeVersion,
        TimeProvider? timeProvider = null)
    {
        var factory = new CopilotProviderSessionFactory(
            runtime.Opener,
            model: requestedModel,
            runtimeVersion: runtimeVersion,
            honorsMaxToolTurns: honorsMaxToolTurns,
            timeProvider: timeProvider);
        var session = await factory.CreateAsync(
            seed ?? new ProviderSessionSeed(null, [], []),
            TestContext.Current.CancellationToken);

        return Assert.IsType<CopilotProviderSession>(session);
    }

    /// <summary>
    ///     The reply shape the structured scenarios ask for.
    /// </summary>
    /// <param name="Label">The label.</param>
    private sealed record Verdict(string Label);

    /// <summary>
    ///     A clock whose timestamp advances by a fixed step each time it is read.
    /// </summary>
    /// <param name="start">What <see cref="GetUtcNow"/> reports.</param>
    /// <param name="step">How far each timestamp read advances.</param>
    private sealed class SteppingTimeProvider(DateTimeOffset start, TimeSpan step) : TimeProvider
    {
        /// <summary>
        ///     The number of timestamp ticks per second.
        /// </summary>
        private const long Frequency = 1000;

        /// <summary>
        ///     The current timestamp, in ticks of <see cref="Frequency"/>.
        /// </summary>
        private long _ticks;

        /// <inheritdoc/>
        public override long TimestampFrequency => Frequency;

        /// <inheritdoc/>
        public override DateTimeOffset GetUtcNow() => start;

        /// <inheritdoc/>
        public override long GetTimestamp()
        {
            var current = _ticks;
            _ticks += (long)(step.TotalSeconds * Frequency);
            return current;
        }
    }
}
