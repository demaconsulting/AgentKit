// Copyright (c) DEMA Consulting
// SPDX-License-Identifier: MIT

using System.Globalization;
using DemaConsulting.AgentKit.Core;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Agents.ChatClient;

/// <summary>
///     A provider session over any <see cref="IChatClient"/>, for providers that hold no
///     conversation of their own.
/// </summary>
/// <remarks>
///     <para>
///     <b>One implementation for the whole stateless family.</b> Ollama, OpenAI and AI Foundry all reach
///     this library as an <see cref="IChatClient"/>, and none keeps the conversation: every turn sends the
///     whole message list again. Seeding a session is starting a list; releasing one is forgetting it. The
///     mapping between transcript entries and chat messages therefore exists in a single place.
///     </para>
///     <para>
///     <b>The window is supplied, and optional.</b> An <see cref="IChatClient"/> publishes no context
///     window, so the caller states it once, where the provider is configured. A session built with
///     <em>no</em> window performs no compaction (it reports a window no conversation can fill), which is
///     right for a single, tool-free call.
///     </para>
///     <para>
///     <b>Usage comes from the provider - the last prompt, not the turn's total.</b> The response a
///     tool-using turn returns sums usage across every request, but occupancy is the prompt of the
///     <em>last</em> request. Each turn therefore carries a <see cref="TurnCapture"/> of its own down the
///     pipeline, which a <see cref="RequestFactRecordingChatClient"/> beneath the tool-invoking layer fills
///     with one record per request; the session reads it when the turn completes and keeps nothing of it
///     but the last request's record. A provider that reports no usage is refused for a session with a
///     finite window (opt out with <c>requireUsage: false</c>; the session then never rotates) and is
///     otherwise recorded as not reported, never estimated.
///     </para>
///     <para>
///     <b>Per-call options are honored or refused, never ignored.</b> Options are prepared against
///     <see cref="Capabilities"/>, the profile the host supplied, and forwarded through
///     <see cref="ChatOptions"/>; the adapter cannot verify an arbitrary inner client applied them, which is
///     why the host that knows its client declares the profile. A session built with no tools never places a
///     tool definition on a request.
///     </para>
///     <para>
///     <b>A session is obtained from <see cref="ChatClientProviderSessionFactory"/></b>, which builds the
///     pipeline it runs on. Instances are not safe for concurrent use, consistent with
///     <see cref="IProviderSession"/>.
///     </para>
/// </remarks>
public sealed class ChatClientProviderSession : IProviderSession
{
    /// <summary>
    ///     The label introducing a seeded tool result, so the model reads it as an answer a tool
    ///     gave rather than as something the assistant asserted.
    /// </summary>
    private const string ToolResultPrefix = "Tool result: ";

    /// <summary>
    ///     The <see cref="ChatOptions.AdditionalProperties"/> key the OpenAI-compatible mapping
    ///     (<c>Microsoft.Extensions.AI.OpenAI</c>) reads to send <c>strict</c> in a JSON-schema response format.
    /// </summary>
    private const string StrictKey = "strict";

    /// <summary>
    ///     The client carrying each turn.
    /// </summary>
    private readonly IChatClient _client;

    /// <summary>
    ///     The tools the agent may call, or <see langword="null"/> when it may call none.
    /// </summary>
    /// <remarks>
    ///     Null rather than empty, so a session with no tools places no tool definition, not even an
    ///     empty list, on any request.
    /// </remarks>
    private readonly AITool[]? _tools;

    /// <summary>
    ///     The per-session settings the factory resolved: declared options, usage policy and the
    ///     facts needed to report a call.
    /// </summary>
    private readonly ChatClientSessionSettings _settings;

    /// <summary>
    ///     The whole conversation, resent on every turn because the provider holds none of it.
    /// </summary>
    private readonly List<ChatMessage> _messages = [];

    /// <summary>
    ///     Why the session was retired, or <see langword="null"/> while it is usable.
    /// </summary>
    /// <remarks>
    ///     Set when a turn fails after the provider had already completed it, so the provider (and
    ///     any tools it ran) is past the transcript. Every later send then fails with this reason
    ///     rather than repeating work against a history that no longer matches.
    /// </remarks>
    private string? _retiredBecause;

