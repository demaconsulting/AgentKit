## ChatClientProviderSession Unit Verification Design

This document describes the unit-level verification strategy for the `ChatClientProviderSession`
class.

### Verification Approach

`ChatClientProviderSession` is verified through unit tests that exercise it exactly as the session
engine does — obtain it from `ChatClientProviderSessionFactory`, take turns, read the occupancy,
release it — against a hand-written `IChatClient` that contacts nothing, records every request it was
handed, and answers from a script the test wrote.

**Every session under test is obtained from the factory, because that is the only way one exists.**
The constructor is internal and takes a pipeline only the factory builds, so a test that constructed
a session around a bare client would exercise an arrangement no application can have — one that
records no prompt size and invokes no tool. The recording client therefore sits at the bottom of the
factory's pipeline, which is where a provider sits, and what it observes is what a provider would.

The double is written by hand rather than substituted for two reasons. The streaming member returns
an asynchronous sequence a substitute would have to be taught to produce, and the request record is
the point of the double rather than an incidental capability: what this class sends is half of what
is under verification, and it is observable nowhere else. **Usage is scripted because it is the fact
under test.** A provider reports the input tokens it counted for the prompt it was sent, and this
class's account of the window comes from nowhere else, so the double reports figures the test chose —
including, deliberately, no figure at all, which the class refuses where usage is required (the factory's
default for a finite window) and otherwise records as not reported, never estimating around it.

Core's session types — `ProviderSessionSeed`, `ProviderTurn`, `TranscriptEntry` and `ContextUsage` —
are used as themselves rather than stubbed. They are the contract this class implements, and
substituting them would verify the substitute.

**What is out of automated scope, stated honestly.** Three things are not asserted here. A live run
against a real provider is not automated: no assertion here needs a network, credentials or a model's
non-determinism, and the tokenizer differences between providers are exactly what this class declines
to reason about. The clearing of the conversation on release is observable only through the refusal
that follows it, because the class publishes no view of what it holds; the tests assert the refusal,
that the session reports itself released, and that nothing further reaches the provider. And the
argument checks in the internal constructor are not exercised directly — an application reaches them
through the factory, which refuses the same arguments first, so they are a guard on an internal
contract rather than behavior an application can observe. The factory's own tests cover what an
application can trip.

Unit tests reside in `ChatClientProviderSessionTests.cs` — the conversation, the occupancy, the
transcript and the release — and `ChatClientProviderSessionCallTests.cs` — the per-call options, the
no-tools posture, usage required or optional, the absent window and the call metadata — with the recording client
in `RecordingChatClient.cs`, all within the `DemaConsulting.AgentKit.Agents.ChatClient.Tests` project.
The call tests assert at the client boundary: the recording client sits where the provider would, so
what it was handed is what a provider would have received, including whether any tool definition
reached it at all. The clock that times a call is replaced by one that advances a fixed step, so the
start and the duration are exact rather than approximate.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None; no provider is contacted and **no network access is used**
- **Mocking**: A hand-written recording `IChatClient`; no mocking framework
- **File system**: None
- **Isolation**: Each test constructs its own client, factory, seed and session; no state is shared

### Acceptance Criteria

A unit test run passes when every scenario below passes without error or exception beyond those
explicitly asserted. Any seeded message list in the wrong order, any turn that fails to resend the
accumulated conversation, any occupancy figure that is not the last prompt the provider was sent or
is not taken against the supplied window, any non-zero reading before a first turn, any turn accepted
with no usage reported when usage is required, which includes any finite window by default, any turn
refused for no usage when it is not required (no window, or an explicit opt-out), any refusal message that
does not name `requireUsage` and `windowTokens`, any refused turn that changes the session's conversation
or leaves the session usable, any send on a retired session that reaches the provider or does not name why,
any tool call recorded without its identifier, any answer recorded twice, any released session that
accepts a turn, any disposal that reaches the caller's client, any tool definition reaching the
provider from a session built with none, any option silently dropped or sent after being refused, any seed
outside a declared range that is sent or narrowed, any option or limit inferred from the name the client
reports, any
window reported for a session with none that a conversation could fill, or any call metadata that
invents a fact the provider did not reveal, fills the answering model from a request or an earlier call,
or reports a partial usage sum as a total constitutes a failure.

### Test Scenarios

#### AgentKitAgentsChatClient-ChatClientProviderSession-SeedsAMessageList: A Seed Becomes a Message List

**Tests**:

- `ChatClientProviderSession_Send_Seed_ProducesInstructionsHistoryAndToolsInOrder`
- `ChatClientProviderSession_Send_SeedWithoutInstructions_SendsNoSystemMessage`

