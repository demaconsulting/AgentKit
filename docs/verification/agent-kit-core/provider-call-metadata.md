## ProviderCallMetadata Unit Verification Design

This document describes the unit-level verification strategy for the call-metadata record:
`ProviderCallMetadata`, `ProviderTokenUsage`, `ProviderCatalogObservation` and `StructuredOutputMode`.

### Verification Approach

The record is verified with unit tests that construct values directly and assert that every optional fact is
explicitly absent when nothing was reported, and that a reported zero is not mistaken for an absence. The
tests assert on the fields rather than on a rendering, because the contract is what each field holds.

**Provenance is verified where it is set.** The record only holds the fields; each adapter decides what to
put in them. The record's own scenario shows a catalog observation populating neither the revision nor the
answering model. The rules that the answering model is never filled from the request, the session selection or
an earlier call, that a partial token figure is not a subtotal, and that the sent options and the session credit
ceiling are reported apart, are verified with the adapters that set them, and those tests are the evidence
listed under the scenarios below.

**The structured-output mode is verified where it is set.** The record only holds the mode; the completion
API stamps it. The scenario for it therefore combines the record's default with the completion tests that
observe each attempt's metadata, so the mode is shown to be `None` for a call that asked for nothing and the
requested mode for every attempt of a structured call.

**What remains outside automated scope.** That the record carries no message text is a property of its
shape: it has no member that could hold the input, the instructions or a reply, so there is nothing to test
beyond reviewing the members. A `ProviderTurn` never carrying null metadata is verified under the
*ProviderSession Unit Verification Design*.

Unit tests reside in `ProviderCallMetadataTests.cs`, with the structured-output evidence in
`ProviderCompletionStructuredTests.cs` and the adapter evidence in the test projects of the ChatClient, Copilot
and Ollama adapters, within the `DemaConsulting.AgentKit.Core.Tests` project and those projects.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None; no provider is contacted
- **Mocking**: None for the record; the completion tests use a hand-written recording provider session and the
  adapter tests use their own scripted clients
- **Isolation**: Each test constructs its own values; no state is shared

### Acceptance Criteria

A unit test run passes when all nine scenarios below pass without error or exception beyond those explicitly
asserted. Any not-reported usage that reads as reported or equals a zero figure; any reported zero that reads
as not reported; any partial token figure reported as a total; any unreported record that carries a guessed
identifier, usage, finish reason or timing, or a structured-output mode other than `None`; any answering model
filled from a request, a default, a session selection, an earlier call or a catalog; any catalog observation
that populates the model version; any unknown finish reason that is dropped; any structured attempt whose
metadata lacks the mode its call ran in; and any change to a published stamping key each constitute a failure.

### Test Scenarios

#### AgentKitCore-ProviderCallMetadata-TokenUsageSaysWhenNotReported: Not Reported Is Not Zero

**Test**: `ProviderTokenUsage_NotReported_IsDistinctFromZero`

Normal operation and boundary. The not-reported value has no figures and is not reported. A usage with only a
zero input figure, and one with only a zero output figure, are reported, and a usage of zero and zero is not
equal to the not-reported value.

#### AgentKitCore-ProviderCallMetadata-PartialUsageIsNotASubtotal: A Missing Figure Makes the Total Unknown

**Tests**:

- `ChatClientProviderSession_Send_PartialUsageAcrossCalls_ReportsNullNotASubtotal`
- `CopilotProviderSession_Send_PartialUsageAcrossCalls_ReportsNullNotASubtotal`

A turn whose requests report a counter on some and omit it on another yields a null figure for that counter,
not the sum of those that reported it. The other counter, reported by every request, is still the total.

#### AgentKitCore-ProviderCallMetadata-UnreportedMakesEveryFactExplicit: A Silent Adapter Yields Stated Absences

**Tests**:

- `ProviderCallMetadata_Unreported_LeavesEveryOptionalFactAbsent`
- `ProviderCallMetadata_Timing_IsNullWhenUnknown`

