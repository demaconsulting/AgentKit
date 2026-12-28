using DemaConsulting.AgentKit.Core;
using Microsoft.Copilot;

namespace DemaConsulting.AgentKit.Agents.Copilot.Tests;

/// <summary>
///     Unit tests for <see cref="CopilotSessionObserver"/>: the session-level usage reading it holds,
///     the record it returns for each turn, and its detection of the runtime rewriting history behind
///     AgentKit's back.
/// </summary>
/// <remarks>
///     Every event driven through the observer is a real SDK event object, so the matching under
///     test is the matching that runs in production. See <c>FakeCopilotTurnChannel.cs</c>.
/// </remarks>
public class CopilotSessionObserverTests
{
    /// <summary>
    ///     Proves a usage reading is held as the runtime reported it — occupancy, limit and the
    ///     conversation's share — because that reading is the only thing the session engine has to
    ///     decide a rotation on.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_UsageInfo_IsHeldAsTheLatestReading()
    {
        // Arrange: a fresh observer, which has seen nothing
        var observer = new CopilotSessionObserver();

        // Act: the runtime reports its occupancy, its limit and the conversation's share
        observer.OnEvent(CopilotEvents.Usage(currentTokens: 1200, tokenLimit: 8000, conversationTokens: 900));

        // Assert: all three figures are held exactly as they arrived
        var reading = observer.LatestUsage;
        Assert.NotNull(reading);
        Assert.Equal(1200, reading.CurrentTokens);
        Assert.Equal(8000, reading.TokenLimit);
        Assert.Equal(900, reading.ConversationTokens);
    }

    /// <summary>
    ///     Proves a later reading replaces an earlier one. Copilot's usage is cumulative session
    ///     state rather than a per-request figure, so the newest reading is simply the truth.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_SecondUsageInfo_ReplacesTheFirst()
    {
        // Arrange
        var observer = new CopilotSessionObserver();

        // Act: two readings, the second larger as a conversation grows
        observer.OnEvent(CopilotEvents.Usage(currentTokens: 1200, tokenLimit: 8000));
        observer.OnEvent(CopilotEvents.Usage(currentTokens: 3400, tokenLimit: 8000));

        // Assert: the later figure stands
        Assert.Equal(3400, observer.LatestUsage?.CurrentTokens);
    }

    /// <summary>
    ///     Proves a reading with no conversation split is held as such, so the session above can
    ///     decide what to do about it rather than being handed an invented number.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_UsageWithoutSplit_HoldsNoConversationFigure()
    {
        // Arrange
        var observer = new CopilotSessionObserver();

        // Act
        observer.OnEvent(CopilotEvents.Usage(currentTokens: 1200, tokenLimit: 8000));

        // Assert
        Assert.Null(observer.LatestUsage?.ConversationTokens);
    }

    /// <summary>
    ///     Proves the session's usage reading survives a turn boundary while the turn's report of it
    ///     does not: a later turn that reports no usage still sees the session's occupancy, and its own
    ///     record says it reported none.
    /// </summary>
    /// <remarks>
    ///     The reading is cumulative session state, so clearing it would make a session that had
    ///     already reported look like one that never had. Whether a turn reported is a per-turn fact
    ///     and is answered by the turn's record alone, never by the kept reading, which would pass on
    ///     a previous turn's figure.
    /// </remarks>
    [Fact]
    public void CopilotSessionObserver_EndTurn_KeepsTheUsageReadingButNotTheTurnsReportOfIt()
    {
        // Arrange: a first turn that reports usage, and a second that reports none
        var observer = new CopilotSessionObserver();

        // Act
        var first = RunTurn(observer, CopilotEvents.Usage(currentTokens: 1200, tokenLimit: 8000));
        var second = RunTurn(observer, CopilotEvents.Assistant("quiet"));

        // Assert: the session still knows its occupancy; only the first turn reported it
        Assert.True(first.UsageReported);
        Assert.False(second.UsageReported);
        Assert.Equal(1200, observer.LatestUsage?.CurrentTokens);
    }

    /// <summary>
    ///     Proves the runtime truncating this session's history is seen. AgentKit asks for that to be
    ///     switched off, so observing it is how a request the runtime did not honor becomes
    ///     diagnosable rather than silent.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_TruncationEvent_MarksHistoryRewritten()
    {
        // Arrange
        var observer = new CopilotSessionObserver();
        Assert.False(observer.ProviderRewroteHistory);

        // Act
        observer.OnEvent(CopilotEvents.Truncation());

        // Assert
        Assert.True(observer.ProviderRewroteHistory);
    }

