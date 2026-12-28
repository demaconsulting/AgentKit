## CopilotProviderSession Unit Verification Design

This document describes the unit-level verification strategy for the `CopilotProviderSession` class.

### Verification Approach

`CopilotProviderSession` is verified through unit tests that exercise it exactly as the session
engine does — obtain it from `CopilotProviderSessionFactory`, take turns, read the occupancy, release
it — against a scripted turn channel that contacts nothing, records every prompt it was handed, and
replays a sequence of session events the test wrote.

**Every session under test is obtained from the factory, because that is the only way one exists.**
The constructor is internal and takes a channel whose session was created with a matching observer
already registered as its event handler, so a test that constructed a session around a bare channel
would exercise an arrangement no application can have — one that answers turns and reports no
occupancy at all.

**The events driven through it are the SDK's own event objects.** Every session event type the
adapter matches on has a public constructor taking no arguments and a settable payload, so the tests
construct genuine `SessionUsageInfoEvent`, `ToolExecutionStartEvent`, `ToolExecutionCompleteEvent`,
`AssistantMessageEvent`, `SessionTruncationEvent`, `SessionCompactionStartEvent`,
`SessionContextClearedEvent`, `SessionSnapshotRewindEvent` and `SessionErrorEvent` instances and
dispatch them through the adapter's own matching code. Nothing
about the event shapes is simulated, which is what makes an offline test of this adapter worth
running.

**Usage is scripted because it is the fact under test.** Copilot's occupancy, limit and conversation
split arrive as an event and this class's account of the window comes from nowhere else, so the
scripted runtime reports figures the test chose — including, deliberately, no figure at all, which is
the condition the class refuses rather than estimates around, and figures beyond the representable
range, which is the condition it clamps rather than throws on.

Core's session types — `ProviderSessionSeed`, `ProviderTurn`, `TranscriptEntry` and `ContextUsage` —
are used as themselves rather than stubbed. They are the contract this class implements, and
substituting them would verify the substitute.

**What is out of automated scope, stated honestly.** A live run against the Copilot runtime is not
part of these tests: no assertion here needs a network, a credential or a model's non-determinism.
Two behaviors follow from that and are stated rather than implied. **Whether a live conversation ever
crosses the raised compaction threshold before the engine rotates it is unverified** — the threshold
is a margin rather than a guarantee, and what is verified is that a session which sees the runtime
compact or truncate refuses the next turn, naming the cause. And **whether a live runtime emits its
usage event before the session goes idle is not established here** — what is verified is that a turn
reporting no usage is refused rather than reported with a stale or invented figure. The opt-in live
Copilot suite's rotation scenario shows it on the real runtime: every turn there was accepted, which
a runtime reporting usage only after going idle would have made impossible. The argument checks in the
internal constructor are not exercised directly either: an application reaches this class only
through the factory, so they are a guard on an internal contract rather than behavior an application
can trip.

**Carrying the seeded record is verified elsewhere, deliberately.** Most sessions here are opened
from a bare seed, so no record is pending and the prompt a turn sends is the caller's message
unchanged — which is what makes the prompt assertions in these scenarios mean what they say. That a
record rides the first message, once, ahead of the message the engine was already sending is asserted
where a rotation actually produces one: at the factory level in *CopilotProviderSessionFactory Unit
Verification Design*, and end to end in *AgentKitAgentsCopilot System Verification Design*.

