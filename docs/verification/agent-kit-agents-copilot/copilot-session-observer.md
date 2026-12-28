## CopilotSessionObserver Unit Verification Design

This document describes the unit-level verification strategy for the `CopilotSessionObserver` class.

### Verification Approach

`CopilotSessionObserver` is verified by dispatching session events into it directly and reading what
it holds and what each turn's record returns. No channel, no factory and no session is involved,
because none is needed: the class is a pure event handler over a small amount of guarded state, and
driving it directly is what makes each branch of its matching independently falsifiable. A turn is
driven as the session drives it: `BeginTurn`, the turn's events, `EndTurn`.

**Every event driven through it is a real SDK event object.** Each session event type the adapter
matches on has a public constructor taking no arguments and a settable payload, so the tests construct
genuine instances and dispatch them through the production matching code. Nothing about the event
shapes is simulated, which is what distinguishes a worthwhile offline test of this class from one
that only verifies a local imitation.

Core's `TranscriptEntry` is used as itself rather than stubbed. It is the contract this class
produces, and substituting it would verify the substitute — in particular, its refusal of a tool
entry with no identifier is exactly why this class skips one.

**What is out of automated scope, stated honestly.** Four things.

- **The threading is not exercised.** The SDK documents that handlers are invoked serially, in
  arrival order, on a background thread, and never concurrently with each other on one session, so
  the lock here guards cross-thread *reads* rather than concurrent writes. A test that raced its own
  assertions would prove nothing about the class and would be non-deterministic; the lock is
  justified by the SDK's documented contract and reviewed rather than measured.
- **Which events a live runtime actually emits, and when, is unverified.** The tests establish what
  this class does with each event; they cannot establish that a live Copilot session emits a usage
  event before it goes idle, or emits a compaction event when it compacts.
- **Late events are attributed by arrival, not by identity.** An event is attributed to the turn that is
  open when it arrives, and dropped when none is. The tests establish both; they cannot establish that a
  live runtime never delivers a turn's event after the wait that ends that turn has returned, which the
  design relies on the SDK's serial, in-order dispatch to guarantee.
- **The registration is not verified here.** That the handler reaches the session before it is
  created is `CopilotProviderSessionFactory`'s doing and is verified there.
- **That the provider session refuses a turn whose record says it reported no usage is not
  verified here.** That refusal belongs to the provider session; the unit asserts only what the
  record says. See the per-turn usage scenario below.