    /// <summary>
    ///     Proves the runtime compacting this session is seen too. Compaction and truncation are
    ///     different runtime behaviors with the same consequence for AgentKit: the transcript the
    ///     engine holds no longer describes the conversation the provider does.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_CompactionEvent_MarksHistoryRewritten()
    {
        // Arrange
        var observer = new CopilotSessionObserver();

        // Act
        observer.OnEvent(CopilotEvents.CompactionStart());

        // Assert
        Assert.True(observer.ProviderRewroteHistory);
    }

    /// <summary>
    ///     Proves the two further ways SDK v2 lets the runtime discard history — clearing the context
    ///     window and rewinding to a snapshot — are seen as rewrites too.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_ContextClearedOrRewound_MarksHistoryRewritten()
    {
        // Arrange
        var cleared = new CopilotSessionObserver();
        var rewound = new CopilotSessionObserver();

        // Act
        cleared.OnEvent(new SessionContextClearedEvent { Data = new SessionContextClearedData { MessagesCleared = 4 } });
        rewound.OnEvent(new SessionSnapshotRewindEvent { Data = new SessionSnapshotRewindData { EventsRemoved = 3, UpToEventId = "event-1" } });

        // Assert
        Assert.True(cleared.ProviderRewroteHistory);
        Assert.True(rewound.ProviderRewroteHistory);
    }

    /// <summary>
    ///     Proves a usage reading, history rewrite or error attributed to a sub-agent changes nothing.
    ///     Those describe the nested agent's own context, so taking them would replace this session's
    ///     occupancy, end the session over a rewrite it never underwent, or name the wrong cause.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_SubAgentSessionEvents_ChangeNothing()
    {
        // Arrange: a turn in flight, and session-level events a sub-agent reported
        var observer = new CopilotSessionObserver();
        observer.BeginTurn();
        SessionEvent[] nested =
        [
            CopilotEvents.Usage(currentTokens: 1200, tokenLimit: 8000),
            CopilotEvents.CompactionStart(),
            CopilotEvents.Truncation(),
            new SessionContextClearedEvent { Data = new SessionContextClearedData { MessagesCleared = 4 } },
            new SessionSnapshotRewindEvent { Data = new SessionSnapshotRewindData { EventsRemoved = 3, UpToEventId = "event-1" } },
            CopilotEvents.Error("sub-agent failed"),
        ];

        // Act: each attributed on the envelope to the sub-agent
        foreach (var sessionEvent in nested)
        {
            sessionEvent.AgentId = "sub-agent-1";
            observer.OnEvent(sessionEvent);
        }

        var record = observer.EndTurn();

        // Assert: no reading, no per-turn report, no rewrite, no error, no entries
        Assert.Null(observer.LatestUsage);
        Assert.False(observer.ProviderRewroteHistory);
        Assert.False(record.UsageReported);
        Assert.Null(record.ErrorMessage);
        Assert.Empty(record.Entries);
    }

    /// <summary>
    ///     Proves an event the adapter has no use for changes nothing. The runtime emits a great deal
    ///     that is not part of a conversation, and recording it would seed a future session with a
    ///     history the model never saw.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_UnrelatedEvent_IsIgnored()
    {
        // Arrange
        var observer = new CopilotSessionObserver();

        // Act: a plain session event carrying nothing this adapter matches on, during a turn
        var record = RunTurn(observer, new SessionEvent());

        // Assert: no reading, no entries, no rewrite, no error
        Assert.Null(observer.LatestUsage);
        Assert.False(observer.ProviderRewroteHistory);
        Assert.Empty(record.Entries);
        Assert.Null(record.ErrorMessage);
        Assert.False(record.UsageReported);
    }

