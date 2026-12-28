## CopilotSessionObserver

![AgentKit Copilot Agents Structure](AgentKitAgentsCopilotView.svg)

The `CopilotSessionObserver` class watches one Copilot session's event stream and holds what the
adapter above it cannot otherwise see.

### Purpose

**A Copilot turn reveals itself through events, not through a return value.** The runtime's wait
hands back the final assistant message and nothing else; the tool calls, the tool results, and —
decisively — the session's occupancy and its window arrive as session events. This class is where
they are caught. It is handed to the session options as `Events.OnEvent` at creation time, which
the SDK registers on the session *before* the create request is issued, so the very first turn is
covered.

**It is the Copilot analogue of the ChatClient adapter's per-turn capture, with a structural difference.** That adapter
creates its capture for each send and passes it down with the request, because it owns the request pipeline. The Copilot
SDK registers an event handler once, before the session exists, so here the handler is session-long and the per-turn
capture is attached to it by `BeginTurn` and detached by `EndTurn`. The rule is the same in both: a turn's facts are
captured for the turn and read from it afterwards, never held as a "last value" that the next turn must remember to
reset.

**Per-turn facts belong to the turn, not to the observer.** The observer must live as long as the session,
because the SDK registers its handler before the create request, so it cannot be created per turn. Everything a
single turn reports therefore lives in a **capture** that `BeginTurn` opens, that only that turn's root-agent events
are appended to, and that `EndTurn` closes and returns as an immutable `CopilotTurnRecord`. The observer keeps no
tool entry, error, model, token, finish-reason or usage-reported field of its own, so nothing a turn reported can
reach the next turn and a turn that reports nothing reports nothing. An event that arrives while no turn is open
belongs to no turn and is dropped for per-turn purposes.

**What the observer does hold across turns is session state, and nothing else.** The latest usage reading is the
session's cumulative occupancy: it is true whether or not any one turn re-reported it, so clearing it per turn
would make a turn that reported none indistinguishable from a session that never has, and the session above would
refuse a turn it could perfectly well measure. The rewritten-history flag latches, because a rewrite cannot be
undone. The model and runtime version stated once in the runtime's session-start event describe the session, not a
call. None of these is evidence of what answered a call, and the session above reports none of them as one.

**Thread safety.** The SDK invokes handlers serially, in arrival order, on a background thread, and
never concurrently with each other on one session. So no handler can run while another is — but
the reads happen on the caller's thread while that background thread may be writing, so every field, including
the open capture, is guarded by one lock.

The class is internal: it exists to serve `CopilotProviderSession`, and an application has no use
for it.

### Data Model

- **`_gate`** (`object`) — The single lock guarding every field and the open capture.
- **`_turn`** (`TurnCapture?`) — The capture of the turn now in flight, or null between turns. Invariant: the only
  place a per-turn fact is held; replaced by a new capture when a turn begins and set to null when it ends, so a
  capture never outlives its turn.
- **`_latestUsage`** (`CopilotUsageReading?`) — The most recent reading, or null when the runtime has
  reported none. Invariant: never cleared — it is cumulative session state.
- **`_providerRewroteHistory`** (`bool`) — Whether the runtime has reshaped the session's history
  itself — compacted, truncated, cleared its context or rewound it to a snapshot. Invariant: once
  true, never false again; a rewrite cannot be undone.
- **`_startedModel`**, **`_startedRuntimeVersion`** (`string?`) — The model and the runtime version the
  runtime stated in its session-start event. Session state: stated once, never part of a turn's record.

