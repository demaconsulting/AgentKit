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
///     Everything one turn produced, as it stood when the turn ended.
/// </summary>
/// <remarks>
///     Built once, when the turn ends, from a capture that only that turn's events were appended to,
///     and never changed afterwards. It is the only way a per-turn fact leaves the observer, so a fact
///     the turn did not report is absent here and cannot be supplied by an earlier turn.
/// </remarks>
/// <param name="Entries">
///     The tool calls, tool results and assistant messages the turn produced, in arrival order.
/// </param>
/// <param name="Call">What the runtime reported about the turn's model calls.</param>
/// <param name="UsageReported">Whether a session usage reading arrived during the turn.</param>
/// <param name="ErrorMessage">
///     The message of the last session error the turn reported, or <see langword="null"/> when it
///     reported none.
/// </param>
internal sealed record CopilotTurnRecord(
    IReadOnlyList<TranscriptEntry> Entries,
    CopilotCallFacts Call,
    bool UsageReported,
    string? ErrorMessage);

/// <summary>
///     Watches one Copilot session's event stream, holding what the adapter above it cannot
///     otherwise see: how full the session is, what each turn did, and whether the runtime rewrote
///     history behind AgentKit's back.
/// </summary>
/// <remarks>
///     <para>
///     <b>A Copilot turn reveals itself through events, not a return value.</b> <c>SendAndWaitAsync</c>
///     returns only the final assistant message; the tool calls and results, and the session's occupancy
///     and window, arrive as <c>session.usage_info</c>, <c>tool.execution_start</c> and
///     <c>tool.execution_complete</c> events. This class is handed to <c>SessionEventOptions.OnEvent</c>,
///     which the SDK registers <em>before</em> the create RPC, so the very first turn is covered. The
///     observer therefore lives as long as the session, and cannot be created per turn.
///     </para>
///     <para>
///     <b>Per-turn facts belong to the turn, not to the observer.</b> <see cref="BeginTurn"/> opens a
///     capture that only that turn's root-agent events append to, and <see cref="EndTurn"/> closes it
///     and returns an immutable <see cref="CopilotTurnRecord"/>. The observer keeps no tool entry, error,
///     model, token, finish-reason or usage-reported field of its own, so nothing a turn reported can
///     reach the next one, and a turn that reports nothing reports nothing. An event that arrives
///     while no turn is open is dropped, because no turn owns it.
///     </para>
///     <para>
///     <b>What is held across turns is session state, and nothing else.</b> The latest
///     <c>usage_info</c> reading, because it is the session's cumulative occupancy and is true whether
///     or not any one turn re-reported it; the rewritten-history latch, because a rewrite cannot be
///     undone; and the model and runtime version the runtime stated once, when the session started.
///     None of these is evidence of what answered a call, so the session above reports none of them as
///     one.
///     </para>
///     <para>
///     <b>Thread safety.</b> The SDK invokes handlers serially on a background thread while reads happen on
///     the caller's, so every field, including the open capture, is guarded by one lock.
///     </para>
/// </remarks>
internal sealed class CopilotSessionObserver
{
    /// <summary>
    ///     Guards every field, and the open capture: events arrive on a background thread, reads happen
    ///     on the caller's.
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    ///     The capture of the turn now in flight, or <see langword="null"/> between turns. The only
    ///     place a per-turn fact is held, and discarded wholesale when the turn ends.
    /// </summary>
    private TurnCapture? _turn;

    /// <summary>
    ///     The most recent usage reading, or <see langword="null"/> when the runtime has reported
    ///     none. Session state: it is the session's cumulative occupancy, not a per-turn figure.
    /// </summary>
    private CopilotUsageReading? _latestUsage;

    /// <summary>
    ///     Whether the runtime has compacted, truncated, cleared or rewound this session's history.
    /// </summary>
    private bool _providerRewroteHistory;

    /// <summary>
    ///     The model the session was started with, as the runtime reported at session start. Session
    ///     state, stated once.
    /// </summary>
    private string? _startedModel;