    /// <summary>
    ///     Proves a turn's entries are returned in arrival order and carry the runtime's own call
    ///     identifiers, so a rotation keeps each call with its result.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_EndTurn_ReturnsEntriesInArrivalOrder()
    {
        // Arrange / Act: a turn that announces its work, calls a tool, gets a result, then answers
        var observer = new CopilotSessionObserver();
        var record = RunTurn(
            observer,
            CopilotEvents.Assistant("Looking that up."),
            CopilotEvents.ToolStart("call-1", "doc_read"),
            CopilotEvents.ToolComplete("call-1", "the contents"),
            CopilotEvents.Assistant("It says the contents."));

        // Assert: four entries, in the order the runtime produced them, paired by call identifier
        Assert.Collection(
            record.Entries,
            entry => Assert.Equal(TranscriptEntryKind.AssistantMessage, entry.Kind),
            entry =>
            {
                Assert.Equal(TranscriptEntryKind.ToolCall, entry.Kind);
                Assert.Equal("call-1", entry.ToolCallId);
                Assert.Contains("doc_read", entry.Text, StringComparison.Ordinal);
            },
            entry =>
            {
                Assert.Equal(TranscriptEntryKind.ToolResult, entry.Kind);
                Assert.Equal("call-1", entry.ToolCallId);
                Assert.Equal("the contents", entry.Text);
            },
            entry => Assert.Equal("It says the contents.", entry.Text));
    }

    /// <summary>
    ///     Proves ending a turn hands its work over exactly once: the observer keeps no copy, so a
    ///     second request for the same turn has nothing to give.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_EndTurn_Twice_ReturnsNothingTheSecondTime()
    {
        // Arrange
        var observer = new CopilotSessionObserver();
        observer.BeginTurn();
        observer.OnEvent(CopilotEvents.Assistant("hello"));

        // Act
        var first = observer.EndTurn();
        var second = observer.EndTurn();

        // Assert
        Assert.Single(first.Entries);
        Assert.Empty(second.Entries);
        Assert.Equal(new CopilotCallFacts(null, null, null, null, null, false, 0), second.Call);
    }

    /// <summary>
    ///     Proves starting a turn discards a capture that was never ended. A turn that failed
    ///     mid-flight without ending would otherwise hand its work to the next turn's record.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_BeginTurn_DiscardsATurnThatWasNeverEnded()
    {
        // Arrange: a turn that produced work and was never ended
        var observer = new CopilotSessionObserver();
        observer.BeginTurn();
        observer.OnEvent(CopilotEvents.Assistant("abandoned"));
        observer.OnEvent(CopilotEvents.Error("abandoned error"));
        observer.OnEvent(CopilotEvents.AssistantUsage(900, 90, model: "abandoned-model"));

        // Act: the next turn starts
        observer.BeginTurn();
        observer.OnEvent(CopilotEvents.Assistant("this turn"));
        var record = observer.EndTurn();

        // Assert: only this turn's work is recorded
        Assert.Equal("this turn", Assert.Single(record.Entries).Text);
        Assert.Null(record.ErrorMessage);
        Assert.Equal(new CopilotCallFacts(null, null, null, null, null, false, 0), record.Call);
    }

    /// <summary>
    ///     Proves an event that arrives while no turn is open belongs to no turn: it is dropped rather
    ///     than held for the next one, whether it came before the first turn or after one ended.
    /// </summary>
    /// <remarks>
    ///     The session-level reading is not a turn's, so it is still taken from such an event; whether
    ///     a turn reported usage is answered by the turn's own record and stays false.
    /// </remarks>
    [Fact]
    public void CopilotSessionObserver_OnEvent_BetweenTurns_IsNotCarriedIntoAnyTurn()
    {
        // Arrange / Act: every kind of per-turn event, before the first turn and after one ended
        var observer = new CopilotSessionObserver();
        SessionEvent[] stray =
        [
            CopilotEvents.Assistant("stray answer"),
            CopilotEvents.ToolStart("stray-call", "doc_read"),
            CopilotEvents.ToolComplete("stray-call", "stray result"),
            CopilotEvents.Error("stray error"),
            CopilotEvents.AssistantUsage(900, 90, model: "stray-model", responseModel: "stray-model-1", finishReason: "length"),
            CopilotEvents.Usage(currentTokens: 700, tokenLimit: 8000),
        ];
        foreach (var sessionEvent in stray)
        {
            observer.OnEvent(sessionEvent);
        }

        RunTurn(observer, CopilotEvents.Assistant("one"));
        foreach (var sessionEvent in stray)
        {
            observer.OnEvent(sessionEvent);
        }

        var next = RunTurn(observer);

        // Assert: the next turn's record is empty; only the session-level reading moved
        Assert.Empty(next.Entries);
        Assert.Null(next.ErrorMessage);
        Assert.False(next.UsageReported);
        Assert.Equal(new CopilotCallFacts(null, null, null, null, null, false, 0), next.Call);
        Assert.Equal(700, observer.LatestUsage?.CurrentTokens);
    }

