## ProviderCompletion Unit Verification Design

This document describes the unit-level verification strategy for the tool-free completion API:
`ProviderCompletionExtensions.CompleteAsync` in its untyped and typed forms, and the `CompletionResult`
record.

### Verification Approach

The behavior under test is what reaches the provider, so the tests use a hand-written
`RecordingProviderSession` and `RecordingProviderSessionFactory` from `CompletionTestDoubles.cs`. The session
records the seed it was created from, every message it was sent, the options of every send and whether it was
disposed, and answers from a script by attempt index. A scenario asserts on that record, what the model was
told, rather than only on what came back.

**Hostile text is planted and traced.** The input of the safety scenarios carries a distinctive canary
string, and the scripted replies repeat it as a bad value and as a property name. The scenarios assert that
the canary appears only in the first user message: never in the instructions, and never in a correction.

**A session that does not police options.** One fake session can be told not to refuse an option its
capabilities lack, as a third-party session might not. The scenarios that use it show the completion API
refusing the option on its own, before any message is sent.

**The factory declares, and the preflight reads it.** The recording factory declares the capabilities of the
sessions it creates and counts how many it created. A scenario for an option the factory does not declare
asserts the refusal **and that the factory created no session**, so no session needed disposing and nothing was
sent. A second factory, whose session declares less than the factory does, shows the in-session preparation
still refusing, with the session created, disposed and nothing sent. A factory declaring no options shows the
unknown-composition profile: it refuses every option before creating a session and still serves a plain call.

**The system path.** One system test in `AgentKitCoreTests.cs` drives the typed call end to end against a
fake that first echoes the hostile input in a wrong reply, then answers correctly, and asserts that no tools
were offered, that the input was only the first message, and that the correction held no hostile text.

**What remains outside automated scope.** That an adapter exposes no tools to its provider when the seed's
tool list is empty is verified with each adapter, not here. How a schema is derived and a reply validated is
verified with the structured-output units; the scenarios here rely on them only through the replies they
accept and reject.

