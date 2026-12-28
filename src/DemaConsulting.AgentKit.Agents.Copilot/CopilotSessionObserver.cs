using DemaConsulting.AgentKit.Core;
using Microsoft.Copilot;

namespace DemaConsulting.AgentKit.Agents.Copilot;

/// <summary>
///     One reading of how full a Copilot session is, as the runtime reported it.
/// </summary>
/// <remarks>
///     A snapshot rather than a reference to the SDK's own event data, because that data is mutable
///     and belongs to the runtime. The figures are kept in the runtime's own currency —
///     <see cref="long"/> — and narrowed only where they are handed to Core, so the narrowing
///     happens in one visible place.
/// </remarks>
/// <param name="CurrentTokens">The tokens the runtime says the session currently occupies.</param>
/// <param name="TokenLimit">The window the runtime says it will hold.</param>
/// <param name="ConversationTokens">
///     The part of <paramref name="CurrentTokens"/> the runtime attributes to the conversation, or
///     <see langword="null"/> when it reported no split.
/// </param>
internal sealed record CopilotUsageReading(long CurrentTokens, long TokenLimit, long? ConversationTokens);

/// <summary>
///     What the runtime reported about the model calls of one turn, for the call's audit record.
/// </summary>
/// <remarks>
///     A turn can make several model calls (a tool loop), so tokens are summed over them and the model,
///     provider-returned model and finish reason are those of the <em>last</em> call, the one that
///     produced the answer. A figure the runtime did not report stays <see langword="null"/>: it is
///     never estimated and never zero.
/// </remarks>
/// <param name="InputTokens">
///     The input tokens summed over the turn's calls, or <see langword="null"/> when no call reported
///     any or any call omitted them (a partial subtotal is not reported).
/// </param>
/// <param name="OutputTokens">
///     The output tokens summed over the turn's calls, or <see langword="null"/> when no call reported
///     any or any call omitted them.
/// </param>
/// <param name="Model">The model the last call used, or <see langword="null"/> when no call reported one.</param>
/// <param name="ResponseModel">The model identifier the provider returned for the last call, or <see langword="null"/>.</param>
/// <param name="FinishReason">The last call's finish reason in the runtime's vocabulary, or <see langword="null"/>.</param>
/// <param name="ContentFilterTriggered">Whether the last call reported being cut by content filtering.</param>
/// <param name="ModelCalls">How many model calls the runtime reported for the turn.</param>
internal sealed record CopilotCallFacts(
    long? InputTokens,
    long? OutputTokens,
    string? Model,
    string? ResponseModel,
    string? FinishReason,
    bool ContentFilterTriggered,
    int ModelCalls);

/// <summary>
///     Watches one Copilot session's event stream, holding what the adapter above it cannot
///     otherwise see: how full the session is, what the current turn did, and whether the runtime
///     rewrote history behind AgentKit's back.
/// </summary>
/// <remarks>
///     <para>
///     <b>A Copilot turn reveals itself through events, not a return value.</b> <c>SendAndWaitAsync</c>
///     returns only the final assistant message; the tool calls and results, and the session's occupancy
///     and window, arrive as <c>session.usage_info</c>, <c>tool.execution_start</c> and
///     <c>tool.execution_complete</c> events. This class is handed to <c>SessionEventOptions.OnEvent</c>,
///     which the SDK registers <em>before</em> the create RPC, so the very first turn is covered.
///     </para>
///     <para>
///     It is the Copilot analogue of the ChatClient adapter's prompt-size recorder, with one difference:
///     <c>usage_info</c> is cumulative session state, so the latest reading is the truth and is
///     <em>not</em> cleared per turn (a turn that reported none would otherwise look like a session that
///     never has). <see cref="BeginTurn"/> clears only the per-turn buffers.
///     </para>
///     <para>
///     <b>Thread safety.</b> The SDK invokes handlers serially on a background thread while reads happen on
///     the caller's, so every field is guarded by one lock.
///     </para>
/// </remarks>
internal sealed class CopilotSessionObserver
{
    /// <summary>
    ///     Guards every field: events arrive on a background thread, reads happen on the caller's.
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    ///     What the current turn produced, in arrival order, drained when the turn is recorded.
    /// </summary>
    private readonly List<TranscriptEntry> _entries = [];

    /// <summary>
    ///     The most recent usage reading, or <see langword="null"/> when the runtime has reported
    ///     none. Deliberately never cleared: it is cumulative session state, not a per-turn figure.
    /// </summary>
    private CopilotUsageReading? _latestUsage;