    /// <summary>
    ///     Proves the invariant the observer exists to keep: a turn's record holds only that turn's
    ///     facts, including when the turn reports nothing. The first turn reports entries, an error, a
    ///     usage reading and model calls; the second reports nothing and gets nothing of the first's,
    ///     while the facts the session stated once at its start stay.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_EndTurn_EachTurnReportsOnlyItsOwnFacts()
    {
        // Arrange: a session that has started, with a first turn that reported everything
        var observer = new CopilotSessionObserver();
        observer.OnEvent(CopilotEvents.SessionStart("start-model", "1.2.3"));

        // Act
        var first = RunTurn(
            observer,
            CopilotEvents.Usage(currentTokens: 1200, tokenLimit: 8000),
            CopilotEvents.ToolStart("call-1", "doc_read"),
            CopilotEvents.ToolComplete("call-1", "result"),
            CopilotEvents.AssistantUsage(1000, 20, model: "first", finishReason: "tool_calls"),
            CopilotEvents.AssistantUsage(1500, 30, model: "second", responseModel: "second-dated", finishReason: "length", contentFilterTriggered: true),
            CopilotEvents.Error("first turn error"),
            CopilotEvents.Assistant("one"));
        var second = RunTurn(observer);

        // Assert: the first turn reported all of it
        Assert.Equal(3, first.Entries.Count);
        Assert.Equal("first turn error", first.ErrorMessage);
        Assert.True(first.UsageReported);
        Assert.Equal(new CopilotCallFacts(2500, 50, "second", "second-dated", "length", true, 2), first.Call);

        // Assert: the second reported nothing, so its record holds nothing
        Assert.Empty(second.Entries);
        Assert.Null(second.ErrorMessage);
        Assert.False(second.UsageReported);
        Assert.Equal(new CopilotCallFacts(null, null, null, null, null, false, 0), second.Call);

        // Assert: what the session stated once is session state and stays
        Assert.Equal("start-model", observer.StartedModel);
        Assert.Equal("1.2.3", observer.StartedRuntimeVersion);
    }

    /// <summary>
    ///     Proves a tool that failed is recorded with the runtime's error as its result. The model saw
    ///     the failure and reasoned from it, so a history showing the call succeeding — or showing no
    ///     result at all — would seed a future session with a conversation that did not happen.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_ToolFailure_RecordsTheErrorAsTheResult()
    {
        // Arrange / Act
        var observer = new CopilotSessionObserver();
        var record = RunTurn(
            observer,
            CopilotEvents.ToolStart("call-9", "doc_read"),
            CopilotEvents.ToolFailure("call-9", "file not found"));

        // Assert: the result entry carries the error text under the call's own identifier
        var entries = record.Entries;
        Assert.Equal(2, entries.Count);
        Assert.Equal(TranscriptEntryKind.ToolResult, entries[1].Kind);
        Assert.Equal("call-9", entries[1].ToolCallId);
        Assert.Equal("file not found", entries[1].Text);
    }

    /// <summary>
    ///     Proves the work of a nested agent the runtime ran on this session's behalf is not recorded.
    ///     Those messages were never part of this conversation and the model was never shown them as
    ///     such; recording them would seed a future session with a history it does not recognize.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_NestedAgentEvents_AreNotRecorded()
    {
        // Arrange / Act: this conversation's call, then a nested agent's own traffic under it
        var observer = new CopilotSessionObserver();
        var record = RunTurn(
            observer,
            CopilotEvents.ToolStart("call-1", "agent_run"),
            CopilotEvents.ToolStart("nested-1", "doc_read", agentId: "call-1"),
            CopilotEvents.ToolComplete("nested-1", "nested result", agentId: "call-1"),
            CopilotEvents.Assistant("nested answer", agentId: "call-1"),
            CopilotEvents.ToolComplete("call-1", "the child reported back"));

        // Assert: only this conversation's call and its result, not the child's three events
        var entries = record.Entries;
        Assert.Equal(2, entries.Count);
        Assert.Equal("call-1", entries[0].ToolCallId);
        Assert.Equal("the child reported back", entries[1].Text);
    }