Unit tests reside in `ProviderCompletionTests.cs` (untyped) and `ProviderCompletionStructuredTests.cs` (typed),
with the shared doubles in `CompletionTestDoubles.cs` and the system test in `AgentKitCoreTests.cs`, within
the `DemaConsulting.AgentKit.Core.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None; no provider is contacted
- **Mocking**: Hand-written recording session and factory; no mocking framework
- **Isolation**: Each test constructs its own factory and options; no state is shared

### Acceptance Criteria

A unit test run passes when all nine scenarios below pass without error or exception beyond those explicitly
asserted. Any session created with a tool or with history; any input found in the instructions or in a
correction; any option reaching a session that does not honor it; any option the factory does not declare, or
value outside a limit it declares, that creates a session or is sent; any option a session refuses
after a message was sent; any session that was created and left undisposed; any reply read as valid that is not,
or an invalid reply that is not corrected within the bound; any correction sent to the model that is not
bounded; any more or fewer attempts than the configured corrections allow; any attempt missing its own
metadata or the mode its call ran in; and any malformed argument that is accepted each constitute a failure.

### Test Scenarios

#### AgentKitCore-ProviderCompletion-ToolFreeSingleCall: One Message to a Session With No Tools

**Tests**:

- `ProviderCompletion_CompleteAsync_CreatesAToolFreeSessionSendsOnceAndDisposes`
- `ProviderCompletion_CompleteAsync_BlankInstructions_SeedCarriesNull`
- `AgentKitCore_SystemToolFreeCompletion_HostileInput_ReachesNoToolsAndNoCorrection`

Normal operation. The seed carries the instructions, an empty tool list and an empty history; the input is
sent once with the default options; the reply and the scripted metadata come back; and the session is
disposed. Blank instructions are seeded as null. The system test shows the same through the typed call with
hostile input: no tools, no history, one session, released.

#### AgentKitCore-ProviderCompletion-InputIsOnlyTheUserMessage: The Input Is Never in the Instructions

**Tests**:

- `ProviderCompletion_CompleteAsync_InputIsNeverPartOfTheInstructions`
- `ProviderCompletion_CompleteAsyncOfT_ValidFirstReply_ReturnsTheValueFromOneAttempt`
- `ProviderCompletion_CompleteAsyncOfT_SerializerOptions_ShapeTheSchemaAndReading`
- `AgentKitCore_SystemToolFreeCompletion_HostileInput_ReachesNoToolsAndNoCorrection`

A canary input is absent from the instructions and is the only user message. The typed call's instructions
start with the application's text and contain the schema's property names, and the canary is not among them. A
camel-case serializer option shapes both the property names in the instructions and the reading of the reply,
and is not changed.

#### AgentKitCore-ProviderCompletion-HonorsOrRefusesOptionsBeforeSending: An Option Is Honored or Refused

**Tests**:

- `ProviderCompletion_CompleteAsync_OptionsReachTheSession`
- `ProviderCompletion_CompleteAsync_UnsupportedOption_ThrowsBeforeCreatingASession`
- `ProviderCompletion_CompleteAsync_SeedOutsideTheDeclaredRange_ThrowsBeforeCreatingASession`
- `ProviderCompletion_CompleteAsync_FactoryDeclaresNothing_RefusesAnyOptionBeforeCreatingASessionButAllowsAPlainCall`
- `ProviderCompletion_CompleteAsync_SessionDisagreesWithFactory_SessionRefusesBeforeSendingAndDisposes`
- `ProviderCompletion_CompleteAsync_InMemoryFactory_RefusesAnyOption`
- `ProviderCompletion_CompleteAsyncOfT_UnsupportedOption_ThrowsBeforeCreatingASession`

Error path. A session honoring every option receives a prepared snapshot equal to the options the caller
passed. Against a factory that declares only a seed, a temperature is refused with
`ProviderOptionNotSupportedException` naming it, the factory has created **no session** and nothing was sent;
the typed call does the same. A seed outside a range the factory declares (a 32-bit one, for the scenario) is
refused with `ArgumentOutOfRangeException` before any session exists and is never narrowed, while the bound
itself reaches the session unchanged. A factory that declares no option refuses any option with no session
created, yet a plain call with no options is answered. When the factory declares an option that its session
does not honor, the session's own preparation still refuses it, no message is sent and the session, which was
created, is disposed. The in-memory factory, which honors nothing, answers a plain call as `in-memory` with no
usage reported and refuses a seed option without having recorded another session.

#### AgentKitCore-ProviderCompletion-ChoosesEnforcementMode: Native When Offered, Prompt Otherwise

**Tests**:

- `ProviderCompletion_CompleteAsyncOfT_NativeCapableProvider_IsAskedToEnforceTheSchema`
- `ProviderCompletion_CompleteAsyncOfT_PromptOnlyProvider_UsesPromptMode`
- `ProviderCompletion_CompleteAsyncOfT_Preference_IsHonoredOrRefusedBeforeCreatingASession`
- `ProviderCompletion_CompleteAsyncOfT_ModeIsChosenFromTheFactoryDeclaration`

A provider that can enforce a schema receives, on both attempts, a JSON schema response format with the
chosen schema name and the caller's token ceiling, and the metadata says `Native`. A provider that cannot
receives free text, with the schema in the instructions alone, and the metadata says `Prompt`. A prompt
preference wins against a capable provider; a native preference against an incapable one is refused naming
`JsonSchemaResponse`, with **no session created** and nothing sent. The mode follows the factory's
declaration alone: a factory declaring `JsonSchemaResponse` yields `Native` and one declaring nothing yields
`Prompt`, whatever the session it creates would declare.

#### AgentKitCore-ProviderCompletion-FailsBeforeCreatingASession: A Known Mistake Costs Nothing

**Tests**:

- `ProviderCompletion_CompleteAsync_InvalidOption_ThrowsBeforeCreatingASession`
- `ProviderCompletion_CompleteAsyncOfT_NonObjectType_ThrowsBeforeCreatingASession`
- `ProviderCompletion_CompleteAsyncOfT_ExplicitInvalidSchemaName_ThrowsBeforeCreatingASession`
- `ProviderCompletion_CompleteAsyncOfT_CallerResponseFormat_IsRefused`

Error path. A non-positive token ceiling, a list type that is not a JSON object, an explicit schema name
containing a space, and a typed call whose options set a plain-JSON response format are each refused with
`ArgumentOutOfRangeException`, `NotSupportedException`, `ArgumentException` and `ArgumentException`
respectively, and the factory has created no session. An option the factory does not declare, in either form,
is refused the same way under the *An Option Is Honored or Refused* scenario, with the factory's session count
still zero.

#### AgentKitCore-ProviderCompletion-CorrectsInTheSameSession: A Correction Holds No Untrusted Text

**Tests**:

- `ProviderCompletion_CompleteAsyncOfT_InvalidThenValid_CorrectsInTheSameSessionWithoutUntrustedText`
- `ProviderCompletion_CompleteAsyncOfT_HugeCallerRuleList_CorrectionSentToTheModelIsBounded`
- `ProviderCompletion_CompleteAsyncOfT_BusinessRule_DrivesACorrection`
- `AgentKitCore_SystemToolFreeCompletion_HostileInput_ReachesNoToolsAndNoCorrection`

The first reply repeats the canary as a value and as a property name. One session receives two messages: the
input and a correction that starts with the fixed opening, ends with the fixed closing, names the offending
path and does not contain the canary. The first attempt is recorded invalid with its reply text and errors,
and the second is the result. A caller rule that reports 30,000 long messages for a well-formed first reply is
answered with a correction whose length is within the bound, that holds the fixed template and no canary, with
twenty errors recorded, and the call then succeeds on the valid second reply. A well-formed reply that breaks
the caller's rule is corrected with the caller's message, recorded as a business-rule error.

#### AgentKitCore-ProviderCompletion-BoundsAndRecordsEveryAttempt: Exhaustion Carries Every Attempt

**Tests**:

- `ProviderCompletion_CompleteAsyncOfT_NeverValid_ThrowsTheTypedExceptionWithEveryAttempt`
- `StructuredOutputOptions_MaxCorrections_DefaultsToTwoAndIsRangeChecked`
- `ProviderCompletion_CompleteAsyncOfT_EveryAttemptKeepsItsOwnMetadata`

With 0, 1, 2 and 4 corrections allowed, a provider that never answers validly receives one more message than
corrections allowed, the exception carries every attempt and the final errors, its message holds the attempt
count and not the canary, and the session is disposed. The correction limit defaults to 2 and accepts 0 and
10 but not -1 or 11. When each call reports its own token counts, every attempt keeps its own counts and the
mode, and the result's metadata is the last attempt's.

#### AgentKitCore-ProviderCompletion-ReleasesTheSessionAndHonorsCancellation: The Session Is Always Released

**Tests**:

- `ProviderCompletion_CompleteAsync_Canceled_Throws`
- `ProviderCompletion_CompleteAsyncOfT_CanceledBetweenAttempts_StopsAndDisposes`
- `ProviderCompletion_CompleteAsync_SessionDisagreesWithFactory_SessionRefusesBeforeSendingAndDisposes`

A token canceled before the call cancels it. A token canceled while the first, invalid, reply is produced
stops the typed call before a second message is sent and the session is disposed. An option only the
created session refuses disposes that session; an option the factory refuses has no session to dispose.

#### AgentKitCore-ProviderCompletion-RejectsNullArguments: A Missing Argument Is Refused

**Tests**:

- `ProviderCompletion_CompleteAsync_NullArguments_Throw`
- `ProviderCompletion_CompleteAsyncOfT_NullArguments_Throw`

A null factory, a null instruction text and a null input are each refused with `ArgumentNullException` in
both forms.