    /// <summary>
    ///     The last request of the most recent turn that completed, or <see langword="null"/> before
    ///     one has.
    /// </summary>
    /// <remarks>
    ///     An immutable record replaced wholesale when a turn completes and never otherwise, so it always
    ///     describes the conversation the transcript holds: a turn that fails, is canceled or is refused
    ///     leaves it, like the transcript, as it was.
    /// </remarks>
    private RequestFacts? _lastCompletedRequest;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ChatClientProviderSession"/> class.
    /// </summary>
    /// <param name="client">The chat client carrying each turn. Must not be <see langword="null"/>.</param>
    /// <param name="seed">What the session starts from. Must not be <see langword="null"/>.</param>
    /// <param name="windowTokens">
    ///     The provider's context window in tokens, or <see langword="null"/> for no compaction.
    ///     Must be positive when given. Read it from the provider where it can be - Ollama publishes
    ///     the loaded model's context length - or state the window of the model the application
    ///     chose.
    /// </param>
    /// <param name="settings">The settings the factory resolved for this session.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="client"/>, <paramref name="seed"/> or <paramref name="settings"/> is
    ///     <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="windowTokens"/> is not positive.</exception>
    internal ChatClientProviderSession(
        IChatClient client,
        ProviderSessionSeed seed,
        int? windowTokens,
        ChatClientSessionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(seed);
        ArgumentNullException.ThrowIfNull(settings);

        if (windowTokens is { } window)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(window);
        }

        _client = client;
        _settings = settings;
        WindowTokens = windowTokens;

        if (!string.IsNullOrEmpty(seed.Instructions))
        {
            _messages.Add(new ChatMessage(ChatRole.System, seed.Instructions));
        }

        foreach (var entry in seed.History)
        {
            _messages.Add(ToChatMessage(entry));
        }

