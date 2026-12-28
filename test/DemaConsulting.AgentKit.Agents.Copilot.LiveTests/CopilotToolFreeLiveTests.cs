using System.Collections.Concurrent;
using DemaConsulting.AgentKit.Core;
using Microsoft.Copilot;

namespace DemaConsulting.AgentKit.Agents.Copilot.LiveTests;

/// <summary>
///     Live scenarios for the tool-free, auditable single call on the Copilot adapter: the no-tools
///     posture, the per-call options and the call metadata, measured against the real runtime.
/// </summary>
/// <remarks>
///     <para>
///     Supplementary verification evidence. The hermetic unit tests prove what AgentKit does with the
///     runtime's answers; these prove what the runtime answers. Each scenario skips unless
///     <c>AGENTKIT_COPILOT_LIVE_MODEL</c> names the model to use, exactly like the rest of the suite, and the
///     suite never runs in the merge gate.
///     </para>
///     <para>
///     <b>The version gate is set from the T2 probe.</b> <see cref="CopilotCli.MaxToolTurnsMinimumVersion"/>
///     names the first runtime version verified to honor a per-request tool-turn limit. T2 first sends an
///     unlimited control request, which must make a model call so the probe can see one, then a request
///     limited to zero model turns. The runtime is credited with honoring the limit only on its own evidence:
///     it took the zero-turn request (it raised the user-message event), made no model call, and ended the
///     request with a session error it raised that names the limit. Zero model calls alone, such as from a
///     request refused client-side, is reported as inconclusive, never honored. The gate may name a version
///     only if T2's verdict was honored on it, and T2 fails if the gate claims a version on which it was
///     not. Measured with this probe: CLI 1.0.114 made a model call (not honored); the runtime bundled with
///     SDK 2.0.16 (1.0.129) made none and raised "Reached maxToolTurns (0) before completing the request"
///     (honored). Run with <c>AGENTKIT_COPILOT_LIVE_RUNTIME=bundled</c> to probe the bundled runtime and
///     without it to probe the installed CLI.
///     </para>
/// </remarks>
[Collection(CopilotLiveCollection.Name)]
public sealed class CopilotToolFreeLiveTests
{
    /// <summary>
    ///     The credit ceiling the scenarios apply, far above what one short call spends.
    /// </summary>
    private const double GenerousCredits = 1000;

    /// <summary>
    ///     The run's shared state.
    /// </summary>
    private readonly CopilotLiveFixture _live;

    /// <summary>
    ///     Initializes a new instance of the <see cref="CopilotToolFreeLiveTests"/> class.
    /// </summary>
    /// <param name="live">The run's shared state.</param>
    public CopilotToolFreeLiveTests(CopilotLiveFixture live)
    {
        _live = live;
    }

