using DemaConsulting.AgentKit.Core;
using Microsoft.Copilot;

namespace DemaConsulting.AgentKit.Agents.Copilot;

/// <summary>
///     A summarizer that consolidates history on a short-lived, tool-free GitHub Copilot session of
///     its own.
/// </summary>
/// <remarks>
///     <para>
///     <b>Shipped because the mechanism is this library's to guarantee.</b> Compaction cannot happen
///     without a summarizer, so a provider AgentKit carries a session for but no summarizer is a
///     provider on which compaction quietly never happens. This is that part, using the
///     consolidation prompt Core publishes and the aggressiveness levels the session drives it with.
///     An application remains free to write its own — the contract is one method — but it should not
///     have to.
///     </para>
///     <para>
///     <b>It runs out of the session it is compacting, which is the whole reason the contract takes
///     a summarizer at all.</b> A consolidation sent through the live conversation would spend the
///     very context it exists to reclaim, and would itself count toward the occupancy that triggered
///     the rotation. So each call creates a session of its own, uses it once, and releases it — on
///     the failure path as well as the successful one.
///     </para>
///     <para>
///     <b>The session it creates carries no tools at all.</b> A consolidation is a pure function
///     from material to a record of it; there is nothing for a tool to do, and a tool that could
///     act would be acting outside everything the conversation's own confinement was reasoned
///     about. An empty tool list derives an empty allow-list, excludes every built-in tool by name and
///     installs a permission handler that approves
///     nothing, which is the strongest confinement this package can express; the opened session is then
///     refused unless the runtime itself lists no tool on it.
///     </para>
///     <para>
///     <b>The runtime's own compaction is held clear of the engine's rotation point on this session
///     too.</b> A consolidation is one prompt and one answer; there is nothing to compact, and a
///     runtime that reshaped the material mid-consolidation would produce a record of something
///     other than what it was given. The configuration comes whole from
///     <c>CopilotAgentFactory.BuildEngineSessionConfig</c>, so a consolidation session is configured
///     exactly as a conversation session is.
///     </para>
///     <para>
///     <b>Ownership.</b> The <see cref="CopilotRuntime"/> is the host's and is disposed by the
///     host; every session this summarizer creates is its own and is released by it.
///     </para>
///     <para>
///     Safe for concurrent use: each call creates a session of its own and shares nothing but the
///     runtime and the model name.
///     </para>
/// </remarks>
public sealed class CopilotSummarizer : ISummarizer
{
    /// <summary>
    ///     Opens one short-lived runtime session per consolidation.
    /// </summary>
    private readonly CopilotChannelOpener _opener;

    /// <summary>
    ///     The Copilot model performing each consolidation, or <see langword="null"/> to leave the
    ///     choice to the runtime.
    /// </summary>
    private readonly string? _model;

    /// <summary>
    ///     The validated model selection performing each consolidation, or <see langword="null"/>
    ///     when the host named a model, or none, instead.
    /// </summary>
    private readonly ModelSelection? _selection;

    /// <summary>
    ///     The sign-in of the runtime the consolidations run on, whose tokens a relayed failure is
    ///     redacted of, or <see langword="null"/> to redact the process environment's secrets and token-shaped text only.
    /// </summary>
    private readonly CopilotSignInPlan? _signIn;

