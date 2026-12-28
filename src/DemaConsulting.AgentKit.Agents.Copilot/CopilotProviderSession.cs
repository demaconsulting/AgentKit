using DemaConsulting.AgentKit.Core;
using Microsoft.Copilot;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Agents.Copilot;

/// <summary>
///     A provider session over one GitHub Copilot session, for a provider that holds the
///     conversation itself and reports what it holds.
/// </summary>
/// <remarks>
///     <para>
///     <b>The opposite shape to the ChatClient adapter, and almost everything follows from that.</b>
///     A stateless provider is resent the whole conversation each turn; Copilot keeps it server-side, so
///     this class holds no history at all. Seeding is done once, at creation, by
///     <see cref="CopilotProviderSessionFactory"/>; releasing is disposing the runtime's session.
///     </para>
///     <para>
///     <b>There is no window parameter, deliberately.</b> Copilot reports both occupancy and limit in the
///     same <c>session.usage_info</c> event, so asking an application for a number the provider already
///     knows would create a second source of truth for one fact. Nothing is supplied and nothing estimated.
///     </para>
///     <para>
///     <b>Three conditions refuse a turn rather than guess around it</b>, all checked before anything is
///     recorded so a refused turn leaves this session as it was: the runtime rewrote history AgentKit
///     believes it owns; the session went idle without answering; or the runtime answered without ever
///     reporting its occupancy.
///     </para>
///     <para>
///     <b>No image-promoting decorator, for the reason <see cref="CopilotAgentFactory"/> records:</b> the
///     runtime already delivers a tool's binary results to the model, so promoting an image onto a user
///     message would duplicate content. A future maintainer should not add it.
///     </para>
///     <para>
///     <b>Construction is internal.</b> A session comes from <see cref="CopilotProviderSessionFactory"/>,
///     the only thing that can build one correctly (the observer must be registered as the session's event
///     handler before it is created). Instances are not safe for concurrent use, consistent with
///     <see cref="IProviderSession"/>.
///     </para>
/// </remarks>
public sealed class CopilotProviderSession : IProviderSession
{
    /// <summary>
    ///     The window reported before the runtime has reported one.
    /// </summary>
    /// <remarks>
    ///     <b>Deliberately not a plausible window.</b> It is a placeholder that cannot be mistaken
    ///     for a measurement, chosen because the engine reads
    ///     <see cref="IProviderSession.CurrentUsage"/> at construction — before any turn, and so
    ///     before Copilot has said anything. It cannot affect a decision: the rotation test compares
    ///     the conversation against a threshold that is never below one token, the conversation is
    ///     zero until the provider has reported, and zero is below one. By the time the test is
    ///     evaluated in earnest a real reading exists, or the turn has already been refused.
    /// </remarks>
    private const int ProvisionalWindowTokens = 1;

    /// <summary>
    ///     The runtime session this provider session owns and releases.
    /// </summary>
    private readonly ICopilotTurnChannel _channel;

    /// <summary>
    ///     Watches the runtime's event stream, holding the session's occupancy and handing back each
    ///     turn's own record when the turn ends.
    /// </summary>
    private readonly CopilotSessionObserver _observer;

    /// <summary>
    ///     The ceiling the host set on the window this session accounts against, or
    ///     <see langword="null"/> to account against whatever the runtime reports.
    /// </summary>
    private readonly int? _maxWindowTokens;

    /// <summary>
    ///     The seeded conversation record, until the first message carries it, and
    ///     <see langword="null"/> thereafter.
    /// </summary>
    /// <remarks>
    ///     Held rather than configured. The Copilot runtime has no history channel, and the system
    ///     message is the wrong place for material a tool result may have put there — see
    ///     <see cref="CopilotProviderSessionFactory.ComposeHistoryPreamble"/>. Cleared once sent, so
    ///     a long conversation carries it exactly once.
    /// </remarks>
    private string? _historyPreamble;

    /// <summary>
    ///     Why this session may no longer be used, or <see langword="null"/> while it may.
    /// </summary>
    /// <remarks>
    ///     Set when a turn the runtime processed could not be recorded. It latches: the runtime is
    ///     then permanently ahead of the engine's transcript, and no later turn on this session can
    ///     close that gap.
    /// </remarks>
    private string? _unusableReason;

