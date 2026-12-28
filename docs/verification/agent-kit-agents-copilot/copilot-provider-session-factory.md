## CopilotProviderSessionFactory Unit Verification Design

This document describes the unit-level verification strategy for the `CopilotProviderSessionFactory`
class.

### Verification Approach

`CopilotProviderSessionFactory` decides everything about a Copilot session at the moment it is
created, because that is the only moment Copilot accepts configuration — the confinement, the model,
the working directory, the raised runtime compaction threshold, the registered event handler and the
instructions the session is governed by. All of it is therefore verified by asserting on the session
options the factory produced, the SDK's own options object, which is a plain constructable object
requiring no client and no credential.

**The seeded conversation record is asserted separately, because it is not part of those options.**
It is composed by `ComposeHistoryPreamble` for the session's first message to carry, so the tests
assert on what that composes and, on the same options, that the system message holds the
application's instructions and nothing else. Asserting both halves in one test is
deliberate: the property under test is *where the record is charged*, and a test that only looked at
the record would pass against an implementation that also left a copy in the system message.

The assertions are made through `BuildProviderSessionConfig`, an internal seam exposed for exactly
this reason — the same reason `CopilotAgentFactory`'s option builders are exposed — and through
`ComposeHistoryPreamble`, internal for the same purpose. The ownership and lifecycle behavior is
verified instead through `CreateAsync` over a scripted channel opener that records every
configuration it was handed and every channel it opened, and counts releases.

**The record is asserted as an exact string, not by substring.** A rendering that reordered
the entries, dropped a label or lost a tool identifier would still contain every word a substring
check looked for. Composing the expected text from Core's own transcript-line rendering is what makes
the assertion say "this exact record, in this exact order" — and it is why Core's renderer is reused
rather than a second one written. The opening and closing lines are fixed text, so the expected
string includes them exactly as written.

**The ownership window is exercised, not argued.** The scripted opener deliberately does *not*
observe the cancellation token: a real create request can complete and return a session at the moment
the caller's token is canceled, and that is the one window in which a session exists that nothing yet
owns. Modeling the opener as refusing instead would make the window unreachable, and the guard
untestable.

**What is out of automated scope, stated honestly.** No live session is created by these tests, so
nothing here proves the runtime accepts the options or applies the allow-list; the opt-in live Copilot
suite shows both on the real runtime, including a compacting session rotating on the runtime's own
usage, and is supplementary evidence outside the trace matrix described in *AgentKitAgentsCopilot
System Verification Design*. How the runtime treats the infinite-session configuration is not left
open, however: it was settled by manual measurement and is
recorded in *AgentKitAgentsCopilot System Verification Design*, which reports that the enablement flag
is ignored and the background-compaction threshold is honored. That is why the scenario below asserts
the threshold rather than the flag. What is proven here is that the configuration this factory hands
to the runtime is the one the design says it should be, on every session a rotation creates, and that
no part of a seeded record reaches it. Whether a model reading a record delivered as one conversation
message weights it as it would weight the turns it replaces is unverifiable offline, and is stated as
such rather than implied.

Unit tests reside in `CopilotProviderSessionFactoryTests.cs`, with the scripted runtime in
`FakeCopilotTurnChannel.cs`, both within the `DemaConsulting.AgentKit.Agents.Copilot.Tests` project. The
completion scenarios that prove a refused call creates no session reside in `CopilotProviderSessionCallTests.cs`
in the same project, over the same scripted runtime.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None. No Copilot runtime is started, **no credential is used**, and no network
  access is made
- **Mocking**: A hand-written scripted channel opener; no mocking framework
- **File system**: None
- **Isolation**: Each test constructs its own tools, seed, runtime and factory; no state is shared

### Acceptance Criteria