    /// <summary>
    ///     Proves a tool call with no usable identifier is skipped rather than recorded. A transcript
    ///     entry requires an identifier so a call can be paired with its result, and an unidentified
    ///     call could not be paired.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_ToolCallWithoutAnIdentifier_IsSkipped()
    {
        // Arrange / Act
        var observer = new CopilotSessionObserver();
        var record = RunTurn(
            observer,
            CopilotEvents.ToolStart(toolCallId: null, "doc_read"),
            CopilotEvents.ToolStart(toolCallId: "   ", "doc_read"));

        // Assert: nothing recorded, and nothing thrown on the runtime's dispatch thread
        Assert.Empty(record.Entries);
    }

    /// <summary>
    ///     Proves an empty assistant message is not recorded. The runtime emits assistant messages in
    ///     phases, and an empty one is not something the model said.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_EmptyAssistantMessage_IsNotRecorded()
    {
        // Arrange / Act
        var observer = new CopilotSessionObserver();
        var record = RunTurn(observer, CopilotEvents.Assistant(string.Empty));

        // Assert
        Assert.Empty(record.Entries);
    }

    /// <summary>
    ///     Proves a session error is captured for the turn that reported it, so a turn that ends
    ///     without an answer can name the cause instead of reporting only that nothing came back.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_SessionError_IsCapturedForTheTurn()
    {
        // Arrange / Act
        var observer = new CopilotSessionObserver();
        var record = RunTurn(observer, CopilotEvents.Error("model unavailable"));

        // Assert
        Assert.Equal("model unavailable", record.ErrorMessage);
    }

    /// <summary>
    ///     Proves the tokens of a turn's model calls are summed and the model, the provider's returned
    ///     model and the finish reason are those of the last call, the one that produced the answer.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_ModelCalls_AreSummedWithTheLastCallsFacts()
    {
        // Arrange / Act: a tool loop of two model calls
        var observer = new CopilotSessionObserver();
        var call = RunTurn(
            observer,
            CopilotEvents.AssistantUsage(1000, 20, model: "first", finishReason: "tool_calls"),
            CopilotEvents.AssistantUsage(1500, 30, model: "second", responseModel: "second-dated", finishReason: "stop")).Call;

        // Assert
        Assert.Equal(2500, call.InputTokens);
        Assert.Equal(50, call.OutputTokens);
        Assert.Equal("second", call.Model);
        Assert.Equal("second-dated", call.ResponseModel);
        Assert.Equal("stop", call.FinishReason);
        Assert.Equal(2, call.ModelCalls);
        Assert.False(call.ContentFilterTriggered);
    }

    /// <summary>
    ///     Proves a last call that states no model or provider-returned model leaves them absent, rather
    ///     than leaving an earlier call's standing as the one that answered the turn.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_LastCallOmittingTheModel_ClearsTheEarlierCallsModel()
    {
        // Arrange / Act: a tool loop whose first call names its models and whose last does not
        var observer = new CopilotSessionObserver();
        var call = RunTurn(
            observer,
            CopilotEvents.AssistantUsage(1000, 20, model: "first", responseModel: "first-dated", finishReason: "tool_calls"),
            CopilotEvents.AssistantUsage(1500, 30, model: null, finishReason: "stop")).Call;

        // Assert: the last call's facts are the call's, including what it left out; tokens are still summed
        Assert.Null(call.Model);
        Assert.Null(call.ResponseModel);
        Assert.Equal("stop", call.FinishReason);
        Assert.Equal(2500, call.InputTokens);
        Assert.Equal(2, call.ModelCalls);
    }

    /// <summary>
    ///     Proves a turn in which the runtime reported no model call has no figures, rather than zero
    ///     tokens: absent is not zero, and an audit record must be able to tell them apart.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_EndTurn_NoModelCall_HasNoFigures()
    {
        // Act
        var call = RunTurn(new CopilotSessionObserver()).Call;

        // Assert
        Assert.Null(call.InputTokens);
        Assert.Null(call.OutputTokens);
        Assert.Null(call.Model);
        Assert.Null(call.FinishReason);
        Assert.Equal(0, call.ModelCalls);
    }