    /// <summary>
    ///     The AI-credit ceiling this session was created with, or <see langword="null"/> when it was
    ///     created with none.
    /// </summary>
    /// <remarks>
    ///     A session-creation setting, never a per-call one: the SDK's limit belongs to the session's
    ///     accounting window and cannot be cleared or restored per request. <see cref="CopilotProviderSessionFactory"/>
    ///     gives it to the SDK once, in the creation options, and it is reported on each call's metadata.
    /// </remarks>
    private readonly double? _sessionMaxAiCredits;

    /// <summary>
    ///     The sign-in of the runtime this session runs on, whose tokens are redacted from the runtime
    ///     text a refusal quotes, or <see langword="null"/> to redact the process environment's secrets and token-shaped text only.
    /// </summary>
    private readonly CopilotSignInPlan? _signIn;

    /// <summary>
    ///     The model the host explicitly selected, or <see langword="null"/>.
    /// </summary>
    private readonly string? _requestedModelId;

    /// <summary>
    ///     The version of the runtime this session runs on, as it reported when it started, or
    ///     <see langword="null"/> when it reported none.
    /// </summary>
    private readonly string? _runtimeVersion;

    /// <summary>
    ///     The clock that times each call.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     The smallest AI-credit ceiling the SDK documents the runtime accepting.
    /// </summary>
    /// <remarks>
    ///     "When setting a limit, the value must be at least 30" — the SDK's own statement for
    ///     <c>SessionLimitsConfig.MaxAiCredits</c>. <see cref="CopilotProviderSessionFactory"/> refuses a
    ///     smaller session-creation ceiling when it is constructed, with a message that names the
    ///     minimum, instead of as a remote error after a session is created.
    /// </remarks>
    internal const double MinimumAiCredits = 30;