**`TurnCapture`** (private nested class) holds one turn's facts: its entries in arrival order, whether a usage
reading arrived, the message of the last session error, and the call facts. Tokens are **summed** over the turn's model
calls and stay null until a call reports one, so absent is never recorded as zero; a call that omits a counter sets that
counter's incomplete flag, and the counter is then reported as null for the turn rather than as a partial subtotal. The
model, the model identifier the provider returned, the finish reason and the content-filter flag are those of the
**last** call, the one that produced the answer (assigned as that call stated them, so a last call that names none
leaves them absent rather than keeping an earlier call's). It is not thread-safe by itself: the observer touches it
only under `_gate`, and its only exit is `ToRecord`, which copies it into an immutable record.

**`CopilotTurnRecord`** is that immutable record: the entries, a `CopilotCallFacts` (input tokens, output tokens, model,
returned model, finish reason, content-filter flag, number of model calls; a token figure is null when no call reported
it or any call omitted it), whether usage was reported in the turn, and the turn's last session error message. It is
the only way a per-turn fact leaves the observer.

Each session-level field is published by a property that reads it under the lock: `LatestUsage`,
`ProviderRewroteHistory`, `StartedModel` and `StartedRuntimeVersion`.

**Why the turn's usage report is its own fact.** The reading is deliberately kept across a turn boundary, so a check
written against it asks whether the *session* has ever reported. A runtime that answered a later turn without reporting
would pass such a check on the previous turn's figure, leaving occupancy frozen while the conversation kept growing and
the engine rotating later and later against a number that had stopped moving. That is the defect the ChatClient adapter
shipped with. The record's `UsageReported` is the per-turn question, and `CopilotProviderSession` asks it.

`CopilotUsageReading` is a small immutable snapshot of one usage event — the occupancy, the limit and
the conversation's share, in the runtime's own `long` currency. It is a snapshot rather than a
reference to the SDK's event data, because that data is mutable and belongs to the runtime; and it
keeps the wider currency so the narrowing happens in one visible place, in
`CopilotProviderSession.CurrentUsage`.

### Key Methods

#### OnEvent(SessionEvent sessionEvent)

**Purpose:** Record one event from the session's stream.

**Algorithm:** An event attributed to a sub-agent is skipped before matching. Otherwise, under the lock, match the event
against the kinds this adapter has a use for. A usage event becomes the latest reading, and is noted on the open turn's
capture, if any, as having been reported; the reading is set first, so a turn never reports usage while the reading is
absent. A tool execution start becomes a tool-call entry rendered by name and arguments; its completion becomes a
tool-result entry carrying the result's content, or the runtime's error message where the tool failed, or the empty
string where it reported neither. An assistant message becomes an assistant entry. A session error becomes the turn's
error. A model-call usage event (`AssistantUsageEvent`) is folded into the turn's call facts (see `TurnCapture`). Each
of those four is appended to the open turn's capture, and ignored when no turn is open. Any of the six events by which
the runtime reports reshaping the conversation itself marks the history rewritten: a compaction starting, a compaction
summarized, a compaction completed, a truncation, the context window cleared, and a rewind to a snapshot. Each discards
or replaces history the engine believes it owns, so each is treated alike. A session-start event states the model and
runtime version the session started with. Everything else is ignored.

**Every event attributed to a sub-agent is skipped, before it is matched.** A nested agent the
runtime ran on this session's behalf has its own thread of tool traffic and its own messages, and the
runtime attributes each such event on the event envelope: an event's `AgentId` is absent for the root
agent and for session-level events, and names the sub-agent otherwise. Only events whose `AgentId` is
absent change any state. The sub-agent's tool traffic and messages were never part of this
conversation and the model was never shown them as such, so recording them would seed a future
session with a history it does not recognize. Any usage reading, history rewrite or error a sub-agent
reports describes its own context rather than this session's, so taking it would move this session's
occupancy, end the session over a rewrite it never underwent, or name the wrong cause. The call that
*started* the nested agent is recorded, because that one happened in this conversation. This is a
judgment call, recorded rather than assumed.

**A tool call with no usable identifier is skipped**, because a transcript entry requires one so a
call can be paired with its result, and an unidentified call could not be paired. The runtime's
events arrive by deserialization, which sets members directly and does not enforce the ones the SDK
marks required, so the absence is representable rather than theoretical. An empty assistant message
is skipped for a related reason: the runtime emits assistant messages in phases, and an empty one is
not something the model said.

**This method never throws.** It runs on the runtime's dispatch thread, where an exception would be
attributed to the SDK rather than to this library, so the matching is total by construction: every
branch either records something well-formed or does nothing.

**Preconditions:** None.

**Postconditions:** At most one state change, applied under the lock.

#### BeginTurn()

**Purpose:** Open the capture for a turn, so the turn's events have somewhere to go.

**Algorithm:** Under the lock, replace the open capture with a new, empty one. Called before the prompt is sent, so
what `EndTurn` returns belongs to this turn and no other's. A capture still open from a turn that was never ended is
discarded rather than inherited, so a turn that failed mid-flight cannot hand its entries, its error or its model calls
to the next turn. The session-level state is not touched.

**Preconditions:** None.

**Postconditions:** A new empty capture is open; the kept reading, the rewritten-history flag and the
session-start facts are unchanged.

#### EndTurn()

**Purpose:** Close the turn in flight and return everything it captured.

**Algorithm:** Under the lock, take the open capture (an empty one when none is open), clear the open capture, and copy
the taken capture into an immutable `CopilotTurnRecord`. Called in every outcome of a turn, a failed or canceled one
included, so a capture never stays open to collect a stray later event; an event arriving after it, while no turn is
open, is dropped for per-turn purposes. The observer holds nothing of the turn afterwards: the record is the only copy,
so a second call returns an empty record.

**Correlation.** A turn's events are attributed to it by arrival between `BeginTurn` and `EndTurn`, which is what the
SDK's serial, in-order dispatch makes sound: the runtime reports a turn's events before the idle that completes the
wait. An event is not tagged with a turn, so one that was delivered late, after `EndTurn` and before the next
`BeginTurn`, is dropped rather than carried forward, and the design relies on the wait not returning before the turn's
events have been dispatched.

**Preconditions:** None.

**Postconditions:** No capture is open. The record holds the turn's entries in arrival order, its call facts, whether
it reported usage and its last error.

#### DescribeCall(ToolExecutionStartData start) and DescribeResult(ToolExecutionCompleteData complete)

**Purpose:** Render a call and its outcome for the transcript.

**Algorithm:** A call renders as its name and its arguments; an unnamed tool renders under a fixed
placeholder, because a call with no name is still a call that happened and dropping it would leave
its result paired with nothing. A result renders as the tool's content, else the runtime's error
message, else the empty string. The transcript is read by a summarizer rather than executed, so the
arguments are recorded for what they say about the call rather than to be parsed back; and a tool
that failed is recorded with its error because the model saw that failure and reasoned from it.

**Preconditions:** None beyond the event's own shape.

**Postconditions:** One line of transcript text.

#### TurnCapture

**Purpose:** Hold one turn's facts while it runs and freeze them when it ends.

**Algorithm:** Appends an entry, notes that usage was reported, keeps the last session error, and folds each
model call into the call facts (summing tokens while every call reports them, taking model, returned model, finish
reason and content-filter flag from the latest call). `ToRecord` copies the result into a `CopilotTurnRecord`. It is
private to the observer and reachable only under the observer's lock, so no branch of the matching can forget the lock,
and a capture that has been closed is unreachable.

**Preconditions:** Used only under the owning observer's lock.

**Postconditions:** Holds nothing from any other turn.

### Error Handling

| Condition | Handling |
| --- | --- |
| Event kind this adapter has no use for | Ignored |
| Tool event with no usable call identifier | Skipped; nothing recorded |
| Assistant message with no text | Skipped; nothing recorded |
| Event belonging to a nested agent | Skipped before matching; no state changes |
| Tool reported neither result nor error | Recorded as an empty result |
| Per-turn event while no turn is open | Dropped; the next turn's record is unaffected |

Nothing here throws, by design. This class runs on the runtime's own dispatch thread, and an
exception raised there would surface as an SDK fault rather than as an AgentKit one — so every
condition that could produce a malformed entry produces no entry instead. What that costs is
visible: a tool call the runtime failed to identify is absent from the seeded history. What it buys
is that the runtime's event loop is never destabilized by this library.

### Dependencies

- **AgentKitCore** — supplies `TranscriptEntry`; see *SessionTranscript Unit Design*.
- **Microsoft.Copilot.SDK** — supplies the session event hierarchy, its envelope's agent attribution
  and its payloads; see *Microsoft.Copilot.SDK Design*.

### Callers

`CopilotProviderSessionFactory` constructs one per session and registers its handler on the session options;
`CopilotProviderSession` opens and closes each turn on it and reads its session-level state. Nothing else uses it.