A unit test run passes when every scenario below passes without error or exception beyond those
explicitly asserted. Any allow-list that diverges from the seeded tools or carries an unqualified
entry, any session built with a channel of runtime-injected capability open, any session built without
the default-safe permission handler, any session built with the runtime's own compaction left at the
runtime's default threshold, any working directory not carried — or invented when the host named
none — any part of a seeded record appearing in a session's system message,
any seeded record rendered in the wrong order or with an entry lost, any record composed for an
empty history, any session created without the event handler registered, any session opened for a
creation that was already canceled, any opened session left unreleased when the creation failed,
any session created without a selection's model, effort or tier, any window not capped at the
selection's ceiling, any session created without the runtime's version, the tool-turn verdict, the requested
model or the clock the factory was given, any model named twice, ceiling stated twice or selection carrying an output
limit that is accepted, any declaration wider than what its sessions honor, any unsupported option, a per-call credit
ceiling among them, that creates a session or sends anything, any session-creation credit ceiling that is not carried
once on the creation request or is accepted below 30, or any failure to open a session reaching the caller as the SDK's own
exception or carrying a token anywhere in its chain constitutes a failure.

### Test Scenarios

#### AgentKitAgentsCopilot-CopilotProviderSessionFactory-DerivesAllowListFromSeededTools: The Session Path

**Tests**:

- `CopilotProviderSessionFactory_BuildSessionConfig_AvailableToolsDerivedFromSeededTools`
- `CopilotProviderSessionFactory_BuildSessionConfig_SuppressesSkillsAndCustomInstructions`

The safety-critical assertion, repeated on the session path. Builds the options a rotation produces
and asserts the allow-list is exactly the names of the published tools, each qualified as a custom
tool, in the same order, and that the runtime's skills and custom instructions are withheld. The
remaining channels of runtime-injected capability are withheld by the same confinement block on every
path and are asserted in *CopilotAgentFactory Unit Verification Design*. It is asserted here as well
as on the agent path because the session path is reached by a different entry point and takes no
host-supplied handler: a session that was confined only by inheriting the agent path's code, with no
test saying so, would be confined by accident.

#### AgentKitAgentsCopilot-CopilotProviderSessionFactory-DefaultSafePermissions: Default-Safe on Every Rotation

**Tests**:

- `CopilotProviderSessionFactory_BuildSessionConfig_InstallsTheDefaultSafePermissionHandler`
- `AgentKitAgentsCopilot_Session_BuiltInToolRequest_IsRejectedOnTheSessionPath`

Invokes the handler the configuration carries with a request naming a seeded tool and with a built-in
request, and asserts the first is approved and the second rejected. There is no host present to
adjudicate a prompt on a session the engine drives, so the default must be safe without asking. The
second is the same assertion made at the system level, and is described in *AgentKitAgentsCopilot
System Verification Design*.

#### AgentKitAgentsCopilot-CopilotProviderSessionFactory-HoldsRuntimeCompactionClearOfRotation: A Quarter-Window Margin

**Tests**:

- `CopilotProviderSessionFactory_BuildSessionConfig_HoldsTheRuntimesOwnCompactionClearOfRotation`
- `AgentKitAgentsCopilot_Session_RuntimeCompactionIsHeldClearOfRotationOnEverySessionItBuilds`

Asserts the configuration carries the infinite-session setting deliberately, with a
background-compaction threshold above 0.90 rather than the runtime's default of 0.80 — where AgentKit
rotates at 0.70, a tenth of the window below it. The threshold is what is asserted because it is what
the runtime honors; the enablement flag is asserted alongside it only because the configuration still
states the intent. The corresponding assertion that *every* session of a rotating conversation carries
this configuration is at the system level.

#### AgentKitAgentsCopilot-CopilotProviderSessionFactory-RendersTheSeededHistoryAsALabeledRecord: The Record, Exactly

**Tests**:

- `CopilotProviderSessionFactory_Seed_CarriesHistoryOnTheFirstMessageNotTheSystemMessage`
- `CopilotProviderSessionFactory_BuildSessionConfig_SeedWithoutHistory_CarriesInstructionsOnly`
- `CopilotProviderSessionFactory_BuildSessionConfig_BareSeed_CarriesNoSystemMessageContent`
- `CopilotProviderSessionFactory_Preamble_HistoryWithoutInstructions_CarriesTheRecord`
- `CopilotProviderSessionFactory_Preamble_SeededToolResult_IsRenderedAsALabeledRecord`