Seeds a session with instructions, one tool, and a history holding every entry kind a rotation can
produce — a user message, an answer, and a tool call with its result — then takes a turn and asserts
the whole conversation the provider received, in order: the system message first, the history next,
and the new message last, with the seeded tool offered as a tool rather than as conversation. The
second scenario is the boundary: a seed carrying no instructions contributes no system message, and a
seed carrying no tools sends no tool list and no option values.

#### AgentKitAgentsChatClient-ChatClientProviderSession-SendsTheWholeConversationEachTurn: The Whole Conversation Again

**Test**: `ChatClientProviderSession_Send_SecondTurn_SendsTheWholeConversationAgain`

Takes two turns against a client answering each distinguishably, and asserts the second request
repeats the first message and the answer the provider gave to it before the new message. A session
that sent only the new message would pass every other scenario here and still present a stateless
provider with an isolated turn, so the accumulated conversation is asserted as a whole rather than by
its length.

#### AgentKitAgentsChatClient-ChatClientProviderSession-ReportsProviderUsage: The Occupancy Is the Last Prompt

**Tests**:

- `ChatClientProviderSession_CurrentUsage_AfterTurn_ReportsTheProvidersInputTokens`
- `ChatClientProviderSession_CurrentUsage_ProviderOverrunsTheWindow_ReportsTheOverrun`
- `ChatClientProviderSession_CurrentUsage_AfterAFailedTurn_RemainsTheLastCompletedTurns`
- `ChatClientProviderSessionFactory_CreateAsync_ToolUsingTurn_ReportsTheLastRequestsPromptNotTheSum`

Scripts input-token counts no estimate would arrive at, takes two turns, and asserts each reading is
the figure reported for that turn, taken against the supplied window and attributed wholly to the
conversation. The second scenario scripts a provider reporting more input than the window holds and
asserts the reading carries the overrun rather than being flattened to the window, because a session
reporting full tells its caller nothing about how far past the limit it went. The third takes one turn
that completes with 300 tokens and then one the provider fails, and asserts the occupancy is still 300: a
turn that did not complete is not part of the transcript, so it neither replaces the figure nor empties it.

The fourth is the scenario that distinguishes the figure this class reports from the one it must not.
A turn that calls a tool is two requests reporting two different prompt sizes, and the response the
tool-calling layer returns reports their sum; the scenario asserts the occupancy is the last
request's prompt and, explicitly, that it is not the sum. It is placed with the factory's tests
because the factory owns the placement that makes it true, and it is the scenario that fails when the
occupancy is read from the summed response.

#### AgentKitAgentsChatClient-ChatClientProviderSession-ZeroBeforeTheFirstTurn: Nothing Sent Means Nothing Occupied

**Tests**:

- `ChatClientProviderSession_CurrentUsage_BeforeFirstTurn_IsZero`
- `ChatClientProviderSessionFactory_CreateAsync_AfterAnEarlierSessionSpoke_TheReplacementOccupiesNothing`

Constructs a session from the seed a rotation produces — a consolidated record and a verbatim turn —
and reads the occupancy before any turn, asserting it is zero out of the supplied window and that the
provider was contacted not at all. The seed is deliberately non-empty: the reading is taken in the
state every replacement session is created in, which is the state a naive implementation would report
the seed's size for.

The second scenario takes the same reading after an earlier session over the same factory has already
spoken, which is the state a rotation actually produces. A session that inherited anything from its
predecessor would report the figure that provoked the rotation and rotate again
immediately; the scenario asserts the predecessor's figure and the replacement's zero together, so
the two cannot be confused.

#### AgentKitAgentsChatClient-ChatClientProviderSession-RefusesUnreportedUsage: A Required Usage Figure Is Enforced

**Tests**:

- `ChatClientProviderSession_Send_ProviderReportsNoUsageWhenRequired_Throws`
- `ChatClientProviderSession_Send_ProviderStopsReportingUsageWhenRequired_RefusesThatTurn`
- `ChatClientProviderSession_Send_LastRequestOfATurnOmitsUsageWhenRequired_RefusesAndRetires`
- `ChatClientProviderSession_Send_FiniteWindowAndNoUsage_ThrowsByDefaultNamingTheSettings`
- `ChatClientProviderSession_Send_NoWindowAndRequireUsageTrue_Refuses`
- `ChatClientProviderSession_Send_UsageRefusedAfterTheProviderAnswered_RetiresTheSession`
- `ChatClientProviderSession_Send_TurnCannotBeBuiltAfterTheProviderAnswered_RetiresTheSession`
Error path, over a factory built to require usage. The first scripts a client answering normally while
reporting no usage at all, and asserts the turn fails with an `InvalidOperationException` whose
message names the missing fact and the remedy. The message is asserted rather than only the exception
type, because a refusal an application cannot act on is no better than the guess this class declines
to make. The second scripts a provider that reports usage on its first turn and none on its second,
and asserts the first turn stands with its figure and the second is refused rather than inheriting the
first's — so a provider that stops reporting cannot freeze the occupancy below the rotation threshold, and
that the refused turn leaves the occupancy at the first turn's figure.
The third is the default: a factory built with a window and no `requireUsage` setting, over a client that
reports no usage, refuses the first turn with an `InvalidOperationException` whose message names
`requireUsage` and `windowTokens` and the window figure and says the session is retired, with nothing of the
refused turn in the conversation. The fourth is the explicit side: `requireUsage: true` with no window still
refuses. The fifth and sixth cover the retirement: after a usage refusal, and after a completed turn whose
tool-call arguments cannot be rendered into transcript entries, a further send throws an
`InvalidOperationException` that says the session is retired and names the cause, and the scripted client shows
it received no second request. The seventh is the end-to-end partial-usage case: a tool-calling turn whose
first request reports a prompt size and whose final request reports none is refused, the session retired,
and no third request made — the first request's smaller figure never stands in for the last request's.

#### AgentKitAgentsChatClient-ChatClientProviderSession-RecordsUnreportedUsageAsNotReported: Absent Usage Is Recorded, Not Guessed

**Tests**:

- `ChatClientProviderSession_Send_NoWindow_NoUsageReported_IsRecordedAsNotReportedByDefault`
- `ChatClientProviderSession_Send_WindowWithExplicitOptOut_NoUsageReported_IsRecordedAndNeverRotates`
- `ChatClientProviderSession_Send_ReportedUsage_IsRecordedOnTheMetadata`
- `ChatClientProviderSession_Send_PartialUsageAcrossCalls_ReportsNullNotASubtotal`
- `ChatClientProviderSession_Send_LastRequestOfATurnOmitsUsageNotRequired_RecordsNotReported`

The first scripts a provider answering with no usage figure to a factory with no window, and asserts the turn stands
with its answer, the metadata's usage is explicitly not reported with both counts null, and the occupancy stays at zero.
The second builds a factory with a window and `requireUsage: false` and asserts the same for the turn, and that a
`CompactingAgentSession` over it takes several turns and never rotates: the documented consequence of the opt-out, that
compaction cannot happen without usage. The third scripts a provider reporting both counts, then only the output count,
and asserts the first lands on the metadata whole while the second leaves the input count explicitly absent yet the
usage as a whole reported. The fourth scripts a tool-using turn of two requests that both report input tokens and only
the first output tokens, and asserts the input counter is the sum while the output counter is null rather than the first
request's subtotal. The fifth scripts the same tool-calling turn as the refusal scenario above over a session that does
not require usage, and asserts the turn stands with occupancy zero and its input usage not reported, not the first
request's figure.

#### AgentKitAgentsChatClient-ChatClientProviderSession-NoWindowMeansNoCompaction: No Window, No Rotation

**Test**: `ChatClientProviderSession_NoWindow_ReportsAWindowNothingCanFill`

Builds a factory with no window over a provider reporting a prompt of five million tokens and asserts
the factory and the session report no window, the session's window before and after a turn is the
largest representable, and the occupancy is still reported and is below that window — so a
`CompactingAgentSession` over it can never reach a rotation threshold.

#### AgentKitAgentsChatClient-ChatClientProviderSession-NoToolsSendsNoToolDefinitions: No Tools, No Declarations

**Tests**:

- `ChatClientProviderSession_Send_NoTools_NeverPlacesToolDefinitionsOnARequest`
- `ChatClientProviderSession_Send_WithTools_OffersThemAlongsideTheOptions`

The first asks the seeded session with no tools for a plain call and a call carrying several options,
and asserts neither request the provider received declared tools; the plain call carried no option values,
and the second carried options but no tool list, so other options cannot bring an empty tool
declaration with them. The second is the counterpart: a session with one tool offers it next to the
per-call options, so the guarantee cannot pass by dropping tools from every session.

#### AgentKitAgentsChatClient-ChatClientProviderSession-ForwardsPerCallOptions: Each Option Reaches the Provider

**Tests**:

- `ChatClientProviderSession_Send_Options_AreForwardedToTheProvider`
- `ChatClientProviderSession_Send_ResponseFormats_MapToChatResponseFormats`
- `ChatClientProviderSession_Send_SentOptions_ReportSelectionDefaultAndPerCallOverride`