Unit tests reside in `CopilotSessionObserverTests.cs`, with the event builders in
`FakeCopilotTurnChannel.cs`, both within the `DemaConsulting.AgentKit.Agents.Copilot.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None. No Copilot runtime is started, **no credential is used**, and no network
  access is made
- **Mocking**: None; the SDK's own event types are constructed directly
- **File system**: None
- **Isolation**: Each test constructs its own observer; no state is shared

### Acceptance Criteria

A unit test run passes when every scenario below passes without error or exception beyond those
explicitly asserted. Any usage figure not held as reported, any session reading cleared by a turn boundary,
any entry recorded out of arrival order, any entry returned twice, any previous turn's work, error, usage
report or call fact carried into the next turn's record (including one that arrived while no turn was open),
any nested agent's traffic recorded, any unidentified tool call recorded, any empty
assistant message recorded, any failed tool recorded without its error, any compaction, truncation, context
clearing or snapshot rewind that fails to mark the history rewritten, any session-start fact reported as a
turn's call fact, or any exception escaping the handler constitutes a failure.

### Test Scenarios

#### AgentKitAgentsCopilot-CopilotSessionObserver-HoldsTheLatestUsageReading: The Runtime's Figures, Unchanged

**Tests**:

- `CopilotSessionObserver_OnEvent_UsageInfo_IsHeldAsTheLatestReading`
- `CopilotSessionObserver_OnEvent_SecondUsageInfo_ReplacesTheFirst`
- `CopilotSessionObserver_OnEvent_UsageWithoutSplit_HoldsNoConversationFigure`
- `CopilotSessionObserver_EndTurn_KeepsTheUsageReadingButNotTheTurnsReportOfIt`

Dispatches a usage event carrying three distinct figures and asserts all three are held exactly as
they arrived; then dispatches a second and asserts it replaces the first, because Copilot's usage is
cumulative session state and the newest reading is simply the truth. The third asserts a reading with
no conversation split is held as such rather than given an invented one, so the decision about what
to do with the absence is made where it can be reasoned about.

The fourth is the deliberate distinction between session state and turn facts, asserted rather than
left to inspection: a reading survives a turn boundary, while the record of a later turn that
reported nothing says so. Clearing the reading each turn would make a session that had already
reported indistinguishable from one that never had, and the session above would refuse a turn it
could perfectly well measure.

#### AgentKitAgentsCopilot-CopilotSessionObserver-RecordsTheTurnsWork: Arrival Order, Once, This Turn Only

**Tests**:

- `CopilotSessionObserver_EndTurn_ReturnsEntriesInArrivalOrder`
- `CopilotSessionObserver_EndTurn_Twice_ReturnsNothingTheSecondTime`
- `CopilotSessionObserver_BeginTurn_DiscardsATurnThatWasNeverEnded`
- `CopilotSessionObserver_OnEvent_BetweenTurns_IsNotCarriedIntoAnyTurn`
- `CopilotSessionObserver_OnEvent_UnrelatedEvent_IsIgnored`

Dispatches a whole turn's worth of events — an announcement, a call, its result, an answer — and
asserts the four entries in the order they arrived, with the pair sharing the runtime's identifier.
Arrival order is what makes the record a description of the turn rather than a set of things that
happened during it.

The second asserts a turn's work is handed over exactly once: the observer keeps no copy, so a second
request for the same turn returns an empty record. The third leaves a turn open, with an entry, an
error and a model call, begins another, and asserts the new turn's record holds none of them, which
is what stops the work of a turn that failed part-way being attributed to the next. The fourth
dispatches every kind of per-turn event, with no turn open, before the first turn and again after one
ended, and asserts the next turn's record is empty in every respect while the session-level reading
still took the usage event. The fifth is the negative case: an event this adapter has no use for
changes nothing at all — not the reading, not the entries, not the rewritten flag, not the error —
because the runtime emits a great deal that is not part of a conversation.

#### AgentKitAgentsCopilot-CopilotSessionObserver-RecordsToolOutcomes: Failures, Gaps and Children

**Tests**:

- `CopilotSessionObserver_OnEvent_ToolFailure_RecordsTheErrorAsTheResult`
- `CopilotSessionObserver_OnEvent_ToolCallWithoutAnIdentifier_IsSkipped`
- `CopilotSessionObserver_OnEvent_EmptyAssistantMessage_IsNotRecorded`
- `CopilotSessionObserver_OnEvent_NestedAgentEvents_AreNotRecorded`
- `CopilotSessionObserver_OnEvent_SubAgentSessionEvents_ChangeNothing`

The first asserts a failed tool is recorded with the runtime's error as that call's result. The model
saw the failure and reasoned from it, so a history showing the call succeeding — or showing no result
at all — would seed a future session with a conversation that did not happen.

The second dispatches a tool start with a null identifier and one with a blank identifier, and
asserts neither is recorded and nothing is thrown. The SDK marks the identifier required, but the
runtime's events arrive by deserialization, which sets members directly and does not enforce that
modifier — so the absence is representable rather than theoretical, and throwing on the runtime's own
dispatch thread would surface as an SDK fault rather than an AgentKit one.

The third asserts an empty assistant message is not recorded: the runtime emits assistant messages in
phases, and an empty one is not something the model said.

The fourth is the judgment call, asserted so it is a decision rather than an accident. A delegated run
is scripted: this conversation's call, the child's own call, result and message, each attributed by
the SDK's agent identity to the child rather than to the root agent, and then this conversation's
result. The test asserts exactly two entries — the outer call and its result — so the child's three
events are demonstrably excluded while the call that started the child is demonstrably kept.

The fifth dispatches, each attributed to a sub-agent on the event envelope, a usage reading, a
compaction start, a truncation, a cleared context, a snapshot rewind and a session error, during a
turn in flight. It asserts no usage reading is held, the turn's record says it reported no usage, the
history is not marked rewritten, the record holds no error and no entry. Those events describe the
nested agent's own context, so taking any of them would move this session's occupancy, end the
session over a rewrite it never underwent, or name the wrong cause.

#### AgentKitAgentsCopilot-CopilotSessionObserver-DetectsRewrittenHistory: Every Way the Runtime Rewrites

**Tests**:

- `CopilotSessionObserver_OnEvent_TruncationEvent_MarksHistoryRewritten`
- `CopilotSessionObserver_OnEvent_CompactionEvent_MarksHistoryRewritten`
- `CopilotSessionObserver_OnEvent_ContextClearedOrRewound_MarksHistoryRewritten`
- `CopilotSessionObserver_OnEvent_UnrelatedEvent_IsIgnored`

Compaction, truncation, clearing the context window and rewinding to a snapshot are different runtime
behaviors with the same consequence for AgentKit — the transcript the engine holds stops describing
the conversation the provider does — so each is asserted. The third dispatches the SDK's own
context-cleared event and its snapshot-rewind event to an observer each and asserts both mark the
history rewritten; those two are the further ways the current SDK lets the runtime discard history,
and an observer that matched only on compaction and truncation would let either pass unnoticed. The
negative case asserts the flag is not set by anything else. This is the only evidence available
offline that a runtime which ignores the request to stop compacting can be detected at all; whether a
live runtime ever emits these events while AgentKit is driving it is stated as unverified in
*AgentKitAgentsCopilot System Verification Design*.

#### AgentKitAgentsCopilot-CopilotSessionObserver-AnswersWhetherThisTurnReportedUsage: This Turn, Not the Session

**Tests**:

- `CopilotSessionObserver_EndTurn_KeepsTheUsageReadingButNotTheTurnsReportOfIt`
- `CopilotProviderSession_Send_UsageReportedThenOmitted_RefusesTheLaterTurn`

The unit test reports usage on a first turn and none on a second, and asserts the first turn's record
says it reported, the second's says it did not, and the session's own reading, which the second turn
never re-reported, is still held. The scenario that falsifies the failure the answer exists to
prevent sits one level up, where the refusal it governs is made: usage reported on a first turn and
omitted on a second leaves the kept reading non-null when the second turn is judged, so only a
per-turn answer refuses it. A session-wide question would pass, occupancy would sit frozen at the
first turn's figure while the conversation kept growing, and the engine would rotate later and later
against a number that had stopped moving, which is the defect the sibling ChatClient adapter shipped
with. That scenario is described in full in *CopilotProviderSession Unit Verification Design*.

#### AgentKitAgentsCopilot-CopilotSessionObserver-RemembersTheRuntimesError: The Cause of a Silent Turn

**Tests**:

- `CopilotSessionObserver_OnEvent_SessionError_IsCapturedForTheTurn`
- `CopilotSessionObserver_EndTurn_EachTurnReportsOnlyItsOwnFacts`

The first asserts a session error's message is returned in the record of the turn that reported it,
which is what lets the provider session's refusal of a silent turn name a cause an application can
act on instead of reporting only that nothing came back. The second is the invariant below, whose
second turn reports nothing and so asserts the first turn's error does not reappear: an error carried
into a later turn would name the wrong cause in the one message whose whole job is to name the right
one, and would read as authoritative for saying the runtime reported it.

#### AgentKitAgentsCopilot-CopilotSessionObserver-RecordsTheTurnsModelCalls: The Turn's Facts, and Only Its

**Tests**:

- `CopilotSessionObserver_OnEvent_ModelCalls_AreSummedWithTheLastCallsFacts`
- `CopilotSessionObserver_OnEvent_LastCallOmittingTheModel_ClearsTheEarlierCallsModel`
- `CopilotSessionObserver_EndTurn_NoModelCall_HasNoFigures`
- `CopilotSessionObserver_OnEvent_SessionStart_IsHeldForTheWholeSession`
- `CopilotSessionObserver_OnEvent_NestedAgentModelCall_IsIgnored`
- `CopilotSessionObserver_OnEvent_ModelCallWithoutTokens_LeavesThemAbsent`
- `CopilotSessionObserver_OnEvent_CounterOmittedByAnyCall_IsReportedAbsentNotAsASubtotal`
- `CopilotSessionObserver_OnEvent_ContentFilteredCall_IsRecorded`
- `CopilotSessionObserver_EndTurn_EachTurnReportsOnlyItsOwnFacts`

Real `AssistantUsageEvent` and `SessionStartEvent` objects are driven through the observer. A tool loop of two model
calls is summed for tokens and reports the second call's model, returned model and finish reason. A tool loop whose last
call names no model reports none, not the first call's. A turn in which the runtime reported nothing has a record with
no figures at all — absent, not zero. The model and runtime version stated at session start are held for the whole
session, and are absent from every turn's call facts. An event carrying a nested agent's identity changes nothing. A
call that omits one token count leaves that count absent while keeping the other. A counter that any call of the turn
omitted is reported absent for the turn, not as a subtotal of the calls that reported it, and the next turn starts
complete again. A content-filter flag is recorded so the finish reason can say so.

**The invariant: a turn's record holds only that turn's facts, including when the turn reports nothing.** The last
test starts a session that has stated a model and a runtime version, runs a first turn that reports a tool call and
its result, an answer, a session error, a usage reading and two model calls (the second naming a returned model, a
finish reason and a content-filter flag), then runs a second turn that reports nothing. It asserts the first record
holds all of it, the second record holds none of it (no entries, no error, no usage report, call facts of all-absent
and zero calls), and the facts the session stated once are still held as session state.