The first seeds from the shape a rotation actually produces — a consolidated record, a user message
and an answer — and asserts the **entire** composed preamble as one exact string: the fixed opening
line, each entry rendered to its transcript line in order, and the fixed closing line. It also
asserts the configuration's system-message content is **equal to** the application's instructions —
not that it contains them — so no copy of the record is left behind in the channel the engine charges as
overhead. Equality is what makes that half meaningful: a containment check would pass against an
implementation that appended the record after the instructions, which is precisely the design this
one replaced.

The next three are the boundaries. A seed with no history composes no record at all, so the first
message of such a session is sent exactly as the caller wrote it and no record claims a conversation
that never happened. A seed with neither instructions nor history carries no system-message content at
all. A
seed with history but no instructions still composes the record — an application that configures no
instructions still rotates, and a rotation that dropped the history there would silently restart the
conversation — while its configuration carries no system-message content, which is the same
assertion from the other side.

The last is the scenario the rendering was chosen for. It seeds a tool call and its result and
asserts both survive as labeled lines carrying their shared identifier. The defect it guards against
is the one that shipped to review on the stateless path: a seeded tool result rendered under a role a
provider's wire mapping discards without an error. Here the shape is unrepresentable — a labeled line
inside one message cannot be dropped without dropping the message — but asserting the material is
present and paired is what proves the rendering did not solve the problem by dropping it.

#### AgentKitAgentsCopilot-CopilotProviderSessionFactory-CreatesSeededSessions: The Observer, Before the Session

**Tests**:

- `CopilotProviderSessionFactory_CreateAsync_RegistersTheObserverBeforeCreation`
- `CopilotProviderSessionFactory_BuildSessionConfig_ModelIsCarriedOrLeftToTheRuntime`

The first asserts a handler is present on the configuration the runtime was asked to create a session
from, **and** that a first turn's usage reading reaches the session. Asserting the handler alone
would pass for a registration made after creation, which is precisely the arrangement that loses the
first turn's events; asserting the reading is what makes the ordering observable.

The second asserts a named model is carried and that naming none leaves the session's model at
whatever freshly constructed session options carry — which is what makes the parameter purely
additive.

#### AgentKitAgentsCopilot-CopilotProviderSessionFactory-CarriesWorkingDirectory: The Host's Directory, Every Session

**Test**: `CopilotProviderSessionFactory_BuildSessionConfig_WorkingDirectory_IsCarried`

Creates a session through a factory given a working directory and asserts the options the scripted
runtime was handed carry exactly that directory; then builds options with none named and asserts the
working directory is left unset, so the runtime chooses. The directory is given once, when the host
builds the factory, and must reach every session a rotation creates afterwards: a replacement that
lost it would run the application's tools against a different directory from the session it
replaced, with nothing in the conversation to say so.

#### AgentKitAgentsCopilot-CopilotProviderSessionFactory-LeavesNothingUnowned: Nothing Opened Is Orphaned

**Tests**:

- `CopilotProviderSessionFactory_Constructor_NullRuntime_Throws`
- `CopilotProviderSessionFactory_Constructor_NullOpener_Throws`
- `CopilotProviderSessionFactory_CreateAsync_NullSeed_Throws`
- `CopilotProviderSessionFactory_CreateAsync_Canceled_OpensNothing`
- `CopilotProviderSessionFactory_CreateAsync_CanceledWhileOpening_ReleasesTheOpenedSession`

Error paths. A missing runtime or opener is refused where the application composed its provider; a
missing seed is refused where the rotation asked. The cancellation scenarios assert the two states
apart: a creation canceled before the request opens **nothing**, so a canceled rotation costs no
session on the runtime; a cancellation that arrives while the request is in flight leaves a session
the runtime holds, and the test asserts that session is released exactly once rather than orphaned.
The second is the scenario the guard exists for and is the reason the scripted opener does not refuse
a canceled token itself.