    /// <summary>
    ///     T1: a session opened exactly as production opens a no-tools session lists no tool, and answers.
    ///     The controls record what the runtime does without each layer of the posture.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentKitAgentsCopilotLive_NoTools_ProductionSession_ExposesNoTool()
    {
        // Arrange: the no-tools configuration, built as a provider session builds it
        _live.RequireOptIn();
        var config = CopilotAgentFactory.BuildEngineSessionConfig([], "You are a concise assistant.", _live.Model);

        // Act: the production path, which refuses the session if the runtime lists any tool
        var session = await CopilotSessionChannel.CreateConfinedSessionAsync(_live.Runtime, config, TestContext.Current.CancellationToken);
        try
        {
            var metadata = await session.Rpc.Tools.GetCurrentMetadataAsync(TestContext.Current.CancellationToken);
            _live.Log($"T1 production no-tools session lists: {(metadata.Tools is null ? "(null: not initialized)" : $"[{string.Join(", ", metadata.Tools.Select(tool => tool.Name))}]")}");

            // Assert
            Assert.NotNull(metadata.Tools);
            Assert.Empty(metadata.Tools);
        }
        finally
        {
            await session.DisposeAsync();
            await _live.Client.DeleteSessionAsync(session.SessionId, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    ///     T1b: controls. What the runtime lists for an empty allow-list alone, and for the excluded names
    ///     alone, so the guarantee each layer gives is recorded rather than assumed.
    /// </summary>
    /// <returns>A task that completes when the scenario has been recorded.</returns>
    [Fact]
    public async Task AgentKitAgentsCopilotLive_NoTools_Controls_RecordWhatEachLayerContributes()
    {
        // Arrange: a control with the empty allow-list alone. The reverse control, excluded names with no
        // allow-list, cannot exist: the SDK refuses a client in Empty mode that gives a session no
        // allow-list, which is why the allow-list is the layer the posture rests on.
        _live.RequireOptIn();
        var allowListOnly = CopilotAgentFactory.BuildEngineSessionConfig([], null, _live.Model);
        allowListOnly.Tools.ExcludedTools = null;

        // Act
        var withAllowList = await ListToolsAsync(allowListOnly);
        _live.Log($"T1b empty allow-list alone: {Describe(withAllowList)}");

        // Assert: the control differs from the production configuration in exactly one layer. What the
        // runtime lists for it is a finding recorded above, not a promise.
        Assert.Empty(allowListOnly.Tools.AvailableTools!);
        Assert.Null(allowListOnly.Tools.ExcludedTools);
    }

    /// <summary>
    ///     T2: the tool-turn limit probe. A control request with no limit must make a model call, so the
    ///     probe can see one; then a request limited to zero model turns must reach the runtime, make no model
    ///     call, and be ended by an error the runtime itself raised naming the limit. Anything else is not
    ///     proof of honoring. The version gate must agree.
    /// </summary>
    /// <remarks>
    ///     Zero model calls alone prove nothing: a request refused by the client or the SDK before it is
    ///     sent also makes none, as does a session that cannot reach a model at all. The verdict is
    ///     therefore three-valued (see <see cref="ZeroTurnVerdict"/>) and <em>honored</em> needs the
    ///     runtime's own event naming the limit as evidence.
    /// </remarks>
    /// <returns>A task that completes when the probe has been recorded and checked against the gate.</returns>
    [Fact]
    public async Task AgentKitAgentsCopilotLive_MaxToolTurns_ZeroTurnProbe_AgreesWithTheVersionGate()
    {
        // Arrange: every event the runtime raises, so each phase reads only what it caused
        _live.RequireOptIn();
        var events = new ConcurrentQueue<SessionEvent>();
        var config = CopilotAgentFactory.BuildEngineSessionConfig([], null, _live.Model);
        config.Events.OnEvent = events.Enqueue;

        var session = await CopilotSessionChannel.CreateConfinedSessionAsync(_live.Runtime, config, TestContext.Current.CancellationToken);
        ZeroTurnPhase control;
        ZeroTurnPhase probe;
        try
        {
            // Act: the control proves a model call is observable here, then the zero-turn request differs from it only in the limit
            control = await RunPhaseAsync(session, events, maxToolTurns: null);
            probe = await RunPhaseAsync(session, events, maxToolTurns: 0);
        }
        finally
        {
            await session.DisposeAsync();
            await _live.Client.DeleteSessionAsync(session.SessionId, TestContext.Current.CancellationToken);
        }

        var verdict = ClassifyZeroTurnProbe(control, probe);
        _live.Log(
            $"T2 runtime={_live.Runtime.RuntimeVersion} verdict={verdict} gate={CopilotCli.MaxToolTurnsMinimumVersion?.ToString() ?? "(none)"}"
            + $" control[{control}] zero-turn[{probe}]");

        // Assert: the gate never claims a version the probe did not positively verify
        if (CopilotCli.HonorsMaxToolTurns(_live.Runtime.RuntimeVersion))
        {
            Assert.True(
                verdict == ZeroTurnVerdict.Honored,
                $"The version gate claims this runtime honors MaxToolTurns, but the zero-turn probe's verdict is {verdict}: "
                + "only Honored (the runtime took the request and itself reported the limit it enforced, while an unlimited control made a model call) supports the gate.");
        }
    }

    /// <summary>
    ///     Proves the T2 classification credits honoring only on the runtime's own evidence. Needs no runtime,
    ///     so it runs without the opt-in.
    /// </summary>
    /// <param name="controlCalls">The model calls the unlimited control made.</param>
    /// <param name="probeCalls">The model calls the zero-turn request made.</param>
    /// <param name="accepted">Whether the runtime raised the user-message event for the zero-turn request.</param>
    /// <param name="runtimeError">The text of the session error the runtime raised for the zero-turn request, if any.</param>
    /// <param name="expected">The verdict name.</param>
    [Theory]
    [InlineData(1, 0, true, "Execution failed: Reached maxToolTurns (0) before completing the request", "Honored")]
    [InlineData(1, 1, true, "Execution failed: Reached maxToolTurns (0) before completing the request", "NotHonored")]
    [InlineData(1, 1, true, null, "NotHonored")]
    [InlineData(1, 0, false, null, "Inconclusive")] // rejected before the runtime took it: a client-side failure looks the same
    [InlineData(1, 0, false, "Reached maxToolTurns (0)", "Inconclusive")] // an error without the runtime having taken the message is not its evidence
    [InlineData(1, 0, true, null, "Inconclusive")] // taken, no model call, but the runtime never said why: no proof it saw the limit
    [InlineData(1, 0, true, "Execution failed: the model is unavailable", "Inconclusive")] // some other failure explains the missing call
    [InlineData(0, 0, true, "Execution failed: Reached maxToolTurns (0) before completing the request", "Inconclusive")] // the control saw no model call, so a missing one proves nothing
    public void AgentKitAgentsCopilotLive_ZeroTurnProbe_Classification_NeedsRuntimeEvidenceToHonor(
        int controlCalls,
        int probeCalls,
        bool accepted,
        string? runtimeError,
        string expected)
    {
        // Act
        var verdict = ClassifyZeroTurnProbe(
            new ZeroTurnPhase(controlCalls, true, null, "control"),
            new ZeroTurnPhase(probeCalls, accepted, runtimeError, "probe"));

        // Assert
        Assert.Equal(expected, verdict.ToString());
    }

    /// <summary>
    ///     Sends one request on the probe's session and records what the runtime raised for it.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <param name="events">Every event the session has raised, oldest first.</param>
    /// <param name="maxToolTurns">The request's tool-turn limit, or <see langword="null"/> for none.</param>
    /// <returns>What the request caused.</returns>
    private static async Task<ZeroTurnPhase> RunPhaseAsync(CopilotSession session, ConcurrentQueue<SessionEvent> events, uint? maxToolTurns)
    {
        var before = events.Count;
        string outcome;
        try
        {
            var answer = await session.SendAndWaitAsync(
                new MessageOptions { Prompt = "Reply with the single word ready.", MaxToolTurns = maxToolTurns },
                TimeSpan.FromMinutes(2),
                TestContext.Current.CancellationToken);
            outcome = $"answered='{answer?.Data?.Content}'";
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            outcome = $"threw {failure.GetType().Name}: {failure.Message}";
        }

        var caused = events.Skip(before).ToList();
        return new ZeroTurnPhase(
            caused.OfType<AssistantUsageEvent>().Count(usage => usage.AgentId is null),
            caused.OfType<UserMessageEvent>().Any(),
            caused.OfType<SessionErrorEvent>().Select(error => error.Data?.Message).FirstOrDefault(message => !string.IsNullOrEmpty(message)),
            outcome);
    }

    /// <summary>
    ///     Decides what a control request and a zero-turn request prove about the runtime.
    /// </summary>
    /// <param name="control">The request with no limit.</param>
    /// <param name="probe">The request limited to zero model turns.</param>
    /// <returns>
    ///     <see cref="ZeroTurnVerdict.Honored"/> only on positive evidence that the runtime itself received and
    ///     enforced the limit: the control made a model call, and the zero-turn request, which the runtime took
    ///     (it raised the user-message event), made none and was ended by a session error the runtime raised
    ///     that names the tool-turn limit;
    ///     <see cref="ZeroTurnVerdict.NotHonored"/> when the zero-turn request made a model call; and
    ///     <see cref="ZeroTurnVerdict.Inconclusive"/> otherwise. A request that threw without the runtime ever
    ///     taking it, a client- or SDK-side validation failure, or a missing model call the runtime never
    ///     explained is unknown, never honored.
    /// </returns>
    private static ZeroTurnVerdict ClassifyZeroTurnProbe(ZeroTurnPhase control, ZeroTurnPhase probe)
    {
        if (probe.ModelCalls > 0)
        {
            return ZeroTurnVerdict.NotHonored;
        }

        // No model call from the control means a missing call proves nothing: the session may not reach a model.
        if (control.ModelCalls == 0)
        {
            return ZeroTurnVerdict.Inconclusive;
        }

        // The runtime's own words about the limit are the evidence. A session error is an event the runtime
        // raises; a validation failure inside the SDK or client never reaches it, so it cannot supply one.
        var runtimeNamedTheLimit = probe.RuntimeError?.Contains("maxToolTurns", StringComparison.OrdinalIgnoreCase) == true;

        return probe.RuntimeAcceptedMessage && runtimeNamedTheLimit
            ? ZeroTurnVerdict.Honored
            : ZeroTurnVerdict.Inconclusive;
    }

    /// <summary>
    ///     What the zero-turn probe concluded about a runtime.
    /// </summary>
    private enum ZeroTurnVerdict
    {
        /// <summary>The runtime took the zero-turn request, made no model call where an unlimited one did, and itself reported the limit it enforced.</summary>
        Honored,

        /// <summary>The runtime made a model call for the zero-turn request.</summary>
        NotHonored,

        /// <summary>No model call was made, but nothing shows the runtime received and handled the field.</summary>
        Inconclusive,
    }

    /// <summary>
    ///     What one probe request caused.
    /// </summary>
    /// <param name="ModelCalls">The model calls the runtime reported for the session's own agent.</param>
    /// <param name="RuntimeAcceptedMessage">Whether the runtime raised the user-message event for the request.</param>
    /// <param name="RuntimeError">The text of the first session error the runtime raised for the request, or <see langword="null"/> when it raised none.</param>
    /// <param name="Outcome">How the send ended, for the log.</param>
    private sealed record ZeroTurnPhase(int ModelCalls, bool RuntimeAcceptedMessage, string? RuntimeError, string Outcome)
    {
        /// <inheritdoc/>
        public override string ToString() =>
            $"modelCalls={ModelCalls} runtimeAcceptedMessage={RuntimeAcceptedMessage} runtimeError={RuntimeError ?? "(none)"} outcome={Outcome}";
    }

    /// <summary>
    ///     T3: a no-tools call through the high-level API returns metadata the runtime can vouch for, and
    ///     a session-creation AI-credit ceiling is accepted by the runtime and reported on the call.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentKitAgentsCopilotLive_CompleteAsync_NoTools_ReportsCallMetadataAndAppliesTheCreditCeiling()
    {
        // Arrange
        _live.RequireOptIn();
        var factory = new CopilotProviderSessionFactory(_live.Runtime, _live.Model, maxAiCredits: GenerousCredits);

        // Act
        var result = await factory.CompleteAsync(
            "You are a concise assistant.",
            "Reply with the single word ready.",
            ProviderCallOptions.Default,
            TestContext.Current.CancellationToken);
        var metadata = result.Metadata;
        _live.Log(
            $"T3 provider={metadata.Provider} model={metadata.ModelId} requested={metadata.RequestedModelId} selected={metadata.SessionSelectedModelId} "
            + $"modelVersion={metadata.ModelVersion} runtime={metadata.RuntimeVersion} "
            + $"in={metadata.Usage.InputTokens} out={metadata.Usage.OutputTokens} finish={metadata.FinishReason} "
            + $"started={metadata.StartedAt:O} duration={metadata.Duration?.TotalSeconds:0.0}s credits={metadata.ConfiguredSessionMaxAiCredits}");

        // Assert
        Assert.False(string.IsNullOrWhiteSpace(result.Text));
        Assert.Equal(CopilotModelCatalog.ProviderId, metadata.Provider);

        // Provenance is never substituted: ModelId is only what call-level evidence said answered, so it may
        // be absent, but it is never blank; what the session selected is reported separately and is present.
        Assert.True(metadata.ModelId is null || !string.IsNullOrWhiteSpace(metadata.ModelId));
        Assert.False(string.IsNullOrWhiteSpace(metadata.ModelId ?? metadata.SessionSelectedModelId));
        Assert.Equal(_live.Runtime.RuntimeVersion, metadata.RuntimeVersion);
        Assert.True(metadata.Usage.IsReported);
        Assert.True(metadata.Duration > TimeSpan.Zero);
        Assert.Equal(GenerousCredits, metadata.ConfiguredSessionMaxAiCredits);
    }

    /// <summary>
    ///     T3c: the creation-time ceiling reaches the runtime. A ceiling the runtime cannot accept (below its
    ///     documented minimum) rides the create request and the runtime itself refuses the session; an
    ///     acceptable one creates it. Without the first, a ceiling the runtime silently ignored would pass T3.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentKitAgentsCopilotLive_MaxAiCredits_CreationCeiling_IsReceivedByTheRuntime()
    {
        // Arrange: a ceiling below the minimum, built past the factory's own check so only the runtime can refuse it
        _live.RequireOptIn();
        var seed = new ProviderSessionSeed(null, [], []);
        var unacceptable = CopilotProviderSessionFactory.BuildProviderSessionConfig(seed, _ => { }, _live.Model, maxAiCredits: 1);
        var acceptable = CopilotProviderSessionFactory.BuildProviderSessionConfig(seed, _ => { }, _live.Model, maxAiCredits: GenerousCredits);

        // Act
        string refusal;
        try
        {
            var created = await CopilotSessionChannel.CreateConfinedSessionAsync(_live.Runtime, unacceptable, TestContext.Current.CancellationToken);
            await created.DisposeAsync();
            await _live.Client.DeleteSessionAsync(created.SessionId, TestContext.Current.CancellationToken);
            refusal = "(created: the runtime did not act on the ceiling)";
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            refusal = $"{failure.GetType().Name}: {failure.Message}";
        }

        var accepted = await CopilotSessionChannel.CreateConfinedSessionAsync(_live.Runtime, acceptable, TestContext.Current.CancellationToken);
        await accepted.DisposeAsync();
        await _live.Client.DeleteSessionAsync(accepted.SessionId, TestContext.Current.CancellationToken);
        _live.Log($"T3c runtime={_live.Runtime.RuntimeVersion} ceiling=1 -> {refusal}; ceiling={GenerousCredits} -> created");

        // Assert: the runtime itself refused the unacceptable ceiling at creation
        Assert.DoesNotContain("did not act", refusal, StringComparison.Ordinal);
    }

    /// <summary>
    ///     T3b: the tool-turn option follows the version gate through the high-level API. On a runtime the
    ///     gate verifies, a one-turn no-tools call completes; on any other it is refused before anything is sent.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentKitAgentsCopilotLive_MaxToolTurns_FollowsTheVersionGate()
    {
        // Arrange
        _live.RequireOptIn();
        var factory = new CopilotProviderSessionFactory(_live.Runtime, _live.Model);
        var options = new ProviderCallOptions { MaxToolTurns = 1 };
        var gated = CopilotCli.HonorsMaxToolTurns(_live.Runtime.RuntimeVersion);
        _live.Log($"T3b runtime={_live.Runtime.RuntimeVersion} gate={CopilotCli.MaxToolTurnsMinimumVersion} verified={gated}");

        if (gated)
        {
            // Act
            var result = await factory.CompleteAsync(
                "You are a concise assistant.",
                "Reply with the single word ready.",
                options,
                TestContext.Current.CancellationToken);

            // Assert
            Assert.False(string.IsNullOrWhiteSpace(result.Text));
            Assert.Equal(1, result.Metadata.SentOptions!.MaxToolTurns);
        }
        else
        {
            // Act and assert
            var refused = await Assert.ThrowsAsync<ProviderOptionNotSupportedException>(() => factory.CompleteAsync(
                "You are a concise assistant.",
                "Reply with the single word ready.",
                options,
                TestContext.Current.CancellationToken));
            Assert.Contains(ProviderCallOption.MaxToolTurns, refused.Options);
        }
    }

    /// <summary>
    ///     T4: a typed call runs in prompt mode on Copilot, validates the reply, and records the mode.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentKitAgentsCopilotLive_CompleteAsyncOfT_NoTools_RunsInPromptMode()
    {
        // Arrange
        _live.RequireOptIn();
        var factory = new CopilotProviderSessionFactory(_live.Runtime, _live.Model);

        // Act
        var result = await factory.CompleteAsync<Verdict>(
            "Classify the sentiment of the text. Set label to positive or negative.",
            "I love this library.",
            new StructuredOutputOptions<Verdict> { MaxCorrections = 2 },
            cancellationToken: TestContext.Current.CancellationToken);
        _live.Log($"T4 attempts={result.Attempts.Count} label={result.Value.Label} mode={result.Metadata.StructuredOutput}");

        // Assert
        Assert.Equal(StructuredOutputMode.Prompt, result.Metadata.StructuredOutput);
        Assert.False(string.IsNullOrWhiteSpace(result.Value.Label));
    }

    /// <summary>
    ///     T5: a session created from a catalog selection carries the catalog's capabilities, and the
    ///     runtime accepts them and answers. Whether the override also changes the runtime's log on an
    ///     account whose model list fails is read from the runtime's own log, not asserted.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentKitAgentsCopilotLive_Selection_CatalogCapabilities_AreAcceptedByTheRuntime()
    {
        // Arrange
        _live.RequireOptIn();
        var catalog = new CopilotModelCatalog(_live.Runtime);
        var selection = await catalog.SelectAsync(new ModelSettings(_live.Model!), Core.ModelCapabilities.None, TestContext.Current.CancellationToken);
        var capabilities = CopilotAgentFactory.CreateCapabilitiesOverride(selection.Model);
        _live.Log(
            $"T5 override: toolCalls={capabilities?.Supports?.ToolCalls} vision={capabilities?.Supports?.Vision} effort={capabilities?.Supports?.ReasoningEffort} "
            + $"maxOutput={capabilities?.Limits?.MaxOutputTokens} window={capabilities?.Limits?.MaxContextWindowTokens} prompt={capabilities?.Limits?.MaxPromptTokens}");
        var factory = new CopilotProviderSessionFactory(_live.Runtime, selection: selection);

        // Act
        var result = await factory.CompleteAsync("You are a concise assistant.", "Reply with the single word ready.", cancellationToken: TestContext.Current.CancellationToken);

        // Assert: the override carries output limits and capabilities, never the window or the prompt limit
        Assert.NotNull(capabilities);
        Assert.Null(capabilities.Limits?.MaxContextWindowTokens);
        Assert.Null(capabilities.Limits?.MaxPromptTokens);
        Assert.False(string.IsNullOrWhiteSpace(result.Text));
    }

    /// <summary>
    ///     Lists the tool names a session created from a configuration exposes, deleting the session.
    /// </summary>
    /// <param name="config">The configuration.</param>
    /// <returns>The names, or <see langword="null"/> when the runtime reported no listing.</returns>
    private async Task<IReadOnlyList<string>?> ListToolsAsync(CreateSessionOptions config)
    {
        var session = await _live.Client.CreateSessionAsync(config, TestContext.Current.CancellationToken);
        try
        {
            var metadata = await session.Rpc.Tools.GetCurrentMetadataAsync(TestContext.Current.CancellationToken);
            return CopilotSessionChannel.ToolNames(metadata);
        }
        finally
        {
            await session.DisposeAsync();
            await _live.Client.DeleteSessionAsync(session.SessionId, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    ///     Describes a tool listing for the log.
    /// </summary>
    /// <param name="names">The names, or <see langword="null"/> when the runtime reported no listing.</param>
    /// <returns>The description.</returns>
    private static string Describe(IReadOnlyList<string>? names) =>
        names is null ? "(null: not initialized)" : $"{names.Count} tool(s) [{string.Join(", ", names)}]";

    /// <summary>
    ///     The reply shape the structured scenario asks for.
    /// </summary>
    /// <param name="Label">The sentiment label.</param>
    private sealed record Verdict(string Label);
}
