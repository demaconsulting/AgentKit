## ChatClientProviderSessionFactory Unit Verification Design

This document describes the unit-level verification strategy for the
`ChatClientProviderSessionFactory` class.

### Verification Approach

`ChatClientProviderSessionFactory` is verified through unit tests that ask it for sessions and then
prove, from the outside, what each session carries: the client and the window the factory holds, and
the pipeline the factory built around that client. None of it is asserted by reaching inside the
created session. The window is read back from the occupancy the session reports, the client is
established by taking a turn and finding the request on the factory's own recording client, and the
pipeline is established by what a turn *does* — a seeded tool actually runs, and the occupancy a
tool-using turn reports is the last request's prompt rather than the total the turn was billed for.

**The pipeline scenarios are the ones that matter, and they are arranged as the defect was.** A turn
that calls a tool is two requests reporting two different prompt sizes; the response the tool-calling
layer returns reports their sum. The occupancy scenario asserts the session reports the last prompt
and, explicitly, that it does not report the sum, so it fails against an implementation reading
`ChatResponse.Usage`. The isolation scenario takes a reading on a replacement created after an
earlier session over the same factory has spoken, so it fails against a factory that built one
pipeline and shared it.

The same hand-written recording `IChatClient` the session tests use stands in for a provider; it
contacts nothing and answers from a script. The tool-calling layer the factory installs is used as
itself rather than simulated: whether it invokes a tool and how it reports usage are exactly what the
placement around it assumes, and a stand-in would verify the stand-in. Core's `ProviderSessionSeed`
is used as itself, because passing the seed through is the behavior under test.

**What is out of automated scope, stated honestly.** The contract's concurrency promise — that an
application may create sessions from one factory on more than one thread — is not proven by a race
test. It rests on the factory holding nothing mutable: creating a session reads the client reference
and the window and builds a pipeline of the session's own, which is a property of the code a reviewer
can see and a race test could only fail to disprove. The isolation scenario proves the half of it
that is deterministic — that two sessions do not share a reading — without claiming to prove the
rest.

