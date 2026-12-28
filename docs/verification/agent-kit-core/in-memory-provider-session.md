## InMemoryProviderSession Unit Verification Design

This document describes the unit-level verification strategy for `InMemoryProviderSession` and
`InMemoryProviderSessionFactory`.

### Verification Approach

The in-memory provider is verified as a shipped deterministic provider-session implementation, not a
network adapter. Tests send messages through a responder, inspect recorded history, observe disposal,
assert the session answers for its own window, assert cancellation leaves no ghost turn, verify the
factory records sessions in creation order, assert that it declares no option and describes its own
calls, and exercise every documented error path of what is a public type.

Unit tests reside in `InMemoryProviderSessionTests.cs`.

### Test Environment

- **Framework**: xUnit running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None; no provider or model is contacted
- **Mocking**: None required; responders are local delegates
- **Isolation**: Each test constructs its own seed, session or factory

### Acceptance Criteria

A unit test run passes when every scenario below passes without error or exception beyond those
explicitly asserted. Any session that contacts external services, fails to record turns, reports the
wrong usage shape, records a canceled turn, hides disposal, accepts a malformed construction or a
turn it cannot answer, accepts an option it cannot honor or declares one on its factory, creates a
session when the factory's declaration is read, replaces a responder's own metadata,
reports a figure it cannot know when the responder supplied none, or fails to retain factory evidence
constitutes a failure.

### Test Scenarios

#### AgentKitCore-InMemoryProviderSession-ContactsNothing: A Session Starts From Its Seed and Records Its Turns

**Tests**:

- `InMemoryProviderSession_Send_AnswersAndRecords`
- `InMemoryProviderSession_CanceledTurn_RecordsNothing`

Sends a message through a local responder and asserts the answer, turn count and history length. A
canceled turn throws and records nothing, proving cancellation does not leave partial transcript
state.

#### AgentKitCore-InMemoryProviderSession-AnswersForItsOwnWindow: Usage Comes From the Session Itself

**Test**: `InMemoryProviderSession_Usage_ReportsItsOwnWindowAndSplit`

Constructs a session with a known window and asserts it reports that window with the conversation
broken out from the seeded overhead — the shape a real adapter answers in, which is what makes
exercising the engine against this session meaningful.

#### AgentKitCore-InMemoryProviderSession-DeclaresNoOption: An Option Is Refused, Not Ignored

**Tests**:

- `InMemoryProviderSession_Capabilities_DeclareNoOption`
- `InMemoryProviderSessionFactory_Capabilities_DeclaresNothing`

Error path. The session declares the provider `in-memory` and an empty supported set. A send asking for a
token ceiling is refused with `ProviderOptionNotSupportedException`, and the turn count stays zero, so
nothing was recorded. The factory declares the same nothing, under the same provider name, and reading that
declaration leaves its session record empty, so a call refused from it has created no session.

#### AgentKitCore-InMemoryProviderSession-DescribesItsOwnCalls: A Bare Turn Is Described as In-Memory

**Test**: `InMemoryProviderSession_Send_NoResponderMetadata_IsDescribedAsInMemory`

A responder returning a bare turn yields metadata naming the provider `in-memory`, with a start time no
earlier than the moment before the send and a duration that is not negative. The model identifier is null,
usage is not reported and the finish reason is not reported.

#### AgentKitCore-InMemoryProviderSession-KeepsScriptedMetadata: A Responder's Metadata Is Not Replaced

**Tests**:

- `InMemoryProviderSession_Send_ResponderMetadata_IsKept`
- `InMemoryProviderSession_Send_ExplicitUnreportedMetadata_IsKept`

The first: a responder that returns a turn with its own metadata, naming a provider, a model and token
counts, yields a turn carrying that same instance. The second: a responder that explicitly supplies
`ProviderCallMetadata.Unreported()` — equal by value to the default a bare turn receives — also yields a
turn carrying that same instance, provider `unknown`, not the in-memory description.

#### AgentKitCore-InMemoryProviderSession-RecordsRotationEvidence: Disposal and Creation Are Both Observable

**Tests**:

- `InMemoryProviderSession_Dispose_IsObservable`
- `InMemoryProviderSessionFactory_Create_RecordsSessions`

Asserts disposal sets an observable flag and the factory records every created session oldest first.
System and compacting-session tests use that evidence to prove replacement sessions were created and
superseded sessions were released.

#### AgentKitCore-InMemoryProviderSession-RefusesMalformedUse: Every Documented Error Path Is Exercised

**Tests**:

- `InMemoryProviderSession_Construct_NullArgument_Throws`
- `InMemoryProviderSession_Construct_NonPositiveWindow_Throws`
- `InMemoryProviderSession_Send_ResponderReturnsNull_Throws`
- `InMemoryProviderSession_Send_AfterDispose_Throws`

Covers the error paths the unit design enumerates, other than cancellation, which the
`ContactsNothing` scenario carries. A missing seed or responder is refused at construction; a window
of zero or below is refused by both the session and the factory; a responder answering with nothing
is refused and leaves the history empty; and a send after disposal is refused rather than answered.
These are the mistakes an application author can make against a type that ships on the public
surface.