    /// <summary>
    ///     Whether a usage reading arrived during the turn now in flight.
    /// </summary>
    /// <remarks>
    ///     Separate from <see cref="_latestUsage"/>, which is deliberately cumulative so occupancy
    ///     does not go blank between readings. A turn that answered without reporting usage would
    ///     otherwise pass a check written against the cumulative field, using the figure a previous
    ///     turn left there - so occupancy would sit frozen while the conversation kept growing, and
    ///     the engine would rotate later and later against a number that stopped moving.
    /// </remarks>
    private bool _usageReportedThisTurn;

    /// <summary>
    ///     Whether the runtime has compacted, truncated, cleared or rewound this session's history.
    /// </summary>
    private bool _providerRewroteHistory;

    /// <summary>
    ///     The message of the last session error seen, for a refusal that would otherwise name no
    ///     cause.
    /// </summary>
    private string? _lastErrorMessage;

    /// <summary>
    ///     The input tokens the current turn's model calls reported, or <see langword="null"/> when none did.
    /// </summary>
    private long? _callInputTokens;

    /// <summary>
    ///     The output tokens the current turn's model calls reported, or <see langword="null"/> when none did.
    /// </summary>
    private long? _callOutputTokens;

    /// <summary>
    ///     Whether any model call of the current turn reported no input tokens.
    /// </summary>
    private bool _callInputIncomplete;

    /// <summary>
    ///     Whether any model call of the current turn reported no output tokens.
    /// </summary>
    private bool _callOutputIncomplete;

    /// <summary>
    ///     The model the current turn's last call used.
    /// </summary>
    private string? _callModel;

    /// <summary>
    ///     The model identifier the provider returned for the current turn's last call.
    /// </summary>
    private string? _callResponseModel;

    /// <summary>
    ///     The finish reason of the current turn's last call.
    /// </summary>
    private string? _callFinishReason;

    /// <summary>
    ///     Whether the current turn's last call reported being cut by content filtering.
    /// </summary>
    private bool _callContentFiltered;

    /// <summary>
    ///     How many model calls the current turn reported.
    /// </summary>
    private int _modelCalls;

    /// <summary>
    ///     The model the session was started with, as the runtime reported at session start. Session state:
    ///     never cleared between turns.
    /// </summary>
    private string? _startedModel;

    /// <summary>
    ///     The runtime's own version, as it reported at session start. Session state.
    /// </summary>
    private string? _startedRuntimeVersion;

    /// <summary>
    ///     Gets what the runtime reported about the current turn's model calls.
    /// </summary>
    internal CopilotCallFacts CurrentCall
    {
        get
        {
            lock (_gate)
            {
                return new CopilotCallFacts(
                    _callInputIncomplete ? null : _callInputTokens,
                    _callOutputIncomplete ? null : _callOutputTokens,
                    _callModel,
                    _callResponseModel,
                    _callFinishReason,
                    _callContentFiltered,
                    _modelCalls);
            }
        }
    }

    /// <summary>
    ///     Gets the model the runtime reported the session started with, or <see langword="null"/> when it
    ///     reported none (an automatic choice, or a session whose start event was not seen).
    /// </summary>
    internal string? StartedModel
    {
        get
        {
            lock (_gate)
            {
                return _startedModel;
            }
        }
    }

    /// <summary>
    ///     Gets the runtime version the runtime reported at session start, or <see langword="null"/>.
    /// </summary>
    internal string? StartedRuntimeVersion
    {
        get
        {
            lock (_gate)
            {
                return _startedRuntimeVersion;
            }
        }
    }

    /// <summary>
    ///     Gets the most recent usage reading, or <see langword="null"/> when the runtime has
    ///     reported none.
    /// </summary>
    internal CopilotUsageReading? LatestUsage
    {
        get
        {
            lock (_gate)
            {
                return _latestUsage;
            }
        }
    }

    /// <summary>
    ///     Gets a value indicating whether the turn now in flight reported its usage.
    /// </summary>
    internal bool UsageReportedThisTurn
    {
        get
        {
            lock (_gate)
            {
                return _usageReportedThisTurn;
            }
        }
    }

    /// <summary>
    ///     Gets a value indicating whether the runtime has rewritten this session's history.
    /// </summary>
    /// <remarks>
    ///     True once the runtime has compacted, truncated, cleared or rewound the conversation. AgentKit holds the
    ///     runtime's compaction threshold clear of the engine's rotation point on every session its
    ///     engine drives, so this being true means the runtime rewrote history anyway — and that the
    ///     transcript the engine believes it owns no longer matches what the provider holds. Never
    ///     returns to false: a rewrite cannot be undone, and a session that has diverged once stays
    ///     diverged.
    /// </remarks>
    internal bool ProviderRewroteHistory
    {
        get
        {
            lock (_gate)
            {
                return _providerRewroteHistory;
            }
        }
    }