#### AgentKitAgentsCopilot-CopilotProviderSessionFactory-AppliesASelection: The Selection and Its Ceiling

**Test**: `CopilotProviderSessionFactory_CreateAsync_Selection_ConfiguresTheSessionAndCapsTheWindow`

The scripted runtime reports a 9,000-token limit, and the selection chose the effort `medium`, the
`default` tier and a 4,000-token window. The session is created with the model, the effort and the
tier, and after a turn it accounts against 4,000 — the selection's window, which lowers the runtime's
figure as a ceiling.

#### AgentKitAgentsCopilot-CopilotProviderSessionFactory-CarriesTheCallFactsIntoEachSession: What a Call Reports

**Tests**:

- `CopilotProviderSessionFactory_InternalConstructor_CarriesTheVersionAndTheGateIntoTheSession`
- `CopilotProviderSessionFactory_CreateAsync_NamesNoModelTheRuntimeDidNotReportAndCarriesTheClock`

The first builds a factory stating a runtime version and a verified tool-turn gate, creates a session
and asserts the call's metadata reports that version and the session declares the tool-turn option.
The second scripts turns that name no model and asserts the metadata reports none, whether the host
named a model or a selection did, because the requested model is not a fact about the call, and that a
fixed clock handed to the factory is the one that stamps the
call's start. The facts reach the session through `CreateAsync` for a session seeded with no tools
exactly as for any other, which is how a tool-free call reports them; the no-tools posture itself
is verified in *CopilotAgentFactory Unit Verification Design* and the call options in *CopilotProviderSession
Unit Verification Design*.

#### AgentKitAgentsCopilot-CopilotProviderSessionFactory-DeclaresCapabilitiesBeforeCreatingASession: Refused With No Session

**Test**: `CopilotProviderSessionFactory_Capabilities_FollowTheRuntimeVersionGate`

Builds factories through the internal constructor with the tool-turn verdict false and true, and through the verdict
`CopilotCli.HonorsMaxToolTurns` gives for a version below the minimum, a version at the minimum, an empty version and a
version that does not parse. Asserts the declaration names provider `copilot`, never declares the AI-credit ceiling,
declares the tool-turn limit only where the verdict is true — so an empty or unreadable version
declares none — and equals what a session built with the same verdict declares. Reading it creates no channel and
opens no session.

**Test**: `ProviderCompletion_CompleteAsync_OnCopilot_UnsupportedOption_CreatesNoSessionAndSendsNothing`

A theory over every option Copilot cannot carry per call — maximum output tokens, temperature, seed, JSON response and JSON
schema response, the AI-credit ceiling, and the tool-turn limit on a runtime whose version is not verified. Calls `CompleteAsync` over the
factory and asserts `ProviderOptionNotSupportedException` naming the option, and over the scripted runtime that no
session configuration was recorded (no create request), no channel was opened and nothing was prompted. This is the
"no session created, nothing sent" evidence; the session-level refusals stay as defense in depth, as described in
*CopilotProviderSession Unit Verification Design*.

**Test**: `ProviderCompletion_CompleteAsync_OnCopilot_SeveralUnsupportedOptions_AreAllNamedAndCreateNoSession`

A call asking for a temperature and a seed together is refused with `ProviderOptionNotSupportedException` naming both,
and the scripted runtime records no session configuration and no channel.

**Test**: `ProviderCompletion_CompleteAsync_OnCopilot_PerCallMaxAiCredits_IsRefusedBeforeAnySessionExists`

A theory over a per-call ceiling below the minimum (29.9) and one above it (90), each on a factory that carries a
session ceiling of 45. Calls `CompleteAsync` and asserts `ProviderOptionNotSupportedException` naming only the
AI-credit ceiling and provider `copilot`, with no session configuration recorded, no channel opened and nothing
prompted: the ceiling is the session's, so a call is refused for asking for one whatever its value.

**Test**: `ProviderCompletion_CompleteAsync_OnCopilot_SupportedOptions_CreateExactlyOneSession`