Unit tests reside in `CopilotProviderSessionTests.cs` — the turn, the occupancy and the refusals — and
`CopilotProviderSessionCallTests.cs` — the per-call options, the limits, the call metadata and the typed call —
with the scripted runtime in `FakeCopilotTurnChannel.cs`, all within the
`DemaConsulting.AgentKit.Agents.Copilot.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None. No Copilot runtime is started, **no credential is used**, and no network
  access is made
- **Mocking**: A hand-written scripted turn channel replaying the SDK's own event types; no mocking
  framework
- **File system**: None
- **Isolation**: Each test constructs its own runtime, factory, seed and session; no state is shared

### Acceptance Criteria

A unit test run passes when every scenario below passes without error or exception beyond those
explicitly asserted. Any answer recorded twice or not at all, any tool call recorded without the
runtime's own identifier, any nested agent's traffic entering the transcript, any occupancy figure
that is not the one the runtime reported, any non-zero reading before a first turn, any turn accepted
with no usage reported, any turn accepted after the runtime rewrote the history, any turn sent on a
session an earlier turn left unable to account for the conversation, any empty answer recorded in
place of a runtime failure, any turn failure that reaches the caller as the SDK's own exception or
carries a token anywhere in its chain, any released session that accepts a turn, or any disposal
that reaches the caller's client constitutes a failure.

### Test Scenarios

#### AgentKitAgentsCopilot-CopilotProviderSession-SendsOneTurnPerMessage: One Prompt, One Answer, Recorded Once

**Test**: `CopilotProviderSession_Send_Answer_IsReturnedAndRecordedOnce`

Scripts a turn that reports its occupancy and produces one assistant message, and asserts the answer
comes back, that the recorded history holds it exactly once, and that exactly one prompt reached the
runtime. Recording it once is the assertion that matters: the runtime delivers its final assistant
message **twice** — as an event the observer collects and as the value the wait returns — so an
implementation that recorded both would show the model saying the same thing twice and would bill the
conversation for it at every rotation.

#### AgentKitAgentsCopilot-CopilotProviderSession-RecordsToolTraffic: Identified Pairs, and Nothing a Child Did

**Tests**:

- `CopilotProviderSession_Send_ToolCallAndResult_AreRecordedAsAPairCarryingTheRuntimesCallId`
- `CopilotProviderSession_Send_NestedAgentEvents_AreNotRecorded`

Scripts a turn that calls a tool, receives a result, and then answers, and asserts the three entries
in order with the call and its result sharing the runtime's own identifier — which is what lets a
rotation keep them together. The second scenario scripts a delegated run: the runtime starts a nested
agent, which produces tool traffic and a message of its own under the call that started it. The test
asserts this conversation's call and its result are recorded and the child's three events are not.
That distinction is worth its own scenario because a transcript that absorbed a child's traffic would
seed a future session with a conversation the model was never shown.

#### AgentKitAgentsCopilot-CopilotProviderSession-ReportsTheRuntimesUsage: The Runtime's Figures, Passed Through

**Tests**:

- `CopilotProviderSession_CurrentUsage_AfterTurn_ReportsTheRuntimesOccupancyAndLimit`
- `CopilotProviderSession_CurrentUsage_ConversationSplit_IsPassedThroughNotInferred`
- `CopilotProviderSession_CurrentUsage_NoSplitReported_CreditsItAllToTheConversation`
- `CopilotProviderSession_CurrentUsage_LongFiguresBeyondIntRange_AreClamped`
- `CopilotProviderSession_CurrentUsage_ConversationBeyondTheTotal_IsHeldToIt`

Scripts occupancy and limit figures no estimate would arrive at and asserts both come back unchanged;
then scripts a session whose overhead is most of what it occupies and asserts the conversation is the
runtime's own figure and the overhead is the difference, rather than the whole reading being treated
as conversation. The third is the boundary on the other side: a runtime reporting no split is not
given an invented one — the whole reading is credited to the conversation, which allows no overhead
at all and so rotates strictly earlier than a correct split would.

The last two are the arithmetic this class must not get wrong in the direction that throws. A runtime
reporting figures beyond the representable range is clamped, because reading usage is documented as
unable to fail; a runtime reporting a conversation larger than its own total is held to the total,
because `ContextUsage` refuses that combination and this property must not throw. Both are scripted
explicitly rather than argued, because both are exactly the kind of boundary that is reasoned about
once and then broken by a later edit.

#### AgentKitAgentsCopilot-CopilotProviderSession-ZeroBeforeTheFirstTurn: Nothing Sent Means Nothing Occupied

**Test**: `CopilotProviderSession_CurrentUsage_BeforeFirstTurn_OccupiesNothing`

Constructs a session from the seed a rotation produces — a consolidated record and a verbatim turn —
and reads the occupancy before any turn, asserting nothing is occupied, that the window is
representable, and that the runtime was contacted not at all. The seed is deliberately non-empty:
the reading is taken in the state every replacement session is created in, which is the state a naive
implementation would report the seed's size for and rotate on immediately.

#### AgentKitAgentsCopilot-CopilotProviderSession-RefusesUnreportedUsage: A Turn Reporting No Usage Is Refused

**Tests**:

- `CopilotProviderSession_Send_NoUsageReported_Throws`
- `CopilotProviderSession_Send_UsageReportedThenOmitted_RefusesTheLaterTurn`

Error paths. The first scripts a runtime answering normally while reporting no usage at all, and
asserts the turn fails with a message naming the missing fact. The message is asserted rather than only the exception
type, because a refusal an application cannot act on is no better than the guess this class declines
to make.

The second is the one a session-wide check would miss: a first turn reports usage normally, so the
kept reading is non-null when the second turn is judged. Only a per-turn question refuses it. Without
that distinction a runtime that quietly stopped reporting would leave occupancy frozen at the last
figure while its conversation kept growing — the same defect the ChatClient adapter carried and had
fixed.

#### AgentKitAgentsCopilot-CopilotProviderSession-RefusesARewrittenHistory: A Rewritten History Ends the Session

**Tests**:

- `CopilotProviderSession_Send_ProviderCompactedOrTruncated_RefusesTheTurn`
- `CopilotProviderSession_Send_ContextClearedOrRewound_RefusesNamingTheRewrite`
- `CopilotProviderSession_Send_AfterARewrite_RefusesWithoutSendingTheTurn`

Error path, and the one guarding a defect that is otherwise invisible. Scripts a turn during which
the runtime truncates the history itself — the runtime then answers normally and reports its
occupancy, so **every other assertion in this file would pass**. The test asserts the turn is refused
and that the message names both the truncation and the raised compaction threshold the session was
created with, because that is what an application would need to act on. Without this scenario, two
compactors acting on one conversation would produce no exception anywhere: the engine would simply
start seeding replacements from a history the provider had discarded.

The second scripts one session whose runtime clears the context window and one whose runtime rewinds
to a snapshot, each then answering normally. It asserts both turns are refused and that each message
names the rewrite that happened — cleared, or rewound — rather than only compaction and truncation,
and that neither attributes a clear or a rewind to the conversation's growth: the explanation is
generic across the four kinds, saying growth is the usual cause only of a compaction or truncation
and that a clear or a rewind is an operation on the session itself, so the diagnostic does not send
a host looking for the wrong cause.

The third proves the refusal is raised *before* the next turn is sent, by asserting the runtime
received no further prompt. That distinction is the whole value of the latch: detecting the first
rewrite can only happen after the fact, but a later turn that reached the runtime would let the model
run the application's tools, with their real side effects, against a conversation the engine no longer
describes — and a host retrying an `InvalidOperationException`, which is the ordinary response, would
cause it again on every attempt. A test asserting only the exception would pass against a session that
reported the divergence and then kept working.

It is one latch, shared with the session-ending scenario below: a rewrite and a turn the session could
not record leave the runtime in the same state relative to the transcript, so they end the session
the same way and are refused through the same check.

#### AgentKitAgentsCopilot-CopilotProviderSession-RefusesASilentSession: A Silent Session Is Not an Empty Answer

**Tests**:

- `CopilotProviderSession_Send_NoAssistantMessage_ThrowsNamingTheRuntimeError`
- `CopilotProviderSession_Send_NoAssistantMessageAndNoError_ThrowsSayingSo`
- `CopilotProviderSession_Send_NoAssistantMessageQuotingAToken_IsRedacted`

Error paths. The first scripts a runtime that reports an error and produces no assistant message, and
asserts the refusal carries the runtime's own message — recording an empty answer there would present
a runtime failure as a model with nothing to say, and the engine would seed the next session from a
turn that never happened. The second is the boundary: a session that went idle with no answer and no
error is still refused, and says so rather than naming a cause it does not have. The third opens the
session with a sign-in that knows a secret of no GitHub token shape, scripts the runtime's error
quoting that secret and a `gho_` token, and asserts the refusal reads
`The runtime reported: refused <redacted> and gho_<redacted>` with neither value in its string form.

That the named cause belongs to *this* turn needs no scenario here: the cause is read from the turn's own
record, which holds only errors the observer attributed to that turn — asserted directly in
*CopilotSessionObserver Unit Verification Design* — and a turn that failed ends the session outright, so there
is no second turn on this session that could inherit a stale cause.

#### AgentKitAgentsCopilot-CopilotProviderSession-EndsOnATurnItCouldNotRecord: A Turn the Runtime Took Ends the Session

**Tests**:

- `CopilotProviderSession_Send_AfterATurnItCouldNotRecord_RefusesWithoutSending`
- `CopilotProviderSession_Send_ChannelFails_EndsTheSessionAndHandsNothingBack`
- `CopilotProviderSession_Send_ChannelFailureQuotingAToken_IsRelayedRedacted`
- `CopilotProviderSession_Send_SessionErrorQuotingAToken_IsRelayedRedacted`
- `CopilotProviderSession_Send_Canceled_PassesTheCancellationUnchanged`

Error paths, and the ones that distinguish refusing from merely reporting. The first scripts a turn
the runtime answers normally while reporting no usage — so the turn is refused *after* the runtime
has already taken it — and then attempts a second turn that would otherwise have succeeded. The test
asserts three things together: the first refusal names the missing usage; the second attempt sends
**nothing** to the runtime, compared against the prompt count taken immediately after the first
refusal; and the second refusal names the original failure rather than inventing a fresh one.

The prompt-count assertion is the scenario's whole value. Past the send the runtime may hold a turn
the engine's transcript does not, and on a first turn it has also consumed the seeded record, which
will not be sent again. Retrying an `InvalidOperationException` is the ordinary host response, and a
session that reported the failure and then kept working would run the application's tools, with their
real side effects, against a conversation the engine no longer describes — once per attempt. A test
asserting only the exception type would pass against exactly that session.

The second scripts the **send itself** failing, which is the case that shows the guard opens at the
send rather than after it: the channel throws, the failure reaches the caller carrying the runtime's
own message, and the next turn is refused and reaches the runtime not at all. A session cannot tell
whether a prompt it handed over arrived, so a failed send is as uncertain as a turn that came back
wrong and ends the session the same way.

Scripting the first failure as an unreported usage rather than as a rewrite is deliberate: it proves
the rule is about *where the failure happened* rather than about which condition held, which is what
makes one latch correct for every cause.

The third, `CopilotProviderSession_Send_ChannelFailureQuotingAToken_IsRelayedRedacted`, opens the
session with a sign-in that knows a secret of no GitHub token shape and scripts the send failing with
an `IOException` quoting that secret and a `gho_` token. The first send throws a new `IOException`,
not the channel's own: its message carries `<redacted>` in place of each value, its inner exception
is a `CopilotRedactedException` naming `System.IO.IOException`, and a walk of its whole chain — every
inner exception and every inner exception of an aggregate — finds neither value in any message,
stack trace or string form. The later refusal, which AgentKit composes, quotes the failure redacted
and passes the same walk.

The fourth, `CopilotProviderSession_Send_SessionErrorQuotingAToken_IsRelayedRedacted`, scripts the
SDK's own shape — an `InvalidOperationException` reading `Session error: …` that quotes both values,
over a cause quoting the secret — and asserts a new `InvalidOperationException` with the redacted
message and a redacted copy as its cause, a clean chain, and a next send refused naming the redacted
text.

The fifth, `CopilotProviderSession_Send_Canceled_PassesTheCancellationUnchanged`, scripts the send
failing with an `OperationCanceledException` that carries nothing to redact, and asserts the very
same instance reaches the caller, so a caller's cancellation handling is unchanged.

#### AgentKitAgentsCopilot-CopilotProviderSession-RejectsInvalidArguments: Bad Arguments Are Refused

**Tests**:

- `CopilotProviderSession_Send_NullMessage_Throws`
- `CopilotProviderSession_Send_Canceled_SendsNothing`

Error paths. A missing message is refused where the application wrote it. The cancellation scenario
asserts not only the exception but that the runtime received no prompt at all, so a canceled turn
costs no call and leaves no message the provider saw but the transcript does not record — and the
scripted channel deliberately does **not** refuse a canceled turn of its own accord, so the assertion
falsifies this class's own check rather than the fake's. A turn on a released session is refused too,
which is asserted in the release scenario below.

#### AgentKitAgentsCopilot-CopilotProviderSession-ReleasesItsSessionNotTheClient: Release Ends the Session, Not the Client

**Tests**:

- `CopilotProviderSession_Dispose_DisposesTheRuntimeSession_AndNotTheClient`
- `CopilotProviderSession_Dispose_Twice_IsPermittedAndRejectsLaterTurns`

Releases a session and asserts the runtime session was released exactly once and that a replacement
can still be created on the same runtime afterwards — which a session that had disposed the client
would have made impossible, and which is exactly what a rotation does. The second asserts repeated
release is permitted, that the session reports itself released, that a later turn is refused, and
that nothing further reached the runtime.

#### AgentKitAgentsCopilot-CopilotProviderSession-HonorsAWindowCeilingDownwardOnly: A Ceiling Only Lowers

**Tests**:

- `CopilotProviderSession_CurrentUsage_StatedCeilingBelowTheRuntimes_LowersTheWindow`
- `CopilotProviderSession_CurrentUsage_StatedCeilingAboveTheRuntimes_IsIgnored`

A pair, and the second is the one that matters. The first shows a ceiling below the runtime's limit
becomes the window the session accounts against, which is what makes a rotation reachable on a
runtime whose smallest window is larger than any conversation a test would produce. The second shows
a ceiling above the limit is discarded — the direction in which a mistake would have the engine
believe it has room the provider will not give, and rotate too late, losing material rather than
merely costing money. A single test of the first kind would pass against an implementation that
assigned the ceiling unconditionally.

The lowering is also exercised on the real runtime, by the opt-in live Copilot suite's rotation
scenario, `AgentKitAgentsCopilotLive_Usage_RotationOnTheRuntimesUsage_PreservesTheCodeword`: a
compacting session given a 2,500-token ceiling, far below any window the runtime reports, rotated
three times in the recorded run and still recalled a codeword stated before the rotations. That suite
is supplementary evidence outside the trace matrix, described in *AgentKitAgentsCopilot System
Verification Design*.

#### AgentKitAgentsCopilot-CopilotProviderSession-DeclaresCapabilities: Only What the Runtime Delivers Is Offered

**Tests**:

- `CopilotProviderSession_Capabilities_UnverifiedRuntime_DeclaresNoPerCallOption`
- `CopilotProviderSession_Capabilities_VerifiedRuntime_DeclaresOnlyMaxToolTurns`
- `CopilotProviderSessionFactory_InternalConstructor_CarriesTheVersionAndTheGateIntoTheSession`
- `CopilotProviderSessionFactory_Capabilities_FollowTheRuntimeVersionGate`

The first opens a session on a runtime the gate does not verify and asserts the declared set is empty: a
declaration that promised the tool-turn limit there would let a caller rely on a bound a runtime that predates
the field ignores. The second opens one on a verified runtime and asserts the tool-turn limit is the only option
declared: the output-token limit, temperature, seed, JSON response and JSON schema response are all absent. The third
drives a turn through a factory handed a runtime version and a verdict and asserts both arrive on the session — the
version on the turn's metadata and the verdict in the capabilities — because a factory that dropped either would
leave every session on the unverified default or with no version, and nothing else would show it. The fourth
reads the factory's profile across the version gate without creating anything and asserts that the session the
factory then creates declares the very same instance, so factory and session cannot disagree.

#### AgentKitAgentsCopilot-CopilotProviderSession-RefusesUnsupportedOptionsBeforeSending: Nothing Is Sent for an Option That Cannot Be Honored

**Tests**:

- `CopilotProviderSession_Send_OptionTheSdkCannotSet_IsRefusedBeforeAnythingIsSent` (one case each for
  the output-token limit, temperature, seed, a JSON response and a JSON schema response)
- `CopilotProviderSession_Send_MaxToolTurns_OnAnUnverifiedRuntime_IsRefusedBeforeAnythingIsSent`
- `ProviderCompletion_CompleteAsyncOfT_OnCopilot_RunsInPromptModeOnAToolFreeSession`

Each option the Copilot SDK has no per-call setting for is set in turn and the typed exception is asserted to name
exactly that option, with **no operation of any kind recorded on the channel** and with the session still
answering a following turn, because the caller's mistake is not the session's. The tool-turn limit is asserted
refused the same way on an unverified runtime. These are the
session's own refusal, the second line of defense: a one-call completion is refused earlier, from the factory's
declaration and before any session is created, which is verified in *CopilotProviderSessionFactory Unit Verification
Design* (`ProviderCompletion_CompleteAsync_OnCopilot_UnsupportedOption_CreatesNoSessionAndSendsNothing` and
`ProviderCompletion_CompleteAsyncOfT_OnCopilot_NativeRequired_CreatesNoSession`). The typed call proves prompt mode
end to end — the schema appears in the instructions of a session created with an empty allow-list and
excluded built-ins, the hostile-looking input does not, the reply is validated and the metadata records
the prompt mode.

#### AgentKitAgentsCopilot-CopilotProviderSession-SendsTheToolTurnLimit: The Limit Rides on the Request

**Test**: `CopilotProviderSession_Send_MaxToolTurns_TravelsOnTheRequest`

The channel records every message it was sent, so the assertion is about what the runtime was asked: the
tool-turn limit is on the request that carried it and absent from the next, which leaves the session's own
default in force.

#### AgentKitAgentsCopilot-CopilotProviderSession-ReportsTheSessionCreditCeiling: Every Call Reports the Ceiling It Ran Under

**Tests**:

- `CopilotProviderSession_Send_ConfiguredSessionMaxAiCredits_IsReportedSeparatelyFromSentOptions`
- `CopilotProviderSessionFactory_CreateAsync_NoMaxAiCredits_SetsNoLimitAndReportsNone`

A session created with a ceiling of 45 makes three calls, one of them also setting the tool-turn limit, and each
reports 45 as its configured session AI-credit ceiling. The sent options stay separate from it: the first call's
sent options equal the defaults and the second's carry only the tool-turn limit. A session created with no ceiling
reports none. The SDK's ceiling is the session's and cannot be cleared or restored per request, so the
session only reports the creation-time one.

#### AgentKitAgentsCopilot-CopilotProviderSession-ReportsCallMetadata: The Record States What the Runtime Said

**Tests**:

- `CopilotProviderSession_Send_ReportsTheCallMetadata`
- `CopilotProviderSession_Send_ModelId_IsTheResponseModelThenTheCallModelAndNeverAVersion`
- `CopilotProviderSession_Send_NoUsageEvent_ReportsNotReported_AndSessionSelectionIsNeverTheAnsweringModel`
- `CopilotProviderSession_Send_NothingNamed_ModelIsNotReportedAndTheVersionFallsBackToStart`
- `CopilotProviderSession_Send_PartialUsageAcrossCalls_ReportsNullNotASubtotal`
- `CopilotProviderSession_Send_CallN_ReportsOnlyCallNsFacts_EvenWhenCallNReportsNothing`
- `CopilotProviderSession_Send_EventBetweenCalls_IsNotReportedOnTheNextCall`
- `ProviderCompletion_CompleteAsyncOfT_OnCopilot_CorrectedReply_CarriesOnlyItsOwnTurnsFacts`
- `CopilotProviderSession_Send_FinalCallOmittingIdentity_DoesNotInheritAnEarlierOne`
- `CopilotProviderSession_Send_NestedAgentUsage_IsNotCounted`
- `CopilotProviderSession_Send_FinishReason_IsPassedThrough`

The first scripts a tool loop of two model calls and asserts every field of the metadata: the provider, the model
identifier the provider returned (the answering model, with no model version and no session-selected model), the
runtime version, tokens summed over both calls, the last call's finish reason, a start time and a duration read from a
stepping clock, the options as requested and as sent, the configured session ceiling, and structured output `None`.
The second is a table: the answering model is the provider's returned identifier, else the call's model, and a dated
identifier is never recorded as a version. The third and fourth show the absences: no usage event leaves the tokens
and the finish reason not reported — not zero — and the model not reported; the model the session selected at start
appears only as the session-selected model and the model the host asked for only as the requested model, never as
the one that answered; and the runtime version falls back to the one the start event states. The fifth drives two
model calls, the second omitting a counter, and asserts that counter is not reported rather than a subtotal.

**The invariant: call N's metadata contains only facts from call N, including when call N reports nothing.** The
sixth scripts a session that started on a named model and runs two calls: the first reports a tool loop of two model
calls (a model, a provider-returned model, usage, a finish reason), the second reports only the session's occupancy.
It asserts the first call's own facts, then that the second call names no model (never the session-selected one, and
never the first call's), reports no usage, no finish reason and no model version, while the session-selected model,
the requested model and the runtime version are the same on both calls in their own fields. The seventh runs two
calls and, between them, dispatches a stray model-call event and a stray error through the session's own registered
handler, as a late runtime event would arrive: the second call reports nothing of it. The eighth drives a typed
call on a tool-free session through its correction loop (a rejected reply whose turn reports a model, usage and a
finish reason, then a corrected reply whose turn reports none) and asserts both turns ran on one session and the
accepted reply's metadata carries none of the rejected turn's facts.

The ninth shows a final call naming no model does not inherit an earlier call's. The tenth shows a nested agent's usage
neither adds tokens nor names the model. The eleventh is a table: the runtime's finish reason is passed through as a
`ChatFinishReason` (an unknown reason is kept, a content-filter flag wins, and a blank reason is not reported).

The same facts are measured on the real runtime by the opt-in live suite (T3): the provider, the model
that answered where the call-level evidence names one (and the requested and session-selected models, reported
separately and never substituted for it), the runtime's version, reported tokens, the finish reason, the duration and
the credit limit as applied, for a no-tools call through the high-level API. That live scenario has not been run
against this revision.