Unit tests reside in `ChatClientProviderSessionFactoryTests.cs` — plus the capability and completion
scenarios in `ChatClientProviderSessionCallTests.cs` — with the recording client in
`RecordingChatClient.cs`, all within the `DemaConsulting.AgentKit.Agents.ChatClient.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None; no provider is contacted and **no network access is used**
- **Mocking**: A hand-written recording `IChatClient`; no mocking framework
- **Isolation**: Each test constructs its own client, factory and seeds; no state is shared

### Acceptance Criteria

A unit test run passes when every scenario below passes without error or exception beyond those
explicitly asserted. Any created session reporting a window other than the factory's, any turn that
reaches a client other than the factory's, any seed that fails to reach the session it was given for,
any two creations yielding the same session, any seeded tool that is declared but not invoked, any
occupancy that is a total across a turn's requests rather than its last prompt, any replacement
reporting a figure its predecessor left behind, any turn reaching the provider without the selected
model or effort, or any invalid argument, any selection the client cannot apply, or any selection
whose window differs from a stated window, accepted rather than refused, any factory without a window
refused, or any declared capability profile other than the one the host gave (or none), any option or limit
inferred from the name the client reports, any session whose profile is not the factory's own instance, any
profile declaring a tool-turn ceiling accepted, any usage requirement that does not default from the window or
cannot be overridden either way, or any seed outside a declared range that reaches a session or the wire
constitutes a failure.

### Test Scenarios

#### AgentKitAgentsChatClient-ChatClientProviderSessionFactory-CreatesSessionsCarryingItsClientAndWindow: Both Facts

**Tests**:

- `ChatClientProviderSessionFactory_CreateAsync_CreatesSessionCarryingItsClientAndWindow`
- `ChatClientProviderSessionFactory_CreateAsync_EachCall_ReturnsADistinctSessionOverTheSameClient`

Creates a session from a factory configured with a window distinct from any default, takes a turn on
it, and asserts the occupancy is reported against that window and the turn arrived at the factory's
client. The second scenario creates two sessions, takes a turn on each, and asserts they are separate
sessions holding separate conversations carried on the one client — which is exactly what a rotation
asks for and what a factory returning a cached session would break.

#### AgentKitAgentsChatClient-ChatClientProviderSessionFactory-OwnsTheSessionPipeline: Both Placements, Built Once

**Tests**:

- `ChatClientProviderSessionFactory_CreateAsync_SeededTool_IsInvokedAndItsResultReachesTheTranscript`
- `ChatClientProviderSessionFactory_CreateAsync_ToolUsingTurn_ReportsTheLastRequestsPromptNotTheSum`
- `ChatClientProviderSessionFactory_CreateAsync_AfterAnEarlierSessionSpoke_TheReplacementOccupiesNothing`
- `ChatClientProviderSessionFactory_CreateAsync_TwoSessionsOverTheSharedPipeline_EachReportsItsOwnTurns`

The first scenario seeds a tool that records being run and scripts a provider that calls it and then
answers. It asserts the tool ran once, that a further request carried the result back to the
provider, and that the call and its result are both in the transcript beside the answer. A factory
that declared the tools and installed no loop would leave the model's call unanswered, and nothing
about the seeding alone would notice.

The second scenario is the one that fails against the defect. The two requests report 100 and 150,
and the response the loop returns reports 250. It asserts two requests were made, that the occupancy
is 150, and — explicitly — that it is not 250, so the reading an implementation taking
`ChatResponse.Usage` would produce is named rather than merely absent.

The third scenario proves the occupancy belongs to the session rather than to anything the sessions share.
A first session takes a turn reporting a figure, is released, and a replacement is created from the same
factory as a rotation would; the scenario asserts the predecessor's figure and then the
replacement's zero. A figure held anywhere shared would hand the replacement the figure that provoked the
rotation, so the engine would rotate a session that had sent nothing, again and again. The fourth takes
two sessions from one factory, which share one pipeline, has each take a turn reporting a different
figure, and asserts each reports only its own turn's usage on its metadata and its occupancy.

#### AgentKitAgentsChatClient-ChatClientProviderSessionFactory-SeedsTheCreatedSession: The Seed Reaches the Session

**Test**: `ChatClientProviderSessionFactory_CreateAsync_PassesTheSeedToTheSession`

Creates a session from the seed a rotation produces — instructions and a consolidated record — takes a
turn, and asserts the provider received the instructions and the record before the new message. A
factory that dropped the seed would produce a replacement that started the conversation over, which no
other scenario here would notice.

#### AgentKitAgentsChatClient-ChatClientProviderSessionFactory-RejectsInvalidArguments: Bad Configuration Is Refused

**Tests**:

- `ChatClientProviderSessionFactory_Constructor_NullClient_Throws`
- `ChatClientProviderSessionFactory_Constructor_NonPositiveWindow_Throws`
- `ChatClientProviderSessionFactory_CreateAsync_NullSeed_Throws`
- `ChatClientProviderSessionFactory_CreateAsync_Canceled_Throws`

Error paths and boundary values. A missing client and a window that is given as zero or a negative
are refused where the application configured its provider — which is the only place either can be
supplied, because the session's own constructor is internal; a missing seed is refused rather than
turned into a session starting from nothing; and a canceled creation yields no session, so a canceled
rotation leaves nothing unowned. A window that is simply not given is not among them; it is the next
scenario.

#### AgentKitAgentsChatClient-ChatClientProviderSessionFactory-AcceptsNoWindow: No Window Is a Valid Configuration

**Test**: `ChatClientProviderSessionFactory_Constructor_NoWindow_IsAcceptedAndSessionsHaveNone`

Builds a factory with no window, and a second one with no window beside a selection that carries one
over a client that applies it, and asserts both are accepted and report no window. A session created
from the first reports no window and a reading against the largest representable one, so it never
reaches a rotation threshold. The same scenario asserts a window of zero is still refused when given,
so making the window optional did not make the validation optional.

#### AgentKitAgentsChatClient-ChatClientProviderSessionFactory-DeclaresSupportedOptions: The Host's Declaration Is Visible

**Tests**:

- `ChatClientProviderSessionFactory_Capabilities_ExplicitProfileIsPassedThrough_AndUnknownDeclaresNone`
- `ChatClientProviderSessionFactory_Capabilities_NoProfile_DeclaresNothingEvenForAClientReportingOllama`
- `ChatClientProviderSessionFactory_CreateAsync_PassesTheSameProfileInstanceToEverySession`
- `ChatClientProviderSession_Send_MaxToolTurns_IsRefusedAndCannotBeDeclared`
- `ChatClientProviderSessionFactory_CompleteAsync_IsToolFreeEndToEnd`

The first builds factories over clients publishing the provider names "acme" and `ollama` and asserts the
profile the host supplied is returned as the very same instance, that a factory given no profile declares no
option whatever the client's name, and that a client publishing nothing is named "unknown". The second is a
theory over provider names, `ollama` in several letter cases among them: with no profile the declaration is
empty, carries the unlimited seed range, refuses a seed through `Prepare` with
`ProviderOptionNotSupportedException` and leaves plain text alone, by the factory's `Capabilities` alone,
before any session exists. The third creates two sessions and asserts the factory and both sessions hold
the same profile instance. The fourth builds a factory with a profile declaring the tool-turn ceiling and
asserts the constructor refuses it. The fifth runs the tool-free completion API over a factory with a
profile declaring every option and no window and asserts no tool reached the client, the instructions
traveled as the system message while the input traveled only as the user message, and the metadata
carried the usage and the sent options. The first, fifth and, for the session-side refusal, the fourth are
in `ChatClientProviderSessionCallTests.cs`, beside the session behavior they declare.

#### AgentKitAgentsChatClient-ChatClientProviderSessionFactory-RequiresUsageForAWindowedSession: Usage Defaults From the Window

**Tests**:

- `ChatClientProviderSessionFactory_Constructor_RequireUsage_DefaultsFromTheWindow`
- `ChatClientProviderSession_Send_FiniteWindowAndNoUsage_ThrowsByDefaultNamingTheSettings`

Behavioral, over a client that answers without reporting usage. A factory built with a window and no
`requireUsage` setting yields sessions that refuse the first turn with `InvalidOperationException`; one built
with no window yields sessions that accept the same answer with usage recorded as not reported. An explicit
`false` accepts with a window, and an explicit `true` refuses with none, so the setting overrides the
default either way. The second scenario, which shares the test file of the session, shows the refusal naming
`requireUsage` and `windowTokens`.

#### AgentKitAgentsChatClient-ChatClientProviderSessionFactory-PromotesToolReturnedImages: A Returned Image Is Seen

**Test**: `ChatClientProviderSessionFactory_CreateAsync_ToolReturningAnImage_PromotesItOntoAUserMessage`

Takes a turn whose tool returns image content, and asserts the follow-up request carries that image on
a user message rather than only in the tool result. The scenario is worth its own test because the
defect it guards against is silent: a provider that cannot carry an image on its tool-result channel
drops it at the wire and answers anyway, so every other assertion here — the tool ran, the result
reached the transcript, the answer came back — holds just as well when the model never saw the image.

#### AgentKitAgentsChatClient-ChatClientProviderSessionFactory-AppliesASelection: Turns Carry the Selection

**Test**: `ChatClientProviderSessionFactory_CreateAsync_WithSelection_TurnsCarryTheSelection`

A factory constructed with a stated window and a selection with a low effort creates a session that
takes a turn. The request reaching the recording client carries the model identifier and
`ReasoningEffort.Low`, and the session still reports its occupancy against the stated window rather
than any figure from the selection.

**Test**: `ChatClientProviderSessionFactory_Constructor_SelectionWithATier_Throws`

Error path: a selection carrying a context tier is refused with `ArgumentException` at construction,
where the application configured its provider, rather than dropped on every request.

**Test**: `ChatClientProviderSessionFactory_Constructor_SelectionWindowDiffersFromWindowTokens_Throws`

Error path and its counterpart: a selection carrying an 8,192-token window, over a client reporting
that it applies 8,192 tokens, is refused with `ArgumentException` naming `selection` when the stated
window is 4,096, the message naming both figures; with a stated window of 8,192 the same selection
is accepted and the factory reports that window.