    /// <summary>
    ///     Initializes a new instance of the <see cref="CopilotSummarizer"/> class.
    /// </summary>
    /// <param name="runtime">
    ///     The Copilot runtime each consolidation runs on, from <see cref="CopilotRuntime.StartAsync"/>.
    ///     Must not be <see langword="null"/> or disposed. Whoever started it disposes it: this
    ///     summarizer disposes it never, and a consolidation made after it was disposed fails with
    ///     <see cref="ObjectDisposedException"/> without the runtime being started again.
    /// </param>
    /// <param name="model">
    ///     The Copilot model to perform each consolidation — for example <c>gpt-5.4-mini</c>. When
    ///     <see langword="null"/>, empty, or whitespace, the runtime applies its own default. A
    ///     smaller and cheaper model is usually the right choice, because consolidation is
    ///     summarization rather than reasoning.
    /// </param>
    /// <param name="selection">
    ///     A model chosen from a <see cref="CopilotModelCatalog"/>, validated, or
    ///     <see langword="null"/>. It names the model each consolidation runs on, and its reasoning
    ///     effort and context tier — each only when chosen — are set on each consolidation session. A
    ///     summarizer may well run on a cheaper model than the conversation, under the same rules. A
    ///     selection carrying a context window is refused, because a consolidation session is
    ///     accounted against no window and so has nothing for a ceiling to lower; one carrying an
    ///     output limit is refused, because the runtime takes none. Pass this or
    ///     <paramref name="model"/>, not both.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="runtime"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException"><paramref name="runtime"/> has been disposed.</exception>
    /// <exception cref="ArgumentException">
    ///     Both <paramref name="model"/> and <paramref name="selection"/> were passed, the selection
    ///     names another provider's model, or it carries a context window or an output limit.
    /// </exception>
    public CopilotSummarizer(CopilotRuntime runtime, string? model = null, ModelSelection? selection = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        runtime.ThrowIfDisposed();
        CopilotAgentFactory.ValidateSelection(model, selection, windowAccounted: false);

        _opener = CopilotSessionChannel.Open(runtime);
        _model = model;
        _selection = selection;
        _signIn = runtime.SignIn;
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="CopilotSummarizer"/> class over a supplied
    ///     channel opener.
    /// </summary>
    /// <remarks>
    ///     The test seam, for the reason <see cref="ICopilotTurnChannel"/> gives: the SDK's session
    ///     types are sealed and non-constructable, so a consolidation cannot be exercised without a
    ///     live runtime unless the opening of a session is injectable.
    /// </remarks>
    /// <param name="opener">Opens one short-lived runtime session per consolidation.</param>
    /// <param name="model">The model to name, or <see langword="null"/> for the runtime's default.</param>
    /// <param name="selection">A validated model selection, or <see langword="null"/>; see the public constructor.</param>
    /// <param name="signIn">
    ///     The sign-in whose tokens a relayed failure is redacted of, or <see langword="null"/> to
    ///     redact the process environment's secrets and token-shaped text only.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="opener"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    ///     The model is named twice, or the selection carries a context window or an output limit.
    /// </exception>
    internal CopilotSummarizer(
        CopilotChannelOpener opener,
        string? model,
        ModelSelection? selection = null,
        CopilotSignInPlan? signIn = null)
    {
        ArgumentNullException.ThrowIfNull(opener);
        CopilotAgentFactory.ValidateSelection(model, selection, windowAccounted: false);

        _opener = opener;
        _model = model;
        _selection = selection;
        _signIn = signIn;
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     <para>
    ///     Sends the composed prompt as the only message of a fresh session and returns what comes
    ///     back. No history is carried and no tools are offered: a consolidation is a pure function
    ///     from the material to a record of it, which is what lets a rotation be replayed and
    ///     reasoned about.
    ///     </para>
    ///     <para>
    ///     An empty answer — including a session that went idle without answering at all — is
    ///     returned as an empty record rather than raised as an exception. The engine already treats
    ///     a consolidation it could not obtain as material to keep rather than material to lose, and
    ///     a model declining to answer is a thing that happens rather than a defect to escalate.
    ///     </para>
    ///     <para>
    ///     A consolidation the runtime or the SDK fails — opening its session or taking its turn — is
    ///     raised as a redacted copy of the same kind
    ///     — its message, and every exception in its chain, with every token the runtime's sign-in
    ///     knows and any text shaped like a GitHub token removed — never as the SDK's own exception.
    ///     A cancellation carrying nothing to redact passes unchanged.
    ///     </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    ///     The channel opener returned <see langword="null"/>, or the runtime or the SDK failed the
    ///     consolidation, raised as a redacted copy.
    /// </exception>
    /// <exception cref="IOException">The connection to the runtime failed, raised as a redacted copy.</exception>
    /// <exception cref="TimeoutException">The consolidation timed out in the SDK, raised as a redacted copy.</exception>
    public async Task<string> ConsolidateAsync(
        ConsolidationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var config = CopilotAgentFactory.BuildEngineSessionConfig(
            [],
            instructions: null,
            _model,
            selection: _selection);

        var channel = await CopilotSignIn.RelayAsync(() => _opener(config, cancellationToken), _signIn).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The Copilot channel opener returned null.");

        try
        {
            var answer = await channel
                .SendAndWaitAsync(new MessageOptions { Prompt = ConsolidationPrompt.Compose(request) }, cancellationToken)
                .ConfigureAwait(false);

            return answer?.Data?.Content ?? string.Empty;
        }
        catch (Exception failure)
        {
            // The runtime's or the SDK's failure is relayed as a redacted copy of the same kind,
            // never as the original; a cancellation carrying nothing to redact passes unchanged.
            var relayed = CopilotSignIn.RedactRelayed(failure, _signIn);
            if (ReferenceEquals(relayed, failure))
            {
                throw;
            }

            throw relayed;
        }
        finally
        {
            // Released on every path. A consolidation that failed, timed out or was canceled has
            // still left a session on the runtime, and a long conversation performs one of these per
            // rotation - so a session leaked here would accumulate for exactly as long as the
            // conversation this is meant to prolong.
            await channel.DisposeAsync().ConfigureAwait(false);
        }
    }
}
