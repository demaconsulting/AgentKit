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

The default interface members are the one place the interface has behavior of its own, so they are
verified through a hand-written `LegacyProviderSession` in `CompletionTestDoubles.cs`, which implements
only the members that existed before per-call options and therefore inherits the defaults. It counts the
sends that reach it, so a refused option is shown to have been refused before the original send ran.
The factory's default `Capabilities` is verified the same way through a legacy factory that implements only
`CreateAsync` and counts the sessions it creates, so reading the declaration is shown to create none.
The turn's metadata is verified by constructing turns with and without metadata.

Ownership and disposal behavior is verified at the compacting-session level because that unit adopts
and releases provider sessions.

Unit tests reside in `ProviderSessionTests.cs`, with usage and ownership evidence in
`InMemoryProviderSessionTests.cs` and `CompactingAgentSessionTests.cs`, the default-member evidence in
`ProviderCallOptionsTests.cs` and the metadata evidence in `ProviderCallMetadataTests.cs`.

### Test Environment

- **Framework**: xUnit running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None; no provider is contacted
- **Mocking**: None required for value tests
- **Isolation**: Each test constructs its own seed, turn or entry

### Acceptance Criteria

A unit test run passes when every scenario below passes without error or exception beyond those
explicitly asserted. Any seed that aliases caller-owned collections, any turn that omits or
duplicates its answer, any malformed seed or turn accepted, any session inheriting the defaults that
honors an option or forwards a call that sets one, any factory inheriting the default that declares an option
or creates a session when its declaration is read, or any turn whose metadata is null or replaces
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

#### AgentKitCore-ProviderSession-DefaultMembersFailSafe: An Adapter Written Before Options Fails Safe

**Test**: `IProviderSession_DefaultMembers_LegacyImplementerRefusesOptionsAndForwardsPlainCalls`

A session implementing only the original members declares no option, under the provider name `unknown`.
A send asking for a seed is refused with `ProviderOptionNotSupportedException` and the session's own send
is not called. A send with the default options reaches the original send once and returns its answer.

#### AgentKitCore-ProviderSession-FactoryDeclaresCapabilities: A Factory Declares Before It Creates

**Test**: `IProviderSessionFactory_Capabilities_DefaultDeclaresNothingWithoutCreatingASession`

A factory implementing only the original `CreateAsync` declares no option under the provider name `unknown`,
and no limit beyond each option's own range. Reading the declaration, repeatedly, leaves the factory's creation
count at zero: no session is created and nothing is sent. The same factory still creates a session when asked
to, so a plain call is unaffected.

#### AgentKitCore-ProviderSession-TurnCarriesMetadata: A Turn Always Describes Its Call

**Test**: `ProviderTurn_Metadata_IsNeverNull`

A turn built with no metadata carries the unreported record. A turn built with metadata carries that same
instance.
