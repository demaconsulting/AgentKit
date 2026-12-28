## StructuredOutput Unit Verification Design

This document describes the unit-level verification strategy for the `StructuredOutput` types: the
options, the error and attempt records, the result and the exception of a structured completion.

### Verification Approach

The types are plain data and a small amount of validation, so they are verified through the behavior a
caller sees. The options' range check and the error's display form are tested directly. The rest —
enforcement preference, recorded attempts, business-rule check, serializer options, and the
exception — is observed through `ProviderCompletionExtensions.CompleteAsync<T>`, which is the only
code that builds attempts and raises the exception, driven by a hand-written
`RecordingProviderSessionFactory` that scripts each reply by attempt index and records everything it
receives: the seed, the messages, the options and whether the session was disposed. What the model
was told is therefore asserted directly, not inferred from what came back.

**Untrusted text is planted, not assumed absent.** Wherever a hostile reply could echo — a bad value, a
property name, the input itself — a distinctive canary string is placed, and the tests assert the
canary appears in no correction message, no exception message and no instructions.

**What remains outside automated scope.** How a particular provider enforces a schema natively is not
verified here; the fake provider only reports whether the schema response format was requested.

Unit tests reside in `ProviderCompletionStructuredTests.cs` and `StructuredOutputValidationTests.cs`
within the `DemaConsulting.AgentKit.Core.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **Dependencies**: No external services, file system access or network access required
- **Mocking**: A hand-written recording provider session factory; no mocking framework
- **Isolation**: Each test constructs its own factory and options; no state is shared

### Acceptance Criteria

A unit test run passes when all thirteen scenarios below pass without error or exception beyond those
explicitly asserted. A correction count outside 0 to 10 that is accepted, or a default other than two;
a preference that is not honored, or a native preference accepted by a provider that cannot enforce it
and not refused before a session is created; an error display that shows a location it does not have or omits one it
has; an attempt that is not recorded or whose metadata is not its own; a business-rule message that
does not reach the model; serializer options that are changed, ignored, or not used for both the
schema and the reading; or an exception whose message holds any text from a reply or the input, or
which lacks an attempt, each constitute a failure.

### Test Scenarios

#### AgentKitCore-StructuredOutput-CorrectionBudget: The Correction Count Defaults and Is Range Checked

**Test**: `StructuredOutputOptions_MaxCorrections_DefaultsToTwoAndIsRangeChecked`

Boundary values. A new options object reports two corrections; zero and ten are accepted; minus one and
eleven each throw `ArgumentOutOfRangeException`.

#### AgentKitCore-StructuredOutput-PreferenceSelectsEnforcement: A Capable Provider Is Asked to Enforce the Schema

**Test**: `ProviderCompletion_CompleteAsyncOfT_NativeCapableProvider_IsAskedToEnforceTheSchema`

Normal operation. With the default preference and a provider that supports a schema response, every
send carries a JSON schema format named `verdict-shape` (the name the caller chose) whose schema is an
object, together with the caller's other option, and every attempt is recorded in native mode.

#### AgentKitCore-StructuredOutput-PreferenceSelectsEnforcement: A Prompt-Only Provider Gets the Schema in the Instructions

**Test**: `ProviderCompletion_CompleteAsyncOfT_PromptOnlyProvider_UsesPromptMode`

Normal operation. With a provider that cannot enforce a schema, the response format stays free text and
the result's metadata records prompt mode.

#### AgentKitCore-StructuredOutput-PreferenceSelectsEnforcement: A Preference Is Honored or Refused Before a Session Exists

**Tests**:

- `ProviderCompletion_CompleteAsyncOfT_Preference_IsHonoredOrRefusedBeforeCreatingASession`
- `ProviderCompletion_CompleteAsyncOfT_ModeIsChosenFromTheFactoryDeclaration`

Boundary and error paths. A prompt preference over a capable provider sends free text and records
prompt mode. A native preference over a provider that cannot enforce a schema throws
`ProviderOptionNotSupportedException` naming the schema response option, before any session is created and
so before any message is sent: the factory records no session. The mode is chosen from the factory's
declaration alone, native when it declares the schema response and prompt otherwise.

#### AgentKitCore-StructuredOutput-ErrorsLocateWithoutQuoting: The Display Form Shows the Location Only When Known

**Test**: `StructuredOutputError_ToDisplayString_IncludesTheLocationOnlyWhenKnown`

An error with a line and byte column formats as `$.a (line 2, byte column 5): bad`; one with neither
formats as `$: rule`.

#### AgentKitCore-StructuredOutput-ErrorsLocateWithoutQuoting: A Correction Names Paths and Holds No Reply Text

**Test**: `ProviderCompletion_CompleteAsyncOfT_InvalidThenValid_CorrectsInTheSameSessionWithoutUntrustedText`

Error path. A hostile first reply repeats a canary as a value and as a property name. The correction the
model receives starts with the template, locates the problem by a path of declared names, and contains no
trace of the canary.

#### AgentKitCore-StructuredOutput-ErrorsLocateWithoutQuoting: A Reply With an Unpaired Surrogate Is Corrected

**Test**: `ProviderCompletion_CompleteAsyncOfT_LoneSurrogateReply_IsCorrectedNotThrown`

Error path. A first reply cut inside a surrogate pair is recorded as an invalid attempt with one `InvalidReply`
error, the model receives the fixed correction in the same session, and the second reply is returned; no
exception escapes.

#### AgentKitCore-StructuredOutput-AttemptsAreRecorded: A Valid First Reply Gives One Attempt

**Test**: `ProviderCompletion_CompleteAsyncOfT_ValidFirstReply_ReturnsTheValueFromOneAttempt`

Normal operation. The result carries the value and text, one valid attempt whose metadata is the
result's metadata, and the session is released.

#### AgentKitCore-StructuredOutput-AttemptsAreRecorded: An Invalid Attempt Is Kept Beside the Valid One

**Test**: `ProviderCompletion_CompleteAsyncOfT_InvalidThenValid_CorrectsInTheSameSessionWithoutUntrustedText`

Normal operation with one correction. Two attempts are recorded with indexes zero and one; the first
keeps its raw hostile text and its errors, the second is valid, and the result is the second's.

#### AgentKitCore-StructuredOutput-AttemptsAreRecorded: Every Attempt Keeps Its Own Metadata

**Test**: `ProviderCompletion_CompleteAsyncOfT_EveryAttemptKeepsItsOwnMetadata`

A provider reporting growing token counts per call yields attempts whose usage is that call's, each
with the structured mode added, and a result whose metadata is the valid attempt's.

#### AgentKitCore-StructuredOutput-BusinessRuleCheck: A Business Rule Drives a Correction

**Test**: `ProviderCompletion_CompleteAsyncOfT_BusinessRule_DrivesACorrection`

A well-formed first reply that breaks the caller's rule is recorded with a single error of the
business-rule kind; the rule's message appears in the correction; the second reply is returned.

#### AgentKitCore-StructuredOutput-SerializerOptionsCopied: Serializer Options Shape the Schema and the Reading

**Test**: `ProviderCompletion_CompleteAsyncOfT_SerializerOptions_ShapeTheSchemaAndReading`

Camel-case serializer options produce a schema stating `label` and read a camel-case reply as the type,
and the caller's options object is left without the resolver the strict copy adds.

#### AgentKitCore-StructuredOutput-SerializerOptionsCopied: The Schema Name Is Used or Rejected

**Tests**: `ProviderCompletion_CompleteAsyncOfT_NativeCapableProvider_IsAskedToEnforceTheSchema`,
`ProviderCompletion_CompleteAsyncOfT_ExplicitInvalidSchemaName_ThrowsBeforeCreatingASession`

Boundary and error path. The chosen name `verdict-shape` reaches the provider unchanged. The explicit name
`verdict shape` throws `ArgumentException` and no session is created.

#### AgentKitCore-StructuredOutput-ExhaustionThrowsTypedException: The Exception Carries Every Attempt and a Fixed Message

**Test**: `ProviderCompletion_CompleteAsyncOfT_NeverValid_ThrowsTheTypedExceptionWithEveryAttempt`

Error path, with zero, one, two and four corrections allowed. A provider that is always wrong makes one
more send than corrections allowed; the exception derives from `InvalidOperationException`, carries
every attempt with its raw text, reports the last attempt's errors as `FinalErrors`, and has a message
stating the attempt count and no canary; the corrections sent contain no canary; the session is
released.
