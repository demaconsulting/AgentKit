## ProviderCallMetadata Unit Verification Design

This document describes the unit-level verification strategy for the call-metadata record:
`ProviderCallMetadata`, `ProviderTokenUsage`, `ProviderFinishReason` and `StructuredOutputMode`.

### Verification Approach

The record is verified with unit tests that construct values directly and assert that every optional fact is
explicitly absent when nothing was reported, and that a reported zero is not mistaken for an absence. The
tests assert on the fields rather than on a rendering, because the contract is what each field holds.

**The structured-output mode is verified where it is set.** The record only holds the mode; the completion
API stamps it. The scenario for it therefore combines the record's default with the completion tests that
observe each attempt's metadata, so the mode is shown to be `None` for a call that asked for nothing and the
enforced mode for every attempt of a structured call.

**What remains outside automated scope.** That the record carries no message text is a property of its
shape: it has no member that could hold the input, the instructions or a reply, so there is nothing to test
beyond reviewing the members. That an adapter reports the facts its provider reveals is verified with each
adapter. A `ProviderTurn` never carrying null metadata is verified under the *ProviderSession Unit
Verification Design*.

Unit tests reside in `ProviderCallMetadataTests.cs`, with the structured-output evidence in
`ProviderCompletionStructuredTests.cs`, within the `DemaConsulting.AgentKit.Core.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None; no provider is contacted
- **Mocking**: None for the record; the completion tests use a hand-written recording provider session
- **Isolation**: Each test constructs its own values; no state is shared

### Acceptance Criteria

A unit test run passes when all four scenarios below pass without error or exception beyond those explicitly
asserted. Any not-reported usage that reads as reported or equals a zero figure; any reported zero that reads
as not reported; any unreported record that carries a guessed identifier, usage or finish reason, or a
structured-output mode other than `None`; any structured attempt whose metadata lacks the mode its call ran
in; and any change to the published model-version key each constitute a failure.

### Test Scenarios

#### AgentKitCore-ProviderCallMetadata-TokenUsageSaysWhenNotReported: Not Reported Is Not Zero

**Test**: `ProviderTokenUsage_NotReported_IsDistinctFromZero`

Normal operation and boundary. The not-reported value has no figures and is not reported. A usage with only a
zero input figure, and one with only a zero output figure, are reported, and a usage of zero and zero is not
equal to the not-reported value.

#### AgentKitCore-ProviderCallMetadata-UnreportedMakesEveryFactExplicit: A Silent Adapter Yields Stated Absences

**Test**: `ProviderCallMetadata_Unreported_LeavesEveryOptionalFactAbsent`

The record for provider `fake` carries that name and no model identifier, version, runtime version or raw
finish reason; its usage is not reported, its finish reason is not reported, and its options are the default
instance. With no name given the provider is `unknown`, and a blank name is refused.

#### AgentKitCore-ProviderCallMetadata-RecordsHowStructuredOutputWasEnforced: Each Attempt States Its Mode

**Tests**:

- `ProviderCallMetadata_Unreported_LeavesEveryOptionalFactAbsent`
- `ProviderCompletion_CompleteAsyncOfT_NativeCapableProvider_IsAskedToEnforceTheSchema`
- `ProviderCompletion_CompleteAsyncOfT_PromptOnlyProvider_UsesPromptMode`
- `ProviderCompletion_CompleteAsyncOfT_EveryAttemptKeepsItsOwnMetadata`

A record that was not given a mode says `None`. Against a provider that can enforce a schema, both attempts
of a call that needed a correction are recorded as `Native`. Against one that cannot, the result is recorded
as `Prompt`. When each attempt's call reports its own token counts, every attempt keeps those counts together
with the mode, and the result's metadata is the last attempt's.

#### AgentKitCore-ProviderCallMetadata-ModelVersionKeyIsStable: The Key Is the Documented String

**Test**: `ProviderCallMetadata_ModelVersionKey_IsTheDocumentedString`

The constant equals `agentkit.model_version`, the string a decorator and an adapter in different packages
must agree on.
