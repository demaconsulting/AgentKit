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
///     <b>One implementation for the whole stateless family.</b> Ollama, OpenAI and AI Foundry all
///     reach this library as an <see cref="IChatClient"/>, and none of them keeps the conversation:
///     every turn sends the whole message list again. Seeding a session is therefore starting a list,
///     and releasing one is forgetting it. Writing that once means the mapping between this
///     library's transcript entries and chat messages - the part most likely to rot, because
///     tool-calling shapes differ between providers - exists in a single place.
///     </para>
///     <para>
///     <b>The window is supplied, because only the caller can know it - and is optional.</b> An
///     <see cref="IChatClient"/> publishes no context window: the abstraction exposes a provider
///     name, a provider URI and a default model identifier, and nothing about limits. One layer
///     down the number is nearly always available - Ollama reports the loaded model's context
///     length and takes a configured one, and for a hosted model the window is a published property
///     of the model an application has already chosen. So it is asked for here, once, where the
///     provider is configured, rather than guessed at by this library or defaulted to a number that
///     would be wrong for most callers. A session built with <em>no</em> window performs no
///     compaction: it reports a window no conversation can fill, so a
///     <see cref="CompactingAgentSession"/> over it never rotates. That is the right shape for a
///     single, tool-free call, which has no conversation to compact.
///     </para>
///     <para>
///     <b>Usage comes from the provider, because it is the only honest source - but from the last
///     prompt, not from the turn's total.</b> A tool-using turn is several requests, and the
///     <see cref="ChatResponse"/> the tool-invoking layer finally returns carries usage summed
///     across all of them. The occupancy a rotation decision needs is the prompt of the
///     <em>last</em> request, because by then the tool calls and their results are part of the
///     conversation being sent; a <see cref="PromptSizeRecordingChatClient"/> installed beneath that
///     layer sees each request separately and holds that figure. Every provider reached this way
///     reports usage; one that does not is refused for a session with a finite window (a host that
///     does not need compaction opts out with <c>requireUsage: false</c>, and the session then never
///     rotates) and is <em>recorded as not reported</em> on the turn's metadata otherwise, never
///     estimated around.
///     </para>
///     <para>
///     <b>Per-call options are honored or refused, never ignored.</b> The session forwards options
///     through <see cref="ChatOptions"/> and declares which ones through
///     <see cref="Capabilities"/>; an option outside that declaration is refused before a request is
///     made. It cannot verify that an arbitrary inner client honored what it forwarded, which is why
///     the factory takes the set of supported options from the host that knows its client. In a
///     session built with no tools no tool definition is ever placed on a request.
///     </para>
///     <para>
///     <b>A session is obtained from <see cref="ChatClientProviderSessionFactory"/>.</b> That
///     factory builds the pipeline this session runs on, and is the only thing that can: a client
///     without the recorder beneath it reports no prompt size, and one without the tool-invoking
///     layer above it emits tool calls nothing answers.
///     </para>
///     <para>
///     Instances are not safe for concurrent use, consistent with <see cref="IProviderSession"/>.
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
    ///     Sees each request a turn makes, so occupancy is the last prompt rather than their sum.
    /// </summary>
    private readonly PromptSizeRecordingChatClient _recorder;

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
    ///     Initializes a new instance of the <see cref="ChatClientProviderSession"/> class.
    /// </summary>
    /// <param name="client">The chat client carrying each turn. Must not be <see langword="null"/>.</param>
    /// <param name="recorder">Sees each request a turn makes, underneath tool invocation.</param>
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
        PromptSizeRecordingChatClient recorder,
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
        _recorder = recorder;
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
    ///     The provider's own count of the last prompt it was sent, which is exactly the occupancy a
    ///     rotation decision needs, taken against the window this session was given. Deliberately not
    ///     the total a tool-using turn is billed for, which is larger than the conversation ever was.
    ///     </para>
    ///     <para>
    ///     <b>Before the first turn it is zero, because nothing has been sent.</b> A stateless
    ///     provider receives the conversation with the request, so a session that has not sent one
    ///     occupies nothing of the provider's window - including immediately after a rotation, when
    ///     the replacement holds a seed the provider has not seen yet.
    ///     </para>
    ///     <para>
    ///     <b>A provider that answers without reporting usage is never guessed at.</b> Knowing when
    ///     the window is filling is the one thing this library needs a token count for, and
    ///     estimating it would mean quietly guessing forever at the single fact the whole
    ///     arrangement turns on. For a session with a finite window, usage is therefore required by
    ///     default: a turn the provider answers without reporting it is refused with an error naming
    ///     <c>requireUsage</c> and <c>windowTokens</c>, before anything is recorded. The provider
    ///     (and any tools it ran) has by then completed the turn, so the session is <em>retired</em>:
    ///     every later send fails with the reason instead of repeating work against a transcript that
    ///     no longer matches the provider. Only a session
    ///     with no window, or a factory built with <c>requireUsage: false</c>, records the turn with
    ///     usage <em>not reported</em> and occupancy at zero; such a session never rotates, because
    ///     compaction cannot happen without usage.
    ///     </para>
    ///     <para>
    ///     <b>With no window there is no compaction.</b> The window reported is
    ///     <see cref="int.MaxValue"/>, which no conversation can fill, so the occupancy is still
    ///     reported but a <see cref="CompactingAgentSession"/> over this session never rotates.
    ///     </para>
    /// </remarks>
    public ContextUsage CurrentUsage
    {
        get
        {
            var window = WindowTokens ?? int.MaxValue;

            if (_recorder.LastPromptTokens is not { } reported)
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

    /// <inheritdoc/>
    public Task<ProviderTurn> SendAsync(string message, CancellationToken cancellationToken = default) =>
        SendAsync(message, ProviderCallOptions.Default, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>
    ///     <para>
    ///     The options are validated and checked against <see cref="Capabilities"/> before a request
    ///     is made, so an option the client was not declared to honor fails with nothing sent
    ///     (<see cref="ProviderOptionNotSupportedException"/>), and so does a value outside the range the
    ///     declaration allows, such as an Ollama seed beyond 32 bits
    ///     (<see cref="ArgumentOutOfRangeException"/>; the seed is refused, never narrowed).
    ///     Accepted options reach the provider through <see cref="ChatOptions"/>; a value the
    ///     session's model selection also carries (the output-token ceiling) is overridden by the
    ///     per-call one. The metadata on the returned turn records the options the call ran with.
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
    /// </remarks>
    public async Task<ProviderTurn> SendAsync(
        string message,
        ProviderCallOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(options);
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
        options.Validate();
        _settings.Capabilities.ThrowIfUnsupported(options);

        // Answer first, record second. The turn is sent as this conversation plus the new message
        // without either joining it, so a provider that fails, times out or is cancelled mid-flight
        // leaves this session exactly as it was - which is what the session contract promises a
        // caller, and what the in-memory provider models. Appending before the call leaves a user
        // message with no answer beside it, which the next turn would send again.
        var outgoing = new List<ChatMessage>(_messages) { new(ChatRole.User, message) };

        // Cleared so the refusal below means what it says: that no request of *this* turn reported
        // usage. Left standing, a provider that reported once and then stopped would freeze
        // occupancy at that first figure, never reach the rotation threshold again, and grow the
        // conversation without limit.
        _recorder.Forget();

        var startedAt = _settings.TimeProvider.GetUtcNow();
        var timestamp = _settings.TimeProvider.GetTimestamp();

        var response = await _client.GetResponseAsync(outgoing, BuildChatOptions(options), cancellationToken)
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
            // The recorder underneath has the prompt size of the last request it took to get there. A
            // host that asked for usage is refused a turn that reported none. Otherwise the turn
            // stands with usage recorded as not reported, never as a guess.
            if (_settings.RequireUsage && _recorder.LastPromptTokens is null)
            {
                throw new InvalidOperationException(BuildUsageRequiredMessage());
            }

            var entries = new List<TranscriptEntry>();
            foreach (var produced in response.Messages)
            {
                entries.AddRange(ToTranscriptEntries(produced));
            }

            turn = new ProviderTurn(response.Text, entries, BuildMetadata(options, response, startedAt, duration));
        }
        catch (Exception exception)
        {
            _retiredBecause = exception.Message;
            throw;
        }

        // The turn stands: the message and everything the provider produced join the conversation
        // together, so the next turn sends a history matching what the provider has already seen.
        _messages.AddRange(outgoing[^1..]);
        _messages.AddRange(response.Messages);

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
    ///     Builds the request options for one call: the tools, if any, and every option set.
    /// </summary>
    /// <remarks>
    ///     <b>Null when there is nothing to carry.</b> A session with no tools and a call with no
    ///     options sends no options at all, and a session with no tools never sets
    ///     <see cref="ChatOptions.Tools"/>, so no tool definition - not even an empty list - reaches
    ///     the provider.
    /// </remarks>
    /// <param name="options">The call's options, already validated and checked.</param>
    /// <returns>The options to send, or <see langword="null"/> for none.</returns>
    private ChatOptions? BuildChatOptions(ProviderCallOptions options)
    {
        if (_tools is null && options.Requested.Count == 0)
        {
            return null;
        }

        var chatOptions = new ChatOptions();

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

        switch (options.ResponseFormat)
        {
            case ProviderResponseFormat.JsonSchemaFormat schema:
                chatOptions.ResponseFormat = ChatResponseFormat.ForJsonSchema(
                    schema.Schema,
                    schema.Name,
                    schema.Description);

                // The OpenAI-compatible mapping (Microsoft.Extensions.AI.OpenAI) reads the strict flag
                // from the key "strict"; other providers ignore it. Pinned by a wire test.
                chatOptions.AdditionalProperties = new AdditionalPropertiesDictionary
                {
                    [StrictKey] = schema.Strict,
                };
                break;

            case { Kind: ProviderResponseFormatKind.Json }:
                chatOptions.ResponseFormat = ChatResponseFormat.Json;
                break;

            default:
                break;
        }

        return chatOptions;
    }

    /// <summary>
    ///     Describes one finished call for audit, reporting only what the provider revealed.
    /// </summary>
    /// <param name="options">The options the call was made with.</param>
    /// <param name="response">The response the turn finished with.</param>
    /// <param name="startedAt">When the call started.</param>
    /// <param name="duration">How long it took.</param>
    /// <returns>The call's metadata; every fact the provider did not reveal is explicitly absent.</returns>
    private ProviderCallMetadata BuildMetadata(
        ProviderCallOptions options,
        ChatResponse response,
        DateTimeOffset startedAt,
        TimeSpan duration)
    {
        var (finish, rawFinish) = MapFinishReason(_recorder.LastFinishReason ?? response.FinishReason);

        return new ProviderCallMetadata
        {
            Provider = _settings.ProviderName,
            // Only what the provider returned: the model the selection asked for or the client's
            // default is a request, not a fact, since a routing or fallback provider may serve another.
            ModelId = _recorder.LastModelId ?? response.ModelId,
            ModelVersion = _recorder.LastModelVersion ?? ReadVersion(response),
            Usage = new ProviderTokenUsage(response.Usage?.InputTokenCount, response.Usage?.OutputTokenCount),
            FinishReason = finish,
            RawFinishReason = rawFinish,
            StartedAt = startedAt,
            Duration = duration,
            EffectiveOptions = options with
            {
                MaxOutputTokens = options.MaxOutputTokens ?? _settings.SelectionMaxOutputTokens,
            },
            StructuredOutput = options.ResponseFormat.Kind == ProviderResponseFormatKind.JsonSchema
                ? StructuredOutputMode.Native
                : StructuredOutputMode.None,
        };
    }

    /// <summary>
    ///     Reads the model version a decorator stamped on a response, if one did.
    /// </summary>
    /// <param name="response">The response.</param>
    /// <returns>The version, or <see langword="null"/> when none was stamped.</returns>
    internal static string? ReadVersion(ChatResponse response)
    {
        return response.AdditionalProperties is { } properties
            && properties.TryGetValue(ProviderCallMetadata.ModelVersionKey, out var value)
            && value is string version
            && !string.IsNullOrWhiteSpace(version)
                ? version
                : null;
    }

    /// <summary>
    ///     Maps a provider's finish reason to the library's, keeping the raw string for one it has no
    ///     name for.
    /// </summary>
    /// <param name="reason">The provider's finish reason, if it gave one.</param>
    /// <returns>The mapped reason and, for an unnamed one, the provider's own string.</returns>
    internal static (ProviderFinishReason Reason, string? Raw) MapFinishReason(ChatFinishReason? reason)
    {
        if (reason is not { } value)
        {
            return (ProviderFinishReason.NotReported, null);
        }

        if (value == ChatFinishReason.Stop)
        {
            return (ProviderFinishReason.Stop, null);
        }

        if (value == ChatFinishReason.Length)
        {
            return (ProviderFinishReason.Length, null);
        }

        if (value == ChatFinishReason.ContentFilter)
        {
            return (ProviderFinishReason.ContentFilter, null);
        }

        if (value == ChatFinishReason.ToolCalls)
        {
            return (ProviderFinishReason.ToolCalls, null);
        }

        return string.Equals(value.Value, "error", StringComparison.OrdinalIgnoreCase)
            ? (ProviderFinishReason.Error, null)
            : (ProviderFinishReason.Other, value.Value);
    }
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
/// <param name="Capabilities">The per-call options the session's client is declared to honor.</param>
/// <param name="RequireUsage">Whether a turn that reports no usage is refused.</param>
/// <param name="ProviderName">The provider's name, for the call metadata.</param>
/// <param name="SelectionMaxOutputTokens">The selection's output ceiling, or <see langword="null"/>.</param>
/// <param name="TimeProvider">The clock timing each call.</param>
internal sealed record ChatClientSessionSettings(
    ProviderCapabilities Capabilities,
    bool RequireUsage,
    string ProviderName,
    int? SelectionMaxOutputTokens,
    TimeProvider TimeProvider);