        if (seed.Tools.Count > 0)
        {
            _tools = [.. seed.Tools];
        }
    }

    /// <summary>
    ///     Gets the provider's context window in tokens as supplied at construction, or
    ///     <see langword="null"/> when the session performs no compaction.
    /// </summary>
    public int? WindowTokens { get; }

    /// <inheritdoc/>
    /// <remarks>
    ///     The options the factory was told this session's client honors; see
    ///     <see cref="ChatClientProviderSessionFactory"/>.
    /// </remarks>
    public ProviderCapabilities Capabilities => _settings.Capabilities;

    /// <inheritdoc/>
    /// <remarks>
    ///     <para>
    ///     The provider's own count of the last prompt it was sent, taken against the window this session
    ///     was given - the occupancy a rotation decision needs, not the larger total a tool-using turn is
    ///     billed for. It is the last request of the most recent turn that completed, so it always
    ///     describes the conversation the transcript holds: a turn that fails, is canceled or is refused
    ///     leaves it as it was. Before the first turn it is zero, because nothing has been sent.
    ///     </para>
    ///     <para>
    ///     <b>A provider that answers without reporting usage is never guessed at.</b> For a session with a
    ///     finite window usage is required by default: such a turn is refused with an error naming
    ///     <c>requireUsage</c> and <c>windowTokens</c>, before anything is recorded. The provider (and any
    ///     tools it ran) has by then completed the turn, so the session is <em>retired</em>: every later send
    ///     fails with the reason. Only a session with no window, or built with <c>requireUsage: false</c>,
    ///     records the turn with usage not reported and occupancy zero; it never rotates.
    ///     </para>
    ///     <para>
    ///     With no window the reported window is <see cref="int.MaxValue"/>, so a
    ///     <see cref="CompactingAgentSession"/> over this session never rotates.
    ///     </para>
    /// </remarks>
    public ContextUsage CurrentUsage
    {
        get
        {
            var window = WindowTokens ?? int.MaxValue;

            if (_lastCompletedRequest?.InputTokens is not { } reported)
            {
                return ContextUsage.FromProvider(0, window, 0);
            }

            // Reported as it came back, including past the window. A provider that has overrun its
            // own limit is the condition an application most needs to see, and clamping it to the
            // window would report a session at exactly full whether it had overrun by forty tokens
            // or by forty thousand. The rotation decision is the same either way; the reporting is
            // not.
            var used = (int)Math.Min(reported, int.MaxValue);
            return ContextUsage.FromProvider(used, window, used);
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
    ///     The options are prepared against <see cref="Capabilities"/> before a request is made, so an
    ///     option the profile does not declare fails with nothing sent
    ///     (<see cref="ProviderOptionNotSupportedException"/>), and so does an invalid value or one
    ///     outside the declared limits, such as an Ollama seed beyond 32 bits
    ///     (<see cref="ArgumentOutOfRangeException"/>; the seed is refused, never narrowed).
    ///     Accepted options reach the provider through <see cref="ChatOptions"/>; a value the
    ///     session's model selection also carries (the output-token ceiling) is overridden by the
    ///     per-call one. The metadata on the returned turn records the request and what was sent.
    ///     </para>
    ///     <para>
    ///     <b>A failure after the provider completed the turn retires the session.</b> Once the
    ///     provider has answered, tools it ran have had their effects, so a refusal for missing usage
    ///     or a failure building the turn cannot leave the session as it was. The transcript is not
    ///     updated, and every later send throws <see cref="InvalidOperationException"/> naming the
    ///     reason; the application creates a new session. A failure of the provider itself, or a
    ///     cancellation, leaves the session as it was.
    ///     </para>
    ///     <para>
    ///     A session built with no tools sends no tool definition: the request options carry no
    ///     <see cref="ChatOptions.Tools"/> at all, whether or not other options are set.
    ///     </para>
    ///     <para>
    ///     <b>Every turn is described by its own requests.</b> The turn creates a <see cref="TurnCapture"/>,
    ///     which is the only place the facts of its requests are held, and drops it when the turn ends.
    ///     The metadata, the usage requirement and the occupancy the next
    ///     <see cref="CurrentUsage"/> reports are all taken from it, so nothing a previous turn reported
    ///     can appear in this one, including when this one reports nothing.
    ///     </para>
    /// </remarks>
    public async Task<ProviderTurn> SendAsync(
        string message,
        ProviderCallOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ObjectDisposedException.ThrowIf(IsReleased, this);

        if (_retiredBecause is not null)
        {
            throw new InvalidOperationException(
                "This session was retired because a turn the provider had already completed could not be recorded: "
                + _retiredBecause
                + " The provider, and any tools it ran, are past this session's transcript, so sending again could "
                + "repeat work against a history that no longer matches. Create a new session to continue.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Refused before anything is built or sent: an option is honored or refused, never ignored.
        var prepared = _settings.Capabilities.Prepare(options);

        // Answer first, record second. The turn is sent as this conversation plus the new message
        // without either joining it, so a provider that fails, times out or is cancelled mid-flight
        // leaves this session exactly as it was - which is what the session contract promises a
        // caller, and what the in-memory provider models. Appending before the call leaves a user
        // message with no answer beside it, which the next turn would send again.
        var outgoing = new List<ChatMessage>(_messages) { new(ChatRole.User, message) };

        // Created for this turn only and dropped with it: the facts of this turn's requests are held
        // here and nowhere else, so none of a previous turn's can be read as this one's and a
        // provider that reported once and then stopped cannot leave an earlier figure standing.
        var capture = new TurnCapture();

        var startedAt = _settings.TimeProvider.GetUtcNow();
        var timestamp = _settings.TimeProvider.GetTimestamp();

        var response = await _client.GetResponseAsync(outgoing, BuildChatOptions(prepared, capture), cancellationToken)
            .ConfigureAwait(false);

        var duration = _settings.TimeProvider.GetElapsedTime(timestamp);

        // The provider has answered, and with it any tool calls the invoking layer ran for the turn:
        // its state and their side effects have advanced. Everything below that can fail therefore
        // fails a turn this session can no longer take back, so the session is retired rather than
        // left reusable over a transcript that no longer matches the provider. The turn is built
        // completely before the transcript is touched, so a failure never leaves it half-updated.
        ProviderTurn turn;
        try
        {
            // The last request of the turn is the conversation. A host that asked for usage is
            // refused a turn whose last request reported none. Otherwise the turn stands with usage
            // recorded as not reported, never as a guess.
            if (_settings.RequireUsage && capture.LastRequest?.InputTokens is null)
            {
                throw new InvalidOperationException(BuildUsageRequiredMessage());
            }

            var entries = new List<TranscriptEntry>();
            foreach (var produced in response.Messages)
            {
                entries.AddRange(ToTranscriptEntries(produced));
            }

            turn = new ProviderTurn(response.Text, entries, BuildMetadata(prepared, startedAt, duration, capture));
        }
        catch (Exception exception)
        {
            _retiredBecause = exception.Message;
            throw;
        }

        // The turn stands: the message and everything the provider produced join the conversation
        // together, so the next turn sends a history matching what the provider has already seen,
        // and the occupancy becomes this turn's last request.
        _messages.AddRange(outgoing[^1..]);
        _messages.AddRange(response.Messages);
        _lastCompletedRequest = capture.LastRequest;

        return turn;
    }

    /// <summary>
    ///     Builds the message for a provider that answered without reporting the usage the host required.
    /// </summary>
    /// <returns>The message, naming the missing fact, the window, the settings and the remedy.</returns>
    private string BuildUsageRequiredMessage()
    {
        var windowClause = WindowTokens is { } window
            ? $"so this session cannot tell when its {window.ToString("N0", CultureInfo.InvariantCulture)}-token context window is filling and would never compact. "
            : "so this session cannot tell when its context window is filling. ";

        return "The provider answered without reporting token usage, " + windowClause
            + "Use a chat client that reports usage or wrap this one in an implementation that does; "
            + "or, if this conversation need not compact, build the factory with requireUsage: false "
            + "(the session then never rotates). A single call needs no windowTokens at all. "
            + "The provider had already completed the turn, so this session is retired: "
            + "create a new session to continue.";
    }

    /// <summary>
    ///     Builds the request options for one call: the tools, if any, every option set, and the turn's
    ///     capture.
    /// </summary>
    /// <remarks>
    ///     A session with no tools never sets <see cref="ChatOptions.Tools"/>, so no tool definition -
    ///     not even an empty list - reaches the provider. The capture travels in
    ///     <see cref="ChatOptions.AdditionalProperties"/> and is removed by the recorder before the
    ///     request reaches the client it wraps.
    /// </remarks>
    /// <param name="options">The call's options, already validated and checked.</param>
    /// <param name="capture">The capture the turn's requests record into.</param>
    /// <returns>The options to send.</returns>
    private ChatOptions BuildChatOptions(ProviderCallOptions options, TurnCapture capture)
    {
        var chatOptions = new ChatOptions
        {
            AdditionalProperties = new AdditionalPropertiesDictionary { [TurnCapture.Key] = capture },
        };

        if (_tools is not null)
        {
            chatOptions.Tools = [.. _tools];
        }

        // Set only when asked, so a call that asks for nothing leaves the client's and the
        // selection's own values in force. The selection decorator fills the ceiling only when it is
        // unset, which is what makes the per-call value win.
        chatOptions.MaxOutputTokens = options.MaxOutputTokens;
        chatOptions.Temperature = options.Temperature;
        chatOptions.Seed = options.Seed;

        if (options.ResponseFormat is not ChatResponseFormatText)
        {
            chatOptions.ResponseFormat = options.ResponseFormat;
        }

        // The OpenAI-compatible mapping (Microsoft.Extensions.AI.OpenAI) reads the strict flag from
        // the key "strict"; other providers ignore it. A schema is always sent strict. Pinned by a
        // wire test.
        if (options.ResponseFormat is ChatResponseFormatJson { Schema: not null })
        {
            chatOptions.AdditionalProperties[StrictKey] = true;
        }

        return chatOptions;
    }

    /// <summary>
    ///     Describes one finished call for audit, reporting only what the provider revealed.
    /// </summary>
    /// <remarks>
    ///     The model, revision, catalog observation and finish reason are those of the turn's last
    ///     request, and the usage is the sum over its requests that every one reported; all come from the
    ///     capture alone. The model identifier is what the last request's response named; it is never
    ///     filled from the selection, the client's default or an earlier request.
    /// </remarks>
    /// <param name="options">The prepared options the call was made with.</param>
    /// <param name="startedAt">When the call started.</param>
    /// <param name="duration">How long it took.</param>
    /// <param name="capture">The facts of the turn's requests.</param>
    /// <returns>The call's metadata; every fact the provider did not reveal is explicitly absent.</returns>
    private ProviderCallMetadata BuildMetadata(
        ProviderCallOptions options,
        DateTimeOffset startedAt,
        TimeSpan duration,
        TurnCapture capture) =>
        new()
        {
            Provider = _settings.ProviderName,
            RequestedModelId = _settings.RequestedModelId,
            ModelId = capture.LastRequest?.ModelId,
            ModelVersion = capture.LastRequest?.ModelVersion,
            CatalogObservation = capture.LastRequest?.CatalogObservation,
            Usage = capture.Usage,
            FinishReason = capture.LastRequest?.FinishReason,
            StartedAt = startedAt,
            Duration = duration,
            RequestedOptions = options,
            SentOptions = options with { MaxOutputTokens = options.MaxOutputTokens ?? _settings.SelectionMaxOutputTokens },
            StructuredOutput = options.ResponseFormat is ChatResponseFormatJson { Schema: not null }
                ? StructuredOutputMode.Native
                : StructuredOutputMode.None,
        };

    /// <summary>
    ///     Gets a value indicating whether this session has been released.
    /// </summary>
    public bool IsReleased { get; private set; }

    /// <inheritdoc/>
    /// <remarks>
    ///     The provider holds nothing to release, so this forgets the conversation and marks the
    ///     session spent. The client itself is not disposed: it was supplied by the caller, is
    ///     shared by every session a rotation creates, and outlives all of them.
    /// </remarks>
    public ValueTask DisposeAsync()
    {
        IsReleased = true;
        _messages.Clear();
        return default;
    }

    /// <summary>
    ///     Renders one transcript entry as the chat message a provider expects.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A tool call and its result are carried as labeled assistant text rather than as
    ///     function-call content, because a seeded history is a record of what happened rather than
    ///     a live exchange: the call has already been answered, and replaying it as a pending call
    ///     invites a provider to answer it again. A rotation can also separate a call from its
    ///     result, and a call replayed as function-call content with no result behind it is exactly
    ///     the pending call this avoids.
    ///     </para>
    ///     <para>
    ///     A result is not carried on a tool-role message either, even though that reads as the
    ///     natural home for it. A tool-role message is addressed by call identifier on the wire, so
    ///     one carrying only text cannot be represented: the OpenAI family maps tool-role content to
    ///     a message only when it is <c>FunctionResultContent</c>, and drops anything else without
    ///     an error. The result would vanish from the seed after every rotation, leaving the model a
    ///     conversation in which it called a tool and was never told the answer. Labeled text is
    ///     understood by every provider and can be dropped by none.
    ///     </para>
    /// </remarks>
    /// <param name="entry">The entry to render.</param>
    /// <returns>The chat message carrying it.</returns>
    private static ChatMessage ToChatMessage(TranscriptEntry entry) => entry.Kind switch
    {
        TranscriptEntryKind.UserMessage => new ChatMessage(ChatRole.User, entry.Text),
        TranscriptEntryKind.ToolResult => new ChatMessage(ChatRole.Assistant, $"{ToolResultPrefix}{entry.Text}"),
        _ => new ChatMessage(ChatRole.Assistant, entry.Text),
    };

    /// <summary>
    ///     Records what one message a provider produced contributed to the history.
    /// </summary>
    /// <remarks>
    ///     Tool calls and their results are recorded as the pairs this library's transcript expects,
    ///     carrying the provider's own call identifier so a rotation can keep them together. A
    ///     message holding neither is recorded as the assistant text it is.
    /// </remarks>
    /// <param name="message">The message the provider produced.</param>
    /// <returns>The transcript entries it contributes, in order.</returns>
    private static IEnumerable<TranscriptEntry> ToTranscriptEntries(ChatMessage message)
    {
        var recorded = false;

        foreach (var content in message.Contents)
        {
            switch (content)
            {
                case FunctionCallContent call:
                    recorded = true;
                    yield return TranscriptEntry.ToolCall(
                        call.CallId,
                        $"{call.Name}({FormatArguments(call.Arguments)})");
                    break;

                case FunctionResultContent result:
                    recorded = true;
                    yield return TranscriptEntry.ToolResult(
                        result.CallId,
                        result.Result?.ToString() ?? string.Empty);
                    break;

                default:
                    break;
            }
        }

        // Only when the message carried no tool traffic, so an answer delivered alongside a call is
        // not recorded twice.
        if (!recorded && !string.IsNullOrEmpty(message.Text))
        {
            yield return TranscriptEntry.Assistant(message.Text);
        }
    }

    /// <summary>
    ///     Renders a tool call's arguments compactly for the transcript.
    /// </summary>
    /// <remarks>
    ///     The transcript is read by a summarizer rather than executed, so the arguments are
    ///     recorded for what they say about the call rather than to be parsed back.
    /// </remarks>
    /// <param name="arguments">The arguments, or <see langword="null"/> when the call took none.</param>
    /// <returns>The rendered arguments.</returns>
    private static string FormatArguments(IDictionary<string, object?>? arguments) =>
        arguments is null || arguments.Count == 0
            ? string.Empty
            : string.Join(", ", arguments.Select(pair => $"{pair.Key}: {pair.Value}"));
}

/// <summary>
///     What the factory resolved for one session: the options it honors, whether usage is required,
///     and the facts needed to describe a call.
/// </summary>
/// <param name="Capabilities">The profile the host declared for the session's client.</param>
/// <param name="RequireUsage">Whether a turn that reports no usage is refused.</param>
/// <param name="ProviderName">The provider's name, for the call metadata.</param>
/// <param name="RequestedModelId">The model the host's selection named, or <see langword="null"/>.</param>
/// <param name="SelectionMaxOutputTokens">The selection's output ceiling, or <see langword="null"/>.</param>
/// <param name="TimeProvider">The clock timing each call.</param>
internal sealed record ChatClientSessionSettings(
    ProviderCapabilities Capabilities,
    bool RequireUsage,
    string ProviderName,
    string? RequestedModelId,
    int? SelectionMaxOutputTokens,
    TimeProvider TimeProvider);