    /// <summary>
    ///     The runtime's own version, as it reported at session start. Session state, stated once.
    /// </summary>
    private string? _startedRuntimeVersion;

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

        // One lock for the whole match, so no branch can be added that forgets it, and so a usage
        // reading and the open turn's report of it become visible together: a reader never sees a
        // turn that has reported while the reading is still absent.
        lock (_gate)
        {
            switch (sessionEvent)
            {
                case SessionUsageInfoEvent { Data: { } usage }:
                    _latestUsage = new CopilotUsageReading(
                        usage.CurrentTokens,
                        usage.TokenLimit,
                        usage.ConversationTokens);
                    _turn?.ReportUsage();
                    break;

                case ToolExecutionStartEvent { Data: { ToolCallId: { } callId } start }
                    when !string.IsNullOrWhiteSpace(callId):
                    _turn?.Add(TranscriptEntry.ToolCall(callId, DescribeCall(start)));
                    break;

                case ToolExecutionCompleteEvent { Data: { ToolCallId: { } resultId } complete }
                    when !string.IsNullOrWhiteSpace(resultId):
                    _turn?.Add(TranscriptEntry.ToolResult(resultId, DescribeResult(complete)));
                    break;

                case AssistantMessageEvent { Data: { Content: { Length: > 0 } content } }:
                    _turn?.Add(TranscriptEntry.Assistant(content));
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
                    _providerRewroteHistory = true;
                    break;

                case SessionErrorEvent { Data: { } error }:
                    _turn?.ReportError(error.Message);
                    break;

                // One model call the runtime made for this session's own agent, reported to the open
                // turn only.
                case AssistantUsageEvent { Data: { } call }:
                    _turn?.ReportModelCall(call);
                    break;

                // Session-level facts, stated once when the session starts.
                case SessionStartEvent { Data: { } start }:
                    _startedModel = NullIfBlank(start.SelectedModel);
                    _startedRuntimeVersion = NullIfBlank(start.CopilotVersion);
                    break;

                default:
                    break;
            }
        }
    }

    /// <summary>
    ///     Normalizes a blank string to <see langword="null"/>.
    /// </summary>
    /// <param name="value">The string.</param>
    /// <returns>The string, or <see langword="null"/> when it is null or blank.</returns>
    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    ///     Opens the capture for a turn, so the turn's events have somewhere to go.
    /// </summary>
    /// <remarks>
    ///     Called before the prompt is sent. The capture is new and empty, so what <see cref="EndTurn"/>
    ///     returns belongs to this turn and no other's. A capture still open from a turn that was never
    ///     ended is discarded rather than inherited.
    /// </remarks>
    internal void BeginTurn()
    {
        lock (_gate)
        {
            _turn = new TurnCapture();
        }
    }

    /// <summary>
    ///     Closes the turn in flight and returns everything it captured.
    /// </summary>
    /// <remarks>
    ///     Called in every outcome of a turn, a failed or canceled one included, so a capture never stays
    ///     open to collect a stray later event. Once it returns, the observer holds nothing of the turn:
    ///     the record is the only copy, and it is immutable. With no turn in flight the record is empty.
    /// </remarks>
    /// <returns>The turn's record.</returns>
    internal CopilotTurnRecord EndTurn()
    {
        lock (_gate)
        {
            var turn = _turn ?? new TurnCapture();
            _turn = null;
            return turn.ToRecord();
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
    ///     What one turn's root-agent events have reported so far.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Created by <see cref="BeginTurn"/>, appended to by that turn's events, and turned into an
    ///     immutable <see cref="CopilotTurnRecord"/> by <see cref="EndTurn"/>, after which nothing
    ///     refers to it. It holds no figure from any other turn, so a fact it was not told is absent.
    ///     Not thread-safe by itself: the observer touches it only under its own lock.
    ///     </para>
    ///     <para>
    ///     A turn can make several model calls (a tool loop). Tokens are summed over them, a counter
    ///     only while every call reports it, and the model, the provider's returned model, the finish
    ///     reason and the content-filter flag are the <em>last</em> call's, the one that produced the
    ///     answer. Nothing is estimated: a figure the runtime left out stays absent.
    ///     </para>
    /// </remarks>
    private sealed class TurnCapture
    {
        /// <summary>
        ///     What the turn produced, in arrival order.
        /// </summary>
        private readonly List<TranscriptEntry> _entries = [];

        /// <summary>
        ///     Whether a usage reading arrived during the turn.
        /// </summary>
        private bool _usageReported;

        /// <summary>
        ///     The message of the last session error the turn reported.
        /// </summary>
        private string? _errorMessage;

        /// <summary>
        ///     The input tokens the turn's model calls reported, or <see langword="null"/> when none did.
        /// </summary>
        private long? _inputTokens;

        /// <summary>
        ///     The output tokens the turn's model calls reported, or <see langword="null"/> when none did.
        /// </summary>
        private long? _outputTokens;

        /// <summary>
        ///     Whether any model call of the turn reported no input tokens.
        /// </summary>
        private bool _inputIncomplete;

        /// <summary>
        ///     Whether any model call of the turn reported no output tokens.
        /// </summary>
        private bool _outputIncomplete;

        /// <summary>
        ///     The model the turn's last call used.
        /// </summary>
        private string? _model;

        /// <summary>
        ///     The model identifier the provider returned for the turn's last call.
        /// </summary>
        private string? _responseModel;

        /// <summary>
        ///     The finish reason of the turn's last call.
        /// </summary>
        private string? _finishReason;

        /// <summary>
        ///     Whether the turn's last call reported being cut by content filtering.
        /// </summary>
        private bool _contentFiltered;

        /// <summary>
        ///     How many model calls the turn reported.
        /// </summary>
        private int _modelCalls;

        /// <summary>
        ///     Appends one transcript entry.
        /// </summary>
        /// <param name="entry">The entry the turn produced.</param>
        internal void Add(TranscriptEntry entry) => _entries.Add(entry);

        /// <summary>
        ///     Notes that a usage reading arrived during the turn.
        /// </summary>
        internal void ReportUsage() => _usageReported = true;

        /// <summary>
        ///     Notes a session error the turn reported.
        /// </summary>
        /// <param name="message">The error's message.</param>
        internal void ReportError(string? message) => _errorMessage = message;

        /// <summary>
        ///     Folds one model call into the turn's totals and last-call facts.
        /// </summary>
        /// <param name="call">What the runtime reported for the call.</param>
        internal void ReportModelCall(AssistantUsageData call)
        {
            _modelCalls++;

            // A counter is summed only while every call reports it: one call that omits it
            // leaves the turn's figure unknown rather than a partial subtotal.
            if (call.InputTokens is { } input)
            {
                _inputTokens = (_inputTokens ?? 0) + input;
            }
            else
            {
                _inputIncomplete = true;
            }

            if (call.OutputTokens is { } output)
            {
                _outputTokens = (_outputTokens ?? 0) + output;
            }
            else
            {
                _outputIncomplete = true;
            }

            // Assigned as the event stated them, so a last call that names no model clears the
            // earlier call's rather than letting it stand as the one that answered the turn.
            _model = NullIfBlank(call.Model);
            _responseModel = NullIfBlank(call.ResponseModel);
            _finishReason = NullIfBlank(call.FinishReason);
            _contentFiltered = call.ContentFilterTriggered == true;
        }

        /// <summary>
        ///     Freezes the capture into the turn's record.
        /// </summary>
        /// <returns>The immutable record of what the turn reported.</returns>
        internal CopilotTurnRecord ToRecord() =>
            new(
                _entries.ToArray(),
                new CopilotCallFacts(
                    _inputIncomplete ? null : _inputTokens,
                    _outputIncomplete ? null : _outputTokens,
                    _model,
                    _responseModel,
                    _finishReason,
                    _contentFiltered,
                    _modelCalls),
                _usageReported,
                _errorMessage);
    }
}