    /// <summary>
    ///     Gets the message of the last session error seen, or <see langword="null"/> when none has
    ///     been reported.
    /// </summary>
    internal string? LastErrorMessage
    {
        get
        {
            lock (_gate)
            {
                return _lastErrorMessage;
            }
        }
    }

    /// <summary>
    ///     Records one event from the session's stream.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The handler given to <c>SessionEventOptions.OnEvent</c>. Every event kind this adapter has a
    ///     use for is matched; everything else is ignored rather than recorded, because a transcript
    ///     is a record of the conversation and the runtime emits a great deal that is not part of
    ///     one.
    ///     </para>
    ///     <para>
    ///     <b>Every event attributed to a sub-agent is skipped, before it is matched.</b> A nested
    ///     agent the runtime ran on this session's behalf has its own thread of events, tagged on the
    ///     event envelope with that agent's identity. Not only its tool traffic and messages but any
    ///     usage reading, history rewrite or error it reports describe the nested agent's own context
    ///     rather than this session's. Recording its messages would seed a future session with a
    ///     history the model does not recognize, and taking its usage, rewrite or error would move
    ///     this session's occupancy, end it over a rewrite it never underwent, or name the wrong cause.
    ///     The call that started the nested agent <em>is</em> recorded, because that one happened in
    ///     this conversation.
    ///     </para>
    ///     <para>
    ///     Never throws. It runs on the runtime's dispatch thread, where an exception would be
    ///     attributed to the SDK rather than to this library, so the matching is total by
    ///     construction: every branch either records something well-formed or does nothing.
    ///     </para>
    /// </remarks>
    /// <param name="sessionEvent">The event the runtime dispatched.</param>
    internal void OnEvent(SessionEvent sessionEvent)
    {
        // Attribution rides the event envelope: AgentId is absent for the root agent and for
        // session-level events, and names the sub-agent otherwise. A sub-agent's events - its tool
        // traffic and messages, and any usage, rewrite or error it reports - describe its own
        // context rather than this conversation, so none of them may change this observer's state.
        if (sessionEvent.AgentId is not null)
        {
            return;
        }

        switch (sessionEvent)
        {
            case SessionUsageInfoEvent { Data: { } usage }:

                // One action, so the flag and the reading become visible together. Split across two
                // the reader can catch the gap: a turn would look as though it had reported while
                // the reading was still absent, so the refusal would pass and occupancy would answer
                // with the provisional figure for a turn that had genuinely reported.
                Record(() =>
                {
                    _usageReportedThisTurn = true;
                    _latestUsage = new CopilotUsageReading(
                        usage.CurrentTokens,
                        usage.TokenLimit,
                        usage.ConversationTokens);
                });
                break;

            case ToolExecutionStartEvent { Data: { ToolCallId: { } callId } start }
                when !string.IsNullOrWhiteSpace(callId):
                Record(() => _entries.Add(TranscriptEntry.ToolCall(callId, DescribeCall(start))));
                break;

            case ToolExecutionCompleteEvent { Data: { ToolCallId: { } resultId } complete }
                when !string.IsNullOrWhiteSpace(resultId):
                Record(() => _entries.Add(TranscriptEntry.ToolResult(resultId, DescribeResult(complete))));
                break;

            case AssistantMessageEvent { Data: { Content: { Length: > 0 } content } }:
                Record(() => _entries.Add(TranscriptEntry.Assistant(content)));
                break;

            // Any of these means the runtime reshaped the conversation itself, on a session its
            // own engine compacts and whose compaction threshold AgentKit raised to keep it out:
            // compacting (started, summarized or completed), truncating, clearing the context
            // window, or rewinding to a snapshot. Each discards history the engine believes it owns.
            case SessionCompactionStartEvent:
            case SessionCompactionCompleteEvent:
            case SessionCompactionSummarizedEvent:
            case SessionTruncationEvent:
            case SessionContextClearedEvent:
            case SessionSnapshotRewindEvent:
                Record(() => _providerRewroteHistory = true);
                break;

            case SessionErrorEvent { Data: { } error }:
                Record(() => _lastErrorMessage = error.Message);
                break;

            // One model call the runtime made for this session's own agent. Tokens are summed over the
            // turn's calls; the model, the provider's returned model and the finish reason are the last
            // call's. Nothing is estimated: a figure the runtime left out stays absent.
            case AssistantUsageEvent { Data: { } call }:
                Record(() =>
                {
                    _modelCalls++;

                    // A counter is summed only while every call reports it: one call that omits it
                    // leaves the turn's figure unknown rather than a partial subtotal.
                    if (call.InputTokens is { } input)
                    {
                        _callInputTokens = (_callInputTokens ?? 0) + input;
                    }
                    else
                    {
                        _callInputIncomplete = true;
                    }

                    if (call.OutputTokens is { } output)
                    {
                        _callOutputTokens = (_callOutputTokens ?? 0) + output;
                    }
                    else
                    {
                        _callOutputIncomplete = true;
                    }

                    // Assigned as the event stated them, so a last call that names no model clears the
                    // earlier call's rather than letting it stand as the one that answered the turn.
                    _callModel = NullIfBlank(call.Model);
                    _callResponseModel = NullIfBlank(call.ResponseModel);
                    _callFinishReason = NullIfBlank(call.FinishReason);
                    _callContentFiltered = call.ContentFilterTriggered == true;
                });
                break;

            // Session-level facts, stated once when the session starts.
            case SessionStartEvent { Data: { } start }:
                Record(() =>
                {
                    _startedModel = NullIfBlank(start.SelectedModel);
                    _startedRuntimeVersion = NullIfBlank(start.CopilotVersion);
                });
                break;

            default:
                break;
        }
    }