    /// <summary>
    ///     Initializes a new instance of the <see cref="CopilotProviderSession"/> class.
    /// </summary>
    /// <remarks>
    ///     Internal because only <see cref="CopilotProviderSessionFactory"/> can supply a channel
    ///     whose session was created with <paramref name="observer"/> already registered as its
    ///     event handler, and a pair that does not match is an arrangement no application can have.
    ///     The argument checks are therefore a guard on an internal contract rather than a message
    ///     to an application.
    /// </remarks>
    /// <param name="channel">The runtime session this instance takes ownership of.</param>
    /// <param name="observer">The observer registered on that session before it was created.</param>
    /// <param name="capabilities">
    ///     The profile the factory declared, the same instance for every session it creates.
    /// </param>
    /// <param name="maxWindowTokens">
    ///     A ceiling on the window this session accounts against, or <see langword="null"/> to
    ///     account against whatever the runtime reports. Only ever lowers: a ceiling above the
    ///     runtime's own limit is ignored. Must be at least 1 when supplied.
    /// </param>
    /// <param name="historyPreamble">
    ///     The seeded conversation record to carry ahead of the first message, or
    ///     <see langword="null"/> when the seed held no history.
    /// </param>
    /// <param name="signIn">
    ///     The sign-in of the runtime the session runs on, whose tokens are redacted from the runtime
    ///     text a refusal quotes, or <see langword="null"/> to redact the process environment's secrets and token-shaped text only.
    /// </param>
    /// <param name="runtimeVersion">
    ///     The version the runtime reported (<see cref="CopilotRuntime.RuntimeVersion"/>), reported on every
    ///     call's metadata, or <see langword="null"/>/empty to fall back to the version the runtime states
    ///     at session start.
    /// </param>
    /// <param name="requestedModelId">The model the host explicitly selected, or <see langword="null"/>.</param>
    /// <param name="timeProvider">The clock timing each call, or <see langword="null"/> for the system clock.</param>
    /// <param name="sessionMaxAiCredits">
    ///     The AI-credit ceiling the session was created with, reported on every call as the configured
    ///     session ceiling, or <see langword="null"/> when it was created with none.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="channel"/>, <paramref name="observer"/> or <paramref name="capabilities"/> is
    ///     <see langword="null"/>.
    /// </exception>
    internal CopilotProviderSession(
        ICopilotTurnChannel channel,
        CopilotSessionObserver observer,
        ProviderCapabilities capabilities,
        int? maxWindowTokens = null,
        string? historyPreamble = null,
        CopilotSignInPlan? signIn = null,
        string? runtimeVersion = null,
        string? requestedModelId = null,
        TimeProvider? timeProvider = null,
        double? sessionMaxAiCredits = null)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxWindowTokens ?? 1, 1);

        _channel = channel;
        _observer = observer;
        _maxWindowTokens = maxWindowTokens;
        _historyPreamble = historyPreamble;
        _signIn = signIn;
        _runtimeVersion = string.IsNullOrWhiteSpace(runtimeVersion) ? null : runtimeVersion;
        _requestedModelId = requestedModelId;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _sessionMaxAiCredits = sessionMaxAiCredits;
        Capabilities = capabilities;
    }

    /// <summary>
    ///     Gets a value indicating whether this session has been released.
    /// </summary>
    public bool IsReleased { get; private set; }

    /// <inheritdoc/>
    /// <remarks>
    ///     <para>
    ///     The profile the factory declared. Copilot honors one per-call option,
    ///     <see cref="ProviderCallOption.MaxToolTurns"/>, and only on a runtime version verified to honor
    ///     it (<see cref="CopilotCli.MaxToolTurnsMinimumVersion"/>; unverified versions fail closed,
    ///     because a limit the runtime ignores would be a silent one). The AI-credit ceiling is not a
    ///     per-call option: the SDK's ceiling is the session's and can be neither cleared nor restored per
    ///     request, so it is a session-creation option of <see cref="CopilotProviderSessionFactory"/>.
    ///     </para>
    ///     <para>
    ///     <b>Never supported per call:</b> the maximum output tokens, temperature, seed, JSON response and
    ///     JSON schema response. The SDK offers no such setting on a request. Setting one is refused with
    ///     <see cref="ProviderOptionNotSupportedException"/> before anything is sent. A structured-output
    ///     call on this provider runs in prompt mode: the schema is stated in the instructions and the reply
    ///     is validated afterwards.
    ///     </para>
    /// </remarks>
    public ProviderCapabilities Capabilities { get; }

    /// <inheritdoc/>
    /// <remarks>
    ///     <para>
    ///     The runtime's own account, passed through. Copilot reports the tokens it currently holds,
    ///     the limit it will hold them to, and how much of the total the conversation accounts for —
    ///     all counted with the same tokenizer, in the same event. The conversation figure is passed
    ///     explicitly rather than left to be inferred, which is what
    ///     <see cref="IProviderSession.CurrentUsage"/> asks of an adapter that can distinguish it,
    ///     and it makes every threshold comparison downstream happen in Copilot's own tokens.
    ///     </para>
    ///     <para>
    ///     <b>The narrowing to <see cref="int"/> is a clamp, not a checked cast.</b> Reading usage is
    ///     documented as unable to fail, so throwing here would be a contract violation. A context
    ///     window is some millions of tokens against a limit of some billions, so the clamp is
    ///     unreachable in practice; it exists to say in one place what happens if that ever stops
    ///     being true.
    ///     </para>
    ///     <para>
    ///     <b>Before the runtime has reported, the session occupies nothing</b> out of
    ///     <see cref="ProvisionalWindowTokens"/> — see that constant for why the placeholder is safe
    ///     and why it is not a plausible-looking number. A turn that completes with no reading at all
    ///     is refused by <see cref="SendAsync(string, ProviderCallOptions, CancellationToken)"/> rather than reported from here, because reporting is
    ///     not allowed to fail and that condition must not pass silently.
    ///     </para>
    /// </remarks>
    public ContextUsage CurrentUsage
    {
        get
        {
            if (_observer.LatestUsage is not { } reading)
            {
                return ContextUsage.FromProvider(0, CapWindow(ProvisionalWindowTokens), 0);
            }

            // Reported as it came back, including past the window: a session that has overrun its
            // own limit is the condition an application most needs to see.
            var used = Narrow(reading.CurrentTokens, minimum: 0);
            var window = CapWindow(Narrow(reading.TokenLimit, minimum: 1));

            // Held to the total rather than passed through. ContextUsage refuses a conversation
            // larger than everything occupied - correctly, because it would enlarge the effective
            // window and rotate later than the provider's own limit allows - and this property must
            // not throw. A runtime reporting the two out of step is capped, not rejected.
            var conversation = Math.Min(Narrow(reading.ConversationTokens ?? reading.CurrentTokens, minimum: 0), used);

            return ContextUsage.FromProvider(used, window, conversation);
        }
    }

    /// <inheritdoc cref="IProviderSession.SendAsync(string, CancellationToken)"/>
    /// <remarks>
    ///     Forwards to the option-aware overload with <see cref="ProviderCallOptions.Default"/>; kept on
    ///     the class because an interface's default member is not reachable through the class.
    /// </remarks>
    public Task<ProviderTurn> SendAsync(string message, CancellationToken cancellationToken = default) =>
        SendAsync(message, ProviderCallOptions.Default, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>
    ///     <para>
    ///     One prompt, one turn. What the turn did along the way arrives as events rather than in
    ///     the answer, so the observer opens a capture for the turn before the prompt is sent and
    ///     closes it when the send ends, however it ends. Everything read afterwards, the entries, the
    ///     reported error, whether usage was reported and the call facts, comes from that turn's own
    ///     record. The tool calls and results carry the runtime's own call identifiers, so a rotation
    ///     keeps each pair together.
    ///     </para>
    ///     <para>
    ///     The answer is also collected by the observer as the turn's final assistant message, and is
    ///     returned here as well. <see cref="ProviderTurn"/> collapses that: a trailing assistant
    ///     entry whose text is the answer <em>is</em> the answer, and is not recorded twice.
    ///     </para>
    ///     <para>
    ///     Every refusal below happens before the turn is recorded, and the turn's entries reach the
    ///     returned turn only on the successful path, so a refused turn leaves no half-recorded
    ///     history behind.
    ///     </para>
    ///     <para>
    ///     The options are prepared against <see cref="Capabilities"/> before anything else happens, so
    ///     an option Copilot cannot honor fails with nothing sent. An accepted
    ///     <see cref="ProviderCallOptions.MaxToolTurns"/> travels on the request
    ///     (<c>MessageOptions.MaxToolTurns</c>). The metadata is built from what the runtime reported
    ///     during the turn; a fact it did not report is recorded as not reported. The session's AI-credit
    ///     ceiling is reported separately, as
    ///     <see cref="ProviderCallMetadata.ConfiguredSessionMaxAiCredits"/>.
    ///     </para>
    /// </remarks>
    /// <exception cref="ProviderOptionNotSupportedException">
    ///     An option was set that this session does not honor; nothing was sent.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     An option is invalid; nothing was sent.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    ///     The runtime rewrote this session's history, went idle without answering, or answered
    ///     without reporting its occupancy; or the runtime or the SDK failed the turn, raised as a
    ///     redacted copy (an SDK failure of a type outside the base class library arrives as this
    ///     type).
    /// </exception>
    /// <exception cref="IOException">
    ///     The connection to the runtime failed during the turn, raised as a redacted copy.
    /// </exception>
    /// <exception cref="TimeoutException">
    ///     The turn timed out in the SDK, raised as a redacted copy.
    /// </exception>
    public async Task<ProviderTurn> SendAsync(
        string message,
        ProviderCallOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ObjectDisposedException.ThrowIf(IsReleased, this);

        // Refused before anything is built or sent: an option is honored or refused, never ignored.
        var prepared = Capabilities.Prepare(options);

        // A session is refused before it is used again, not only after the failure that spoiled it.
        // Once the runtime has seen a turn this session could not record, everything it holds is
        // ahead of what the engine believes it holds - and a later turn would be a real send against
        // that gap, running this application's tools with their side effects. A host that responds
        // to an InvalidOperationException by retrying, which is the ordinary response, would do it
        // again on every attempt. The first divergence can only be detected after the fact; the
        // sends after it cannot.
        ThrowIfUnusable();

        cancellationToken.ThrowIfCancellationRequested();

        // Open the capture this turn's events are appended to before the runtime can produce
        // anything. It is new and empty, so everything read from it below is this turn's and no
        // other's, and it is closed in every outcome so a stray later event has nowhere to go.
        _observer.BeginTurn();

        var startedAt = _timeProvider.GetUtcNow();
        var timestamp = _timeProvider.GetTimestamp();

        // The send is inside the guard, not before it. Once the prompt has been handed to the
        // runtime this session cannot tell whether it arrived, so a failure here is as uncertain as
        // one after: the runtime may hold a turn the transcript does not, and on a first turn the
        // seeded record has already been consumed and will not be sent again. Retrying on this
        // session would either repeat a turn the runtime took or continue without the history the
        // replacement was seeded with, and neither is detectable from here. The engine's answer to a
        // session it cannot account for is to seed a replacement from the transcript, which is the
        // state known to be good.
        AssistantMessageEvent? answer;
        CopilotTurnRecord turnRecord;
        try
        {
            answer = await _channel
                .SendAndWaitAsync(
                    new MessageOptions
                    {
                        Prompt = TakeMessageToSend(message),
                        MaxToolTurns = prepared.MaxToolTurns is { } turns ? (uint)turns : null,
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            // The runtime's or the SDK's own failure is relayed as a redacted copy of the same kind:
            // its text, its chain and anything an RPC error carries can quote a token, and the
            // original is never handed to a caller. A cancellation carrying nothing to redact passes
            // unchanged.
            var relayed = CopilotSignIn.RedactRelayed(failure, _signIn);
            MarkUnusable(relayed.Message);
            if (ReferenceEquals(relayed, failure))
            {
                throw;
            }

            throw relayed;
        }
        finally
        {
            turnRecord = _observer.EndTurn();
        }

        var duration = _timeProvider.GetElapsedTime(timestamp);

        try
        {
            return CompleteTurn(answer, turnRecord, BuildMetadata(prepared, turnRecord.Call, startedAt, duration));
        }
        catch (Exception failure)
        {
            // A refusal composed below from text already redacted, rethrown unchanged.
            MarkUnusable(failure.Message);
            throw;
        }
    }

    /// <summary>
    ///     Describes one finished call for audit, reporting only what the runtime revealed.
    /// </summary>
    /// <remarks>
    ///     Built from the turn's own record, so a fact the turn did not report is explicitly absent
    ///     however an earlier turn went. The two session-level facts read here, the model the session
    ///     started with and the runtime version, are fixed once the session has started and are
    ///     reported as such, never as evidence of what answered.
    /// </remarks>
    /// <param name="options">The options the call was made with.</param>
    /// <param name="call">What the runtime reported about this turn's model calls.</param>
    /// <param name="startedAt">When the call started.</param>
    /// <param name="duration">How long the call took.</param>
    /// <returns>The call's metadata; every fact the runtime did not report is explicitly absent.</returns>
    private ProviderCallMetadata BuildMetadata(
        ProviderCallOptions options,
        CopilotCallFacts call,
        DateTimeOffset startedAt,
        TimeSpan duration)
    {
        // As the runtime reported it. A call it flagged as cut by content filtering is a
        // content-filter finish whatever string accompanied it.
        ChatFinishReason? finish = call.FinishReason is { } reason ? new ChatFinishReason(reason) : null;
        if (call.ContentFilterTriggered)
        {
            finish = ChatFinishReason.ContentFilter;
        }

        return new ProviderCallMetadata
        {
            Provider = CopilotModelCatalog.ProviderId,
            RequestedModelId = _requestedModelId,

            // Call-level evidence only: the provider's returned identifier, else the model the runtime
            // used for the call. The session's selected model is a different fact, kept separately,
            // and the requested model is a request; neither is evidence of what answered. A dated or
            // different identifier is still an identifier, not a version, so no version is reported.
            ModelId = call.ResponseModel ?? call.Model,
            SessionSelectedModelId = _observer.StartedModel,
            RuntimeVersion = _runtimeVersion ?? _observer.StartedRuntimeVersion,
            Usage = new ProviderTokenUsage(call.InputTokens, call.OutputTokens),
            FinishReason = finish,
            StartedAt = startedAt,
            Duration = duration,
            RequestedOptions = options,

            // Everything the runtime accepts per request travels as the prepared options say.
            SentOptions = options,
            ConfiguredSessionMaxAiCredits = _sessionMaxAiCredits,
            StructuredOutput = StructuredOutputMode.None,
        };
    }

    /// <summary>
    ///     Marks this session unusable after a turn it could not record, so every later send is
    ///     refused naming why.
    /// </summary>
    /// <param name="reason">Why the turn failed; redacted again before it is quoted.</param>
    private void MarkUnusable(string reason) =>
        _unusableReason =
            "A turn was sent to the Copilot runtime but could not be recorded, so the runtime "
            + "may hold a turn this session's transcript does not - and where the turn carried a "
            + "seeded record, that record has been sent and will not be sent again. The session "
            + $"was abandoned rather than reused. The turn failed because: {CopilotSignIn.Redact(_signIn, reason)}";

    /// <summary>
    ///     Turns what the runtime produced into a recorded turn, or refuses it.
    /// </summary>
    /// <remarks>
    ///     Separated from the send so that everything after the runtime has seen the message sits in
    ///     one place, and the caller can treat every failure in it the same way: as the end of the
    ///     session rather than the end of a turn.
    /// </remarks>
    /// <param name="answer">What the runtime answered with, which may be nothing.</param>
    /// <param name="turn">What this turn's own events reported.</param>
    /// <param name="metadata">The call's metadata, recorded on the turn once it is accepted.</param>
    /// <returns>The recorded turn.</returns>
    /// <exception cref="InvalidOperationException">
    ///     The runtime rewrote this session's history, went idle without answering, or answered
    ///     without reporting its occupancy.
    /// </exception>
    private ProviderTurn CompleteTurn(AssistantMessageEvent? answer, CopilotTurnRecord turn, ProviderCallMetadata metadata)
    {
        // Checked first, because it invalidates everything else. AgentKit raises the runtime's
        // compaction threshold clear of the engine's rotation point on a session its own engine
        // drives; if it reshaped the history anyway - compacting, truncating, clearing or rewinding
        // it - the transcript the engine believes it owns
        // no longer describes what the provider holds, and every figure below is about a
        // conversation that no longer exists.
        ThrowIfHistoryRewritten();

        // The runtime went idle without producing an assistant message. Recording an empty answer
        // would hide a runtime failure as a model that had nothing to say, so the error the session
        // reported - when it reported one - is named instead. A message carrying no text is the same
        // silence expressed differently, and is judged the same way: the observer already declines to
        // record one as an entry, so accepting it here would produce a turn with no text and no
        // entries, seeded forward as though the model had answered. The runtime's error is quoted
        // redacted of every token the runtime's sign-in knows.
        if (answer?.Data is not { Content: { Length: > 0 } content })
        {
            var reported = turn.ErrorMessage;
            throw new InvalidOperationException(
                reported is null
                    ? "The Copilot session went idle without producing an assistant message, and "
                      + "reported no error explaining why."
                    : $"The Copilot session went idle without producing an assistant message. The "
                      + $"runtime reported: {CopilotSignIn.Redact(_signIn, reported)}");
        }

        // Knowing when the window is filling is the one thing the session engine needs a token count
        // for, and Copilot reports both figures itself - so an absent reading means something is
        // wrong that an application can see and fix, rather than a number to be estimated around.
        // Asked of this turn rather than of the session: the session's reading is kept between
        // turns so occupancy does not go blank, and a check against it would pass on a previous
        // turn's number, leaving occupancy frozen while the conversation grew.
        if (!turn.UsageReported)
        {
            throw new InvalidOperationException(
                "The Copilot session answered without reporting its token usage, so this session "
                + "cannot tell when its context window is filling. The runtime normally reports "
                + "occupancy and its limit with every turn; a session that stops reporting cannot "
                + "be compacted.");
        }

        return new ProviderTurn(content, turn.Entries, metadata);
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     <para>
    ///     Releases the runtime session this instance owns — on the caller's release and on a
    ///     rotation's failure paths alike — and nothing else. The <see cref="CopilotRuntime"/> is the
    ///     host's: it is shared by every session a rotation creates and outlives all of them, so it
    ///     is disposed by whoever started it and never here.
    ///     </para>
    ///     <para>
    ///     Repeated disposal is permitted, because a rotation and an application's own release may
    ///     both reach the same session.
    ///     </para>
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        IsReleased = true;
        await _channel.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    ///     Takes the text to send, carrying the seeded record ahead of it on the first message.
    /// </summary>
    /// <remarks>
    ///     The record is consumed rather than kept, so it rides exactly one message. Prepending it
    ///     to a message the engine was already sending is what makes a rotation cost one request
    ///     rather than two, and what keeps the material in the conversation channel instead of the
    ///     system one.
    /// </remarks>
    /// <param name="message">The message the caller asked to send.</param>
    /// <returns>The message, preceded by the seeded record where one is still pending.</returns>
    private string TakeMessageToSend(string message)
    {
        if (_historyPreamble is not { } preamble)
        {
            return message;
        }

        _historyPreamble = null;

        return $"{preamble}\n\n{message}";
    }

    /// <summary>
    ///     Refuses the session if an earlier turn left it describing a conversation the runtime no
    ///     longer holds.
    /// </summary>
    /// <remarks>
    ///     One rule for two causes — the runtime rewriting history, and a turn the runtime processed
    ///     that this session could not record — because the consequence is identical: the engine's
    ///     transcript and the runtime's conversation have parted, and nothing this session does
    ///     afterwards can bring them back together.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The session is no longer usable.</exception>
    private void ThrowIfUnusable()
    {
        ThrowIfHistoryRewritten();

        if (_unusableReason is { } reason)
        {
            throw new InvalidOperationException(reason);
        }
    }

    /// <summary>
    ///     Refuses the session if the runtime has rewritten history the engine believes it owns.
    /// </summary>
    /// <remarks>
    ///     Called both before a turn is sent and after it returns, so the failure is raised on the
    ///     turn that first observes the rewrite and on every turn that follows. A single call site
    ///     after the send would report the divergence once and then let the next turn proceed, which
    ///     is the worse half of the problem: the first rewrite can only be detected after the fact,
    ///     but every send after it is avoidable.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    ///     The runtime compacted, truncated, cleared or rewound the session's history.
    /// </exception>
    private void ThrowIfHistoryRewritten()
    {
        if (!_observer.ProviderRewroteHistory)
        {
            return;
        }

        throw new InvalidOperationException(
            "The Copilot runtime rewrote this session's history - it compacted, truncated, cleared or "
            + "rewound it - and AgentKit's session engine believes it owns that history. The engine's "
            + "transcript and the conversation the runtime holds have diverged, and this session cannot "
            + "be used further. The session was created with the runtime's compaction threshold raised "
            + "well above the point the engine rotates at, so the runtime is not expected to reshape the "
            + "conversation on its own. A compaction or truncation most often means one turn returned far "
            + "more material than usual and carried the conversation past the engine's rotation point in "
            + "a single step; a cleared context or a rewound snapshot is an operation on the session "
            + "itself rather than growth, so look for whatever acted on the session outside the engine.");
    }

    /// <summary>
    ///     Narrows one of the runtime's token figures into the range Core's usage shape accepts.
    /// </summary>
    /// <remarks>
    ///     A clamp rather than a checked conversion, for the reason <see cref="CurrentUsage"/> gives:
    ///     reading usage must not fail. Kept as a named method so the narrowing happens in exactly
    ///     one place and a reader can see that it is a clamp on sight.
    /// </remarks>
    /// <param name="value">The figure the runtime reported.</param>
    /// <param name="minimum">The smallest value Core accepts for this figure.</param>
    /// <returns>The figure, held within <paramref name="minimum"/> and <see cref="int.MaxValue"/>.</returns>
    private static int Narrow(long value, int minimum) =>
        (int)Math.Clamp(value, minimum, int.MaxValue);

    /// <summary>
    ///     Holds the window this session accounts against to the host's stated ceiling, if it set one.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Only ever lowers. The runtime's figure is what the conversation may actually reach, so a
    ///     ceiling above it would have the engine believe it has room the provider will not give and
    ///     rotate too late - which is the one direction that loses material rather than costing
    ///     money. Taking the smaller of the two makes the setting unable to do harm however it is
    ///     misused.
    ///     </para>
    ///     <para>
    ///     <b>It is not a cost control, and setting it will cost more rather than less.</b> That is
    ///     worth stating because the opposite is the natural assumption: every turn sends the whole
    ///     conversation again, so carrying a large context looks expensive. Measured against the
    ///     runtime it is not — from the second turn onward the prompt is served from cache almost
    ///     entirely (22,016 cached of 22,125 sent, with the cached figure flat as the conversation
    ///     grew, so
    ///     only each turn's increment is billed). Rotating earlier discards that cached prefix,
    ///     because a replacement session starts a new one, and adds a summarizer call on top.
    ///     </para>
    ///     <para>
    ///     What a ceiling buys is answer quality and observability, not money. A model reasons less
    ///     reliably across a very long context than across a consolidated record of the same
    ///     material, so a host may prefer to rotate sooner. And it is the only way to reach a
    ///     rotation at all against a provider whose smallest window is larger than any conversation
    ///     a test would otherwise produce.
    ///     </para>
    /// </remarks>
    /// <param name="reported">The window the runtime reported, already narrowed.</param>
    /// <returns>The smaller of <paramref name="reported"/> and the host's ceiling.</returns>
    private int CapWindow(int reported) =>
        _maxWindowTokens is { } ceiling ? Math.Min(reported, ceiling) : reported;
}
