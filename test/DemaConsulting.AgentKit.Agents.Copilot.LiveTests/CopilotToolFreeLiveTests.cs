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
///     names the first runtime version verified to honor a per-request tool-turn limit. T2 sends a request
///     limited to zero model turns and reports whether the runtime made a model call anyway; the gate may
///     name a version only if that probe passed on it, and T2 fails if the gate claims a version on which it
///     did not. Measured when the gate was set: CLI 1.0.114 ignored the limit; the runtime bundled with
///     SDK 2.0.16 (1.0.129) honored it. Run with <c>AGENTKIT_COPILOT_LIVE_RUNTIME=bundled</c> to probe the
///     bundled runtime and without it to probe the installed CLI.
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
    ///     T2: the tool-turn limit probe. A request limited to zero model turns either makes no model
    ///     call (the runtime honors the field) or does (it ignores it). The version gate must agree.
    /// </summary>
    /// <returns>A task that completes when the probe has been recorded and checked against the gate.</returns>
    [Fact]
    public async Task AgentKitAgentsCopilotLive_MaxToolTurns_ZeroTurnProbe_AgreesWithTheVersionGate()
    {
        // Arrange
        _live.RequireOptIn();
        var usageEvents = new ConcurrentQueue<AssistantUsageEvent>();
        var config = CopilotAgentFactory.BuildEngineSessionConfig([], null, _live.Model);
        config.Events.OnEvent = evt =>
        {
            if (evt is AssistantUsageEvent usage && usage.AgentId is null)
            {
                usageEvents.Enqueue(usage);
            }
        };

        var session = await CopilotSessionChannel.CreateConfinedSessionAsync(_live.Runtime, config, TestContext.Current.CancellationToken);
        string outcome;
        try
        {
            // Act
            try
            {
                var answer = await session.SendAndWaitAsync(
                    new MessageOptions { Prompt = "Reply with the single word ready.", MaxToolTurns = 0 },
                    TimeSpan.FromMinutes(2),
                    TestContext.Current.CancellationToken);
                outcome = $"answered='{answer?.Data?.Content}'";
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                outcome = $"refused: {failure.GetType().Name}";
            }
        }
        finally
        {
            await session.DisposeAsync();
            await _live.Client.DeleteSessionAsync(session.SessionId, TestContext.Current.CancellationToken);
        }

        var modelCalls = usageEvents.Count;
        var honored = modelCalls == 0;
        _live.Log($"T2 runtime={_live.Runtime.RuntimeVersion} zero-turn request: modelCalls={modelCalls} outcome={outcome} honored={honored} gate={CopilotCli.MaxToolTurnsMinimumVersion?.ToString() ?? "(none)"}");

        // Assert: the gate never claims a version on which the probe failed
        if (CopilotCli.HonorsMaxToolTurns(_live.Runtime.RuntimeVersion))
        {
            Assert.True(honored, "The version gate claims this runtime honors MaxToolTurns, but the zero-turn probe made a model call.");
        }
    }

    /// <summary>
    ///     T3: a no-tools call through the high-level API returns metadata the runtime can vouch for, and
    ///     an AI-credit limit is accepted by the runtime when set before the send.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentKitAgentsCopilotLive_CompleteAsync_NoTools_ReportsCallMetadataAndAppliesTheCreditLimit()
    {
        // Arrange
        _live.RequireOptIn();
        var factory = new CopilotProviderSessionFactory(_live.Runtime, _live.Model);
        var options = new ProviderCallOptions { MaxAiCredits = GenerousCredits };

        // Act
        var result = await factory.CompleteAsync(
            "You are a concise assistant.",
            "Reply with the single word ready.",
            options,
            TestContext.Current.CancellationToken);
        var metadata = result.Metadata;
        _live.Log(
            $"T3 provider={metadata.Provider} model={metadata.ModelId} modelVersion={metadata.ModelVersion} runtime={metadata.RuntimeVersion} "
            + $"in={metadata.Usage.InputTokens} out={metadata.Usage.OutputTokens} finish={metadata.FinishReason}/{metadata.RawFinishReason} "
            + $"started={metadata.StartedAt:O} duration={metadata.Duration.TotalSeconds:0.0}s credits={metadata.EffectiveOptions.MaxAiCredits}");

        // Assert
        Assert.False(string.IsNullOrWhiteSpace(result.Text));
        Assert.Equal(CopilotModelCatalog.ProviderId, metadata.Provider);
        Assert.False(string.IsNullOrWhiteSpace(metadata.ModelId));
        Assert.Equal(_live.Runtime.RuntimeVersion, metadata.RuntimeVersion);
        Assert.True(metadata.Usage.IsReported);
        Assert.True(metadata.Duration > TimeSpan.Zero);
        Assert.Equal(GenerousCredits, metadata.EffectiveOptions.MaxAiCredits);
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
            Assert.Equal(1, result.Metadata.EffectiveOptions.MaxToolTurns);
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
