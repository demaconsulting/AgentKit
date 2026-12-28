## ProviderSession Unit Verification Design

This document describes the unit-level verification strategy for the provider-session seam:
`IProviderSession`, `IProviderSessionFactory`, `ProviderSessionSeed` and `ProviderTurn`. The
`TranscriptEntry` values a seed and a turn carry are required and verified by the `SessionTranscript`
unit, which defines them.

### Verification Approach

Provider seam tests construct seeds, turns and entries directly. They verify a replacement provider
session receives instructions, tool declarations and seed history as separate copied collections;
that each provider turn records the response exactly once; and that malformed seed or turn material
is rejected before it reaches the compaction session.

The window question every provider session answers is verified through implementations of it, since
the interface member itself has no behavior of its own: the in-memory session answers for the window
it was given, and the compacting session is shown consuming that answer.

The option-aware members are the one place the interface has behavior of its own, since the send without
options is a default member that forwards to the option-aware send. It is verified through the hand-written
`RecordingProviderSession` in `CompletionTestDoubles.cs`, which records the options each send receives, so the
forwarded default options are shown to arrive as the shared default instance. The requirement that a factory
declares before it creates is verified through the in-memory factory, which declares nothing and creates no
session when read, and through `ProviderCompletion` against a recording factory that declares nothing, so an
option is shown to be refused before any session is created while a plain call is still served. A session
whose profile disagrees with its factory's is shown to refuse the option before sending and to be disposed.
The turn's metadata is verified by constructing turns with and without metadata.

Ownership and disposal behavior is verified at the compacting-session level because that unit adopts
and releases provider sessions.

Unit tests reside in `ProviderSessionTests.cs`, with usage and ownership evidence in
`InMemoryProviderSessionTests.cs` and `CompactingAgentSessionTests.cs`, the forwarding evidence in
`ProviderCallOptionsTests.cs`, the factory and session declaration evidence in `ProviderCompletionTests.cs`
and the metadata evidence in `ProviderCallMetadataTests.cs`.

### Test Environment

- **Framework**: xUnit running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None; no provider is contacted
- **Mocking**: None required for value tests
- **Isolation**: Each test constructs its own seed, turn or entry

### Acceptance Criteria

A unit test run passes when every scenario below passes without error or exception beyond those
explicitly asserted. Any seed that aliases caller-owned collections, any turn that omits or
duplicates its answer, any malformed seed or turn accepted, any send without options that does not reach the
option-aware send with the default options, any factory that creates a session when its declaration is read
or whose call asking for an undeclared option is not refused before a session is created, any session that
sends an option it does not honor, or any turn whose metadata is null or replaces
what an adapter supplied constitutes a failure.

### Test Scenarios

#### AgentKitCore-ProviderSession-AdapterInterface: A Seed Carries Its Three Parts Separately

**Test**: `ProviderSessionSeed_Construct_CopiesToolsAndHistory`

Asserts a seed carries instructions, tools and history, and copies tools and history so later caller
mutation cannot change the replacement session's starting context.

#### AgentKitCore-ProviderSession-RecordsWhatATurnProduced: A Turn Records What Actually Happened

**Tests**:

- `ProviderTurn_Construct_NoEntries_RecordsAnswerAlone`
- `ProviderTurn_Construct_RecordsAnswerExactlyOnce`

Verifies a turn with no entries records the answer as the single assistant entry. A turn with
intermediate tool or assistant entries appends the final answer, while a turn already ending with
that answer does not duplicate it.

#### AgentKitCore-ProviderSession-AnswersForItsOwnWindow: Every Session Says How Full It Is

**Tests**:

- `InMemoryProviderSession_Usage_ReportsItsOwnWindowAndSplit`
- `CompactingAgentSession_Usage_IsTheProviderSessionsOwnFigure`

Asserts a provider session answers with the window it holds and what it occupies, and that the
compacting session's own usage is exactly that answer. Together they show the one token figure the
engine consumes has a single source, so there is no capability to test for and no provenance to check
before the figure can be used.

#### AgentKitCore-ProviderSession-RejectsMalformedSeedOrTurn: A Malformed Seed or Turn Is Refused

**Tests**:

- `ProviderSessionSeed_Construct_NullArguments_Throw`
- `ProviderTurn_Construct_NullArguments_Throw`

Rejects null seed collections, null entries within them, and a null response text. These checks keep
provider adapters from handing malformed transcript data to rotation. The validity of an individual
`TranscriptEntry` — its pairing identifier and its kind — is verified by the `SessionTranscript`
unit, which owns the type.

#### AgentKitCore-ProviderSession-OptionAwareSend: A Session Declares and Honors Options, or Refuses Them

**Tests**:

- `IProviderSession_SendWithoutOptions_ForwardsToTheOptionAwareMember`
- `ProviderCompletion_CompleteAsync_SessionDisagreesWithFactory_SessionRefusesBeforeSendingAndDisposes`

A send without options reaches the option-aware send once, carrying the shared default options instance. A
session whose profile is narrower than its factory's refuses a temperature with
`ProviderOptionNotSupportedException` naming that option, holds no message, and is disposed.

#### AgentKitCore-ProviderSession-FactoryDeclaresCapabilities: A Factory Declares Before It Creates

**Tests**:

- `InMemoryProviderSessionFactory_Capabilities_DeclaresNothing`
- `ProviderCompletion_CompleteAsync_FactoryDeclaresNothing_RefusesAnyOptionBeforeCreatingASessionButAllowsAPlainCall`

A factory that declares nothing, under a provider name, has no supported option, and reading its declaration
leaves its session record empty: no session is created and nothing is sent. A call through it asking for a
seed is refused with `ProviderOptionNotSupportedException` and creates no session, while a plain call creates
one session and sends one message.

#### AgentKitCore-ProviderSession-TurnCarriesMetadata: A Turn Always Describes Its Call

**Test**: `ProviderTurn_Metadata_IsNeverNull`

A turn built with no metadata carries the unreported record. A turn built with metadata carries that same
instance.