    /// <summary>
    ///     Proves the model and runtime version the runtime states when the session starts are session
    ///     state: held for every turn, blank when the runtime stated blank, and never part of a turn's
    ///     call facts.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_SessionStart_IsHeldForTheWholeSession()
    {
        // Arrange
        var named = new CopilotSessionObserver();
        var blank = new CopilotSessionObserver();

        // Act
        named.OnEvent(CopilotEvents.SessionStart("start-model", "1.2.3"));
        var turn = RunTurn(named);
        blank.OnEvent(CopilotEvents.SessionStart("  ", ""));

        // Assert
        Assert.Equal("start-model", named.StartedModel);
        Assert.Equal("1.2.3", named.StartedRuntimeVersion);
        Assert.Null(turn.Call.Model);
        Assert.Null(blank.StartedModel);
        Assert.Null(blank.StartedRuntimeVersion);
    }

    /// <summary>
    ///     Proves a nested agent's model calls are not this session's: an event carrying a sub-agent's
    ///     identity changes nothing the turn records.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_NestedAgentModelCall_IsIgnored()
    {
        // Arrange / Act
        var observer = new CopilotSessionObserver();
        var call = RunTurn(observer, CopilotEvents.AssistantUsage(9999, 999, model: "nested", agentId: "call-1")).Call;

        // Assert
        Assert.Equal(0, call.ModelCalls);
        Assert.Null(call.InputTokens);
    }

    /// <summary>
    ///     Proves a model call that omits its token counts leaves them absent, and one that reports only one
    ///     of the two reports only that one.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_ModelCallWithoutTokens_LeavesThemAbsent()
    {
        // Arrange / Act
        var observer = new CopilotSessionObserver();
        var call = RunTurn(
            observer,
            new AssistantUsageEvent { Data = new AssistantUsageData { Model = "m", InputTokens = 70 } }).Call;

        // Assert
        Assert.Equal(70, call.InputTokens);
        Assert.Null(call.OutputTokens);
    }

    /// <summary>
    ///     Proves a counter that some of a turn's model calls omit is not reported as a partial subtotal,
    ///     and that the next turn starts complete again.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_CounterOmittedByAnyCall_IsReportedAbsentNotAsASubtotal()
    {
        // Arrange / Act: the second call omits the output tokens
        var observer = new CopilotSessionObserver();
        var partial = RunTurn(
            observer,
            new AssistantUsageEvent { Data = new AssistantUsageData { Model = "m", InputTokens = 70, OutputTokens = 5 } },
            new AssistantUsageEvent { Data = new AssistantUsageData { Model = "m", InputTokens = 30 } }).Call;

        // Act: a turn in which the second call omits the input tokens and the first the output tokens
        var both = RunTurn(
            observer,
            new AssistantUsageEvent { Data = new AssistantUsageData { Model = "m", InputTokens = 70 } },
            new AssistantUsageEvent { Data = new AssistantUsageData { Model = "m", OutputTokens = 9 } }).Call;

        // Act: a turn whose calls report both
        var next = RunTurn(
            observer,
            new AssistantUsageEvent { Data = new AssistantUsageData { Model = "m", InputTokens = 11, OutputTokens = 2 } }).Call;

        // Assert
        Assert.Equal(100, partial.InputTokens);
        Assert.Null(partial.OutputTokens);
        Assert.Null(both.InputTokens);
        Assert.Null(both.OutputTokens);
        Assert.Equal(11, next.InputTokens);
        Assert.Equal(2, next.OutputTokens);
    }

    /// <summary>
    ///     Proves a call the runtime flags as cut by content filtering is recorded so the finish reason can
    ///     say so whatever string accompanied it.
    /// </summary>
    [Fact]
    public void CopilotSessionObserver_OnEvent_ContentFilteredCall_IsRecorded()
    {
        // Arrange / Act
        var observer = new CopilotSessionObserver();
        var call = RunTurn(
            observer,
            new AssistantUsageEvent
            {
                Data = new AssistantUsageData { Model = "m", ContentFilterTriggered = true, FinishReason = "stop" },
            }).Call;

        // Assert
        Assert.True(call.ContentFilterTriggered);
    }

    /// <summary>
    ///     Runs one whole turn through an observer: opens it, dispatches the events, and closes it.
    /// </summary>
    /// <param name="observer">The observer.</param>
    /// <param name="events">The events the turn dispatches, in order.</param>
    /// <returns>The turn's record.</returns>
    private static CopilotTurnRecord RunTurn(CopilotSessionObserver observer, params SessionEvent[] events)
    {
        observer.BeginTurn();
        foreach (var sessionEvent in events)
        {
            observer.OnEvent(sessionEvent);
        }

        return observer.EndTurn();
    }
}