The first asks for an output ceiling, a temperature and a seed larger than 32 bits and asserts each reached the
provider's chat options unchanged and that no response format was set. The second asks for a plain JSON response and a
JSON-schema response and asserts the first carried no schema, the second carried the schema, its name and description
and the strict flag under the `strict` key, and the turn's metadata reported the native structured-output mode. The
third uses a selection carrying an output ceiling of 256: a call with none inherits 256 on the wire and in the sent
options, and a call asking for 40 sends 40, so the per-call value wins over the selection's, while the requested options
report what the caller asked.

#### AgentKitAgentsChatClient-ChatClientProviderSession-RefusesUnsupportedOptionsBeforeSending: Refused Before Anything Is Sent

**Tests**:

- `ChatClientProviderSession_Send_UnsupportedOption_ThrowsBeforeAnyRequestAndChangesNothing`
- `ChatClientProviderSession_Send_MaxToolTurns_IsRefusedAndCannotBeDeclared`
- `ChatClientProviderSession_Send_InvalidOption_ThrowsBeforeAnyRequest`
- `ChatClientProviderSession_Send_ProfileSeedRange_ThrowsBeforeAnyRequestAndChangesNothing`

Error paths. The first declares a client that honors only a seed, asks for a temperature too, and
asserts a `ProviderOptionNotSupportedException` naming the temperature, that the client received no
request, that the declared capabilities say why, and — by taking a further turn — that the refused
message never joined the conversation. The second asks for a tool-turn ceiling, which this adapter has
no way to apply, and asserts it is refused with nothing sent, and that a profile declaring it is refused
where the factory is built. The third asks for an output ceiling of zero and asserts an
`ArgumentOutOfRangeException` with nothing sent. The fourth is a theory over seeds beyond a profile's 32-bit
range, over a client that reports itself as `ollama` and a profile declaring the range explicitly: each is
refused with an `ArgumentOutOfRangeException` naming the seed and nothing sent, the refused message never joins
the conversation, and the range's two bounds are accepted and reach the client unchanged.

#### AgentKitAgentsChatClient-ChatClientProviderSession-ReportsCallMetadata: The Call Describes Itself

**Tests**:

- `ChatClientProviderSession_Send_RequestedOrDefaultModelWithoutReportedId_LeavesModelIdNull`
- `ChatClientProviderSession_Send_CallNMetadataContainsOnlyFactsFromCallN_IncludingWhenCallNReportsNothing`
- `ChatClientProviderSession_Send_NothingNamesTheModel_ModelIdIsNotReported`
- `ChatClientProviderSession_Send_GenuineRevisionKey_IsReportedAsModelVersion`
- `ChatClientProviderSession_Send_CatalogObservationKey_PopulatesTheCatalogObservationOnly`
- `ChatClientProviderSession_Send_FinishReason_IsPassedThrough`
- `ChatClientProviderSession_Send_StartAndDuration_ComeFromTheClock`
- `ChatClientProviderSession_Send_SentOptions_ReportSelectionDefaultAndPerCallOverride`

The first scripts a client publishing a provider and a default model, with and without a selection, and asserts the
model that answered is the response's when it names one and not reported when it does not — neither the selection's
model nor the client's default is substituted — while the selection's model is reported separately as requested. The
second is the invariant that call N's metadata contains only facts from call N, including when call N reports
nothing. Over a tool-free session a call reporting a model, finish reason, revision, catalog observation and both
token counts is followed by a call reporting none of them, and the second call's metadata carries none: model, finish
reason, revision and catalog observation are null, usage is not reported, and the occupancy is zero rather than the
first call's; a third call reporting everything again is described by its own facts. No request carried a tool
definition or the capture to the provider. Over a session with a tool, a turn whose first request reports everything
and whose final request reports nothing is described as reporting nothing, and the next turn is described by its own
request alone. The
third is the boundary: a client that names nothing yields the provider "unknown" and unreported model, version,
catalog observation and session-selected model rather than an invented one. The fourth scripts a response carrying the
documented version key and asserts it is reported as the model version and no catalog observation appears. The fifth
scripts a response carrying a catalog observation and asserts only the catalog observation is populated, never the
version. The sixth is a theory over finish reasons — absent, stop, length, content filter, tool calls and one the
chat abstraction has no name for — asserting each is reported as the provider gave it. The seventh replaces the
clock with one advancing 250 milliseconds per read and asserts the start and the duration are exactly the clock's.
The eighth, shared with the options scenario above, asserts the metadata reports the options requested and the options
sent, including the selection's ceiling when the call set none.