The record for provider `fake` carries that name and no requested or answering model, version,
session-selected model, runtime version, catalog observation, finish reason, requested or sent options or
session credit ceiling; its usage is not reported and its structured-output mode is `None`. With no name given
the provider is `unknown`, and a blank name is refused. The start time and duration are null.

#### AgentKitCore-ProviderCallMetadata-KeepsProvenanceSeparate: Each Fact Stays in Its Own Field

**Tests**:

- `ProviderCallMetadata_CatalogObservation_IsSeparateFromModelVersion`
- `ChatClientProviderSession_Send_RequestedOrDefaultModelWithoutReportedId_LeavesModelIdNull`
- `ChatClientProviderSession_Send_CallNMetadataContainsOnlyFactsFromCallN_IncludingWhenCallNReportsNothing`
- `ChatClientProviderSession_Send_CatalogObservationKey_PopulatesTheCatalogObservationOnly`
- `CopilotProviderSession_Send_NoUsageEvent_ReportsNotReported_AndSessionSelectionIsNeverTheAnsweringModel`
- `CopilotProviderSession_Send_ModelId_IsTheResponseModelThenTheCallModelAndNeverAVersion`
- `CopilotProviderSession_Send_FinalCallOmittingIdentity_DoesNotInheritAnEarlierOne`
- `OllamaCallMetadataChatClient_GetResponse_StampsACatalogObservation_NeverAModelVersion`

A record carrying only a catalog observation, with its digest, observation time and cache flag, has no model
version and no answering model. Through the adapters, a requested or configured model with no model reported
by the call leaves the answering model null; a final call that omits its identity does not inherit an earlier
call's; a stamped catalog observation populates the catalog observation and never the version; a runtime's
session selection is never the answering model, and the answering model is the response model, then the call's
model, and never a version.

#### AgentKitCore-ProviderCallMetadata-RecordsRequestedAndSentOptions: Requested, Sent and Configured Are Apart

**Tests**:

- `ChatClientProviderSession_Send_SentOptions_ReportSelectionDefaultAndPerCallOverride`
- `CopilotProviderSession_Send_ConfiguredSessionMaxAiCredits_IsReportedSeparatelyFromSentOptions`

The sent options reflect the selection default and a per-call override. The session credit ceiling is reported
on every call's metadata in its own field, not among the sent options.

#### AgentKitCore-ProviderCallMetadata-PreservesTheFinishReason: A Reason Is Kept As Reported

**Tests**:

- `ProviderCallMetadata_Unreported_LeavesEveryOptionalFactAbsent`
- `ChatClientProviderSession_Send_FinishReason_IsPassedThrough`
- `CopilotProviderSession_Send_FinishReason_IsPassedThrough`

A record that was given no finish reason has none. The adapters record the reason their provider reported as
the standard open value, unchanged, and none when the provider gave none.

#### AgentKitCore-ProviderCallMetadata-RecordsHowStructuredOutputWasEnforced: Each Attempt States Its Mode

**Tests**:

- `ProviderCallMetadata_Unreported_LeavesEveryOptionalFactAbsent`
- `ProviderCompletion_CompleteAsyncOfT_NativeCapableProvider_IsAskedToEnforceTheSchema`
- `ProviderCompletion_CompleteAsyncOfT_PromptOnlyProvider_UsesPromptMode`
- `ProviderCompletion_CompleteAsyncOfT_EveryAttemptKeepsItsOwnMetadata`

A record that was not given a mode says `None`. Against a provider that declares schema support, both attempts
of a call that needed a correction are recorded as `Native`. Against one that does not, the result is recorded
as `Prompt`. When each attempt's call reports its own token counts, every attempt keeps those counts together
with the mode, and the result's metadata is the last attempt's.

#### AgentKitCore-ProviderCallMetadata-StampKeysAreStable: The Keys Are the Documented Strings

**Test**: `ProviderCallMetadata_Keys_AreTheDocumentedStrings`

The model-version constant equals `agentkit.model_version` and the catalog-observation constant equals
`agentkit.catalog_observation`, the strings a decorator and an adapter in different packages must agree on,
and the two differ.