The positive control: the tool-turn limit on a verified runtime, and no option on an unverified one, each run through
`CompleteAsync` on a factory carrying a session ceiling at the minimum, and each create exactly one session, send one
prompt and release the session, so the preflight refuses only what is unsupported.

**Test**: `ProviderCompletion_CompleteAsyncOfT_OnCopilot_NativeRequired_CreatesNoSession`

A typed call that insists on native structured output, which Copilot does not declare, is refused before any session
exists: no configuration recorded, no channel opened, nothing prompted.

#### AgentKitAgentsCopilot-CopilotProviderSessionFactory-AppliesTheCreditCeilingAtCreation: The Ceiling Rides the Creation Request Once

**Test**: `CopilotProviderSessionFactory_CreateAsync_MaxAiCredits_IsAppliedOnceInTheCreationOptions`

A factory given a ceiling of 45.5 creates one session and sends two prompts. Asserts the one configuration the
runtime was asked to create the session from carries `Execution.Limits.MaxAiCredits` of 45.5 and that the
channel then recorded only the two sends: nothing touches the session's limits after creation.

**Test**: `CopilotProviderSessionFactory_CreateAsync_NoMaxAiCredits_SetsNoLimitAndReportsNone`

A factory given no ceiling creates a configuration that carries no limit, so the runtime's own defaults are
unchanged, and the call's metadata reports no ceiling.

**Test**: `CopilotProviderSessionFactory_Constructor_MaxAiCreditsTheRuntimeCannotAccept_IsRefused`

Error paths. A theory over 29.9, zero, a negative value, not-a-number and infinity: each is refused when the
factory is constructed with `ArgumentOutOfRangeException` naming `maxAiCredits` and the minimum of 30, and no
configuration is recorded.

**Test**: `CopilotProviderSessionFactory_CreateAsync_RuntimeRefusesTheCeiling_FailsCreationRedacted`

An opener that fails the creation with a message quoting a known secret. Asserts the failure reaches the caller as
`InvalidOperationException` carrying the runtime's reason with the secret redacted from its message and chain.

The opt-in live suite adds the evidence only a runtime can give (T3c): a ceiling of 1, built past the factory's
check, rides the creation request and the runtime itself refuses the session with "Minimum session limit is 30 AI
credits", while a ceiling of 1000 creates it; so the creation-time limit is received and enforced, not ignored.

#### AgentKitAgentsCopilot-CopilotProviderSessionFactory-RefusesAnAmbiguousSelection: Each Choice Stated Once

**Test**: `CopilotProviderSessionFactory_Constructor_ConflictingSelection_Throws`

Error paths. A model name beside a selection is refused with `ArgumentException`, and so is a
`maxWindowTokens` beside a selection carrying a window, with a message saying "not both".

**Test**: `CopilotProviderSessionFactory_Constructor_SelectionWithAnOutputLimit_Throws`

Error path. A selection of a hand-built Copilot model description carrying an output limit — which
the Copilot catalog never grants — is refused with `ArgumentException` naming `selection`, whose
message says `MaxOutputTokens` cannot be applied on Copilot. A selection's window is still accepted
here, as the ceiling; see the scenario above.

#### AgentKitAgentsCopilot-CopilotProviderSessionFactory-KeepsTokensOutOfOpenFailures: A Failed Open Carries No Token

**Test**: `CopilotProviderSessionFactory_Create_OpenFailureQuotingAToken_IsRelayedRedacted`

Error path. A factory built with a sign-in that knows a secret of no GitHub token shape, over an
opener that fails with an RPC-shaped exception of a type outside the base class library — its message
quoting the secret and a `gho_` token, its error data quoting the secret — fails the creation with a
new `InvalidOperationException` reading `session.create refused <redacted> gho_<redacted>`, whose
cause is a `CopilotRedactedException` naming the RPC-shaped type; a walk of the whole chain — every
inner exception and every inner exception of an aggregate — finds neither value in any message, stack
trace or string form.