#### AgentKitAgentsChatClient-ChatClientProviderSession-RecordsToolTraffic: Paired Entries, Answer Recorded Once

**Tests**:

- `ChatClientProviderSession_Send_ToolCallAndResult_AreRecordedAsAPairCarryingTheCallId`
- `ChatClientProviderSession_Send_AnswerAlongsideAToolCall_IsNotRecordedTwice`
- `ChatClientProviderSession_Send_ToolCallWithoutArguments_RecordsTheBareCall`

Scripts a provider answering as a function-invocation loop does — a call, its result, then the answer
— and asserts the entries the turn produced: the call and the result paired under the provider's own
identifier, the call rendered by name and arguments, and the answer closing the turn. Each is
scripted with its result beside it, because that is the only shape a turn can have once the factory
has installed function invocation: a call left unanswered is one the tool-invoking layer would go
back to the provider about, and no turn this session sees ever ends holding one.

The second scenario is the one that pins the rule. The provider puts its answer on the same message as
the call it is making, **and a tool result arrives after that message**, so the answer is not the
final entry the mapping produces. An implementation that recorded the message's text there would
produce two assistant entries carrying the same answer, which is what the scenario asserts against.
Scripting the call message last instead would pass either way, because `ProviderTurn` declines to
append an answer already standing as the final entry — so the scenario is arranged precisely to
distinguish them. The third is the boundary: a call taking no arguments is recorded as the bare call.

A tool that is actually *run*, rather than one whose result is scripted, is exercised in
`ChatClientProviderSessionFactory_CreateAsync_SeededTool_IsInvokedAndItsResultReachesTheTranscript`;
see *ChatClientProviderSessionFactory Unit Verification Design*. The placement that makes it run is
the factory's, so that is where it is proven.

#### AgentKitAgentsChatClient-ChatClientProviderSession-ReleasesWithoutDisposingTheClient: Release Ends the Session

**Tests**:

- `ChatClientProviderSession_Dispose_MarksReleasedAndRejectsLaterTurns`
- `ChatClientProviderSession_Dispose_DoesNotDisposeTheSuppliedClient`
- `ChatClientProviderSession_Dispose_Twice_IsPermitted`

Releases a session that has taken a turn and asserts it reports itself released, refuses a further
turn with `ObjectDisposedException`, and sends nothing more. The second scenario counts disposals on
the client and asserts none: it then creates a replacement from the same factory and takes a turn on
it, which is what a rotation does and what a session that disposed the client would have made
impossible. The third asserts repeated release is permitted, because a rotation and a disposal may
both reach the same session.

#### AgentKitAgentsChatClient-ChatClientProviderSession-RejectsInvalidArguments: Bad Arguments Are Refused

**Tests**:

- `ChatClientProviderSession_Send_NullMessage_Throws`
- `ChatClientProviderSession_Send_Canceled_ThrowsAndSendsNothing`
- `ChatClientProviderSession_Send_ProviderFails_LeavesNoGhostMessage`

Error paths. A missing message is refused where the application wrote it. The cancellation scenario
asserts not only the `OperationCanceledException` but that the client received no request at all, so
a canceled turn costs no call and leaves no message the provider saw but the transcript does not
record. A provider that fails the request leaves the session usable and the failed message out of the
conversation: the next turn succeeds and the provider never sees the lost message.

The arguments a session is *constructed* from are refused by the factory rather than here, and are
covered in *ChatClientProviderSessionFactory Unit Verification Design*. An application supplies a
client and a window there and reaches this constructor through nothing else, so a scenario asserting
the same refusals twice would describe a path no application can take.

#### AgentKitAgentsChatClient-ChatClientProviderSession-SeedsNoToolRoleMessage: No Tool-Role Message Is Seeded

**Tests**:

- `ChatClientProviderSession_Send_SeededToolResult_UsesNoToolRoleMessage`
- `ChatClientProviderSession_Send_Seed_ProducesInstructionsHistoryAndToolsInOrder`

The first asserts the absence of the role rather than the text of what replaced it, because the
absence is the property that matters: any message sent under the tool role without a call identifier
is one a provider may discard. It also asserts the result text still reaches the provider, so a
rendering that satisfied the prohibition by dropping the material would fail. The second pins the
exact rendered sequence, so a change to the label is a deliberate act rather than an accident.

The scenario needs its own test because the defect it guards against is invisible from inside this
library: the adapter builds a well-formed message list, the fake client records it faithfully, and
every other assertion passes. The material is lost at the provider's wire mapping, on a family none
of these tests exercise directly, and the model answers anyway from a conversation in which it called
a tool and was never told the answer.