    /// <summary>
    ///     Normalizes a blank string to <see langword="null"/>.
    /// </summary>
    /// <param name="value">The string.</param>
    /// <returns>The string, or <see langword="null"/> when it is null or blank.</returns>
    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    ///     Starts a turn, discarding anything the previous one left behind.
    /// </summary>
    /// <remarks>
    ///     Called before the prompt is sent, so <see cref="DrainEntries"/> afterwards returns this
    ///     turn's work and no other's. A turn that failed mid-flight leaves entries here; clearing
    ///     at the start rather than the end is what stops them being attributed to the next turn.
    ///     The last reported error is cleared for the same reason and is the more important of the
    ///     two: it is read only to name the cause when a turn goes idle without an answer, so an
    ///     error carried over from a previous turn would name the wrong cause in the one message
    ///     whose entire job is to name the right one.
    /// </remarks>
    internal void BeginTurn()
    {
        lock (_gate)
        {
            _entries.Clear();
            _lastErrorMessage = null;
            _usageReportedThisTurn = false;
            _callInputTokens = null;
            _callOutputTokens = null;
            _callInputIncomplete = false;
            _callOutputIncomplete = false;
            _callModel = null;
            _callResponseModel = null;
            _callFinishReason = null;
            _callContentFiltered = false;
            _modelCalls = 0;
        }
    }

    /// <summary>
    ///     Takes what this turn produced, in arrival order, and empties the buffer.
    /// </summary>
    /// <remarks>
    ///     Draining rather than reading is what guarantees a turn's work is recorded exactly once
    ///     even if a caller asks twice.
    /// </remarks>
    /// <returns>The entries the current turn produced, oldest first.</returns>
    internal IReadOnlyList<TranscriptEntry> DrainEntries()
    {
        lock (_gate)
        {
            var drained = _entries.ToArray();
            _entries.Clear();
            return drained;
        }
    }

    /// <summary>
    ///     Renders a tool call for the transcript, by name and arguments.
    /// </summary>
    /// <remarks>
    ///     The transcript is read by a summarizer rather than executed, so the arguments are
    ///     recorded for what they say about the call rather than to be parsed back. The name falls
    ///     back to a fixed placeholder because a call with no name is still a call that happened and
    ///     dropping it would leave its result paired with nothing.
    /// </remarks>
    /// <param name="start">The tool-execution start the runtime reported.</param>
    /// <returns>The call rendered as one line.</returns>
    private static string DescribeCall(ToolExecutionStartData start) =>
        $"{start.ToolName ?? "(unnamed tool)"}({start.Arguments?.ToString() ?? string.Empty})";

    /// <summary>
    ///     Renders a tool result for the transcript, including a failure as the result it was.
    /// </summary>
    /// <remarks>
    ///     A tool that failed is recorded with the runtime's error message rather than omitted: the
    ///     model saw the failure and reasoned from it, so a history that showed the call succeeding —
    ///     or showed no result at all — would seed a future session with a conversation that did not
    ///     happen. An error with no message at all records as empty, which the transcript permits,
    ///     because a tool that returned nothing still occupied a turn.
    /// </remarks>
    /// <param name="complete">The tool-execution completion the runtime reported.</param>
    /// <returns>The result rendered as one line.</returns>
    private static string DescribeResult(ToolExecutionCompleteData complete) =>
        complete.Result?.Content ?? complete.Error?.Message ?? string.Empty;

    /// <summary>
    ///     Applies a mutation under the lock.
    /// </summary>
    /// <remarks>
    ///     A named helper rather than a lock statement in each branch, so the switch above reads as
    ///     the mapping it is and no branch can be added that forgets to take the lock.
    /// </remarks>
    /// <param name="mutation">The state change to apply.</param>
    private void Record(Action mutation)
    {
        lock (_gate)
        {
            mutation();
        }
    }
}
