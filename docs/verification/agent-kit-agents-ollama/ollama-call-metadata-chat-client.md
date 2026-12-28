## OllamaCallMetadataChatClient Unit Verification Design

This document describes the unit-level verification strategy for the `OllamaCallMetadataChatClient`
decorator and the `OllamaCallCapabilities` profile helper in the same unit.

### Verification Approach

The decorator's whole job is what it adds to a response and what it refuses before forwarding, so the
tests are built around two doubles. The wrapped chat client is a hand-written `IChatClient` that
contacts nothing, answers "ok" under a chosen model name (or none), and keeps the options of every request
it received, which is exactly what the seed assertions need. The installed-model listing is the real
`OllamaApiClient` running over a stub HTTP handler that serves the `/api/tags` payload shape Ollama
sends — name, model, modified time, size, **digest** and details — and counts, and on demand fails,
the listings it is asked for. Using the real client rather than a hand-written `IOllamaApiClient` means
the digest is read from the payload shape the server actually sends, so the test asserts OllamaSharp's
mapping rather than this project's belief about it.

The cache is exercised without waiting by a hand-written clock the test advances, and the lifetime is
chosen short so a single advance crosses it. Streaming is verified only for the seed guard, because
that is the only behavior the decorator adds to a stream; the pass-through of updates is the delegating
base's, not this unit's.

The profile helper is pure, so it is asserted directly: the profile it returns is read for its provider,
supported set and limits, and its invalid arguments are refused. The raw and decorated compositions are
compared by preparing the same out-of-range seed against a profile from the helper and sending it through the
decorator, asserting the two exceptions agree in type, parameter, value and message.

**What is out of automated scope, stated honestly.** A run against a live Ollama server is not
automated: the stub serves the payload shape as Ollama documents it, so a future Ollama that moved the
digest would not be detected until the payload was re-captured. That OllamaSharp narrows an out-of-range
seed without a check is a fact about version 5.5.2 recorded in the unit design; what the tests prove is
that this unit refuses such a seed before anything is forwarded. The unit's refusal is defense in depth: a
host that gives the chat-client package's session factory a profile from the helper has an out-of-range seed refused
first, before any session exists, with or without this decorator; that is verified in the chat-client package,
and the decorator refuses through the same profile so the two raise the identical exception.

Unit tests reside in `OllamaCallMetadataChatClientTests.cs` within the
`DemaConsulting.AgentKit.Agents.Ollama.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None; no Ollama server is contacted and **no network access is used**. The
  listing is served by a stub HTTP message handler that never opens a socket
- **Mocking**: A hand-written stub chat client, a stub HTTP handler beneath the real `OllamaApiClient`,
  and a hand-written clock; no mocking framework
- **Isolation**: Each test constructs its own handler, clients and clock; no state is shared

### Acceptance Criteria

A unit test run passes when every scenario below passes without error or exception beyond those
explicitly asserted. Any response answered by an installed model that carries no observation or another
model's, any observation stamped as a model version, any lookup made for a response that names no model,
any second listing inside the lifetime, any listing not repeated after it, any cached observation not
marked as cached or not keeping its original time, any bare model name that fails to match its latest tag,
any failed lookup that fails the call or is cached, any model absent from the listing that is given a digest,
any seed outside the 32-bit range forwarded or any seed inside it altered, any raw and decorated refusal that
differ, any streamed request that forwards an out-of-range seed, any profile that omits the 32-bit seed range or
the limits given, and any invalid argument accepted at composition constitutes a failure.

### Test Scenarios

#### AgentKitAgentsOllama-OllamaCallMetadataChatClient-StampsACatalogObservation: The Observation Rides on the Response

**Tests**:

- `OllamaCallMetadataChatClient_GetResponse_StampsACatalogObservation_NeverAModelVersion`
- `OllamaCallMetadataChatClient_GetResponse_BareNameMatchesTheLatestTag`

Normal operation. The first serves a listing of two models with different digests and wraps a client
answering as `qwen3:8b`, and asserts the response carries, under the catalog-observation key, an
observation with the first model's name and digest — not the other model's — the clock's current time and
`FromCache` false, after exactly one listing, and that the model-version key is absent. The second serves
`llama3:latest` and wraps a client answering as the bare `llama3`, and asserts the digest is found, because a
bare name and its latest tag are the same model.

#### AgentKitAgentsOllama-OllamaCallMetadataChatClient-MakesNoLookupWithoutAReportedModel: A Requested Model Is Not an Answer

**Tests**:

- `OllamaCallMetadataChatClient_GetResponse_NoReportedModelId_MakesNoLookup`
- `OllamaCallMetadataChatClient_GetResponse_CallNCarriesOnlyCallNsObservation_IncludingWhenCallNNamesNoModel`

The first wraps a client whose answer names no model, over a server listing an installed model that the request and
the client's default both name, and asserts no listing was requested and no observation was stamped. The second
is the invariant that call N carries only an observation made for call N: one decorator makes a call whose answer
names the installed model, then one whose answer names none, then one that names it again, and asserts the first is
stamped with a fresh observation, the second carries none although the cache holds one, and the third is served
the cached observation marked as such, with a single listing in all.

#### AgentKitAgentsOllama-OllamaCallMetadataChatClient-CachesTheObservationForALifetime: One Listing per Lifetime

**Test**: `OllamaCallMetadataChatClient_GetResponse_CachedObservation_KeepsTheOriginalObservationTimeAndFromCacheTrue`

Boundary on time. With a one-minute lifetime and a clock under the test's control, a call and a second
call thirty seconds later are asserted to have caused one listing, the second's observation being marked
`FromCache` and carrying the first's observation time, and a third after the clock advanced two more minutes
is asserted to have caused a second listing and a fresh observation at the new time. A decorator that never
cached would fail the first assertion, one that never expired would fail the last, and one that restamped the
time would misreport the age of what it served.

#### AgentKitAgentsOllama-OllamaCallMetadataChatClient-MissingObservationIsNotReported: Silence Is Not an Invented Observation

**Tests**:

- `OllamaCallMetadataChatClient_GetResponse_LookupFails_IsNotReportedAndRetriedNextCall`
- `OllamaCallMetadataChatClient_GetResponse_ModelNotListed_IsNotReported`

Error paths. The first makes the server fail the first listing and asserts the call still returned its
answer with no observation, then that the next call — having found nothing cached — listed again
and stamped the observation, for two listings in all. The second wraps a client answering as a model the
server does not list and asserts no observation is added, rather than a guess.

#### AgentKitAgentsOllama-OllamaCallMetadataChatClient-CancelledLookupKeepsTheCompletedResponse: A Completed Turn Is Not Thrown Away

**Tests**:

- `OllamaCallMetadataChatClient_GetResponse_CancelledDuringTheLookup_ReturnsTheResponseWithoutAnObservation`
- `OllamaCallMetadataChatClient_GetResponse_CancelledBeforeOrDuringTheModelCall_Propagates`

Error paths on cancellation. The first has the server's listing cancel the caller's token while the lookup
runs, and asserts the call returned the completed answer with neither a catalog observation nor a model
version stamped, after one listing, and that nothing was cached from the cancelled lookup: the next call
listed again and stamped a fresh, not-cached observation. The second asserts cancellation that is already
requested before the call, and cancellation requested while the wrapped client is answering, both still
propagate `OperationCanceledException`, and that no listing was made for a call that never completed.

#### AgentKitAgentsOllama-OllamaCallMetadataChatClient-RefusesASeedOllamaCannotCarry: A Seed That Would Change Is Refused

**Tests**:

- `OllamaCallMetadataChatClient_GetResponse_Seed_IsRefusedWhenItDoesNotFitInt32`
- `OllamaCallMetadataChatClient_RawAndDecoratedCompositions_RejectOutOfRangeSeedsIdentically`

The first is a theory over six seeds. A small seed and both bounds of the 32-bit range are accepted, forwarded
unchanged and seen by the wrapped client with the same value. One above the range, one below it and the largest
64-bit value are each refused with `ArgumentOutOfRangeException` — the exception the option contract requires
for an out-of-limit value, naming the `Seed` option and carrying the seed — the wrapped client having received no
request, and the streaming path is asserted to refuse them as well, again with nothing forwarded. The bounds are
included so the refusal is no wider than the fault. The second prepares a seed one past the range against a
profile from `OllamaCallCapabilities.Create` and sends the same seed through the decorator, and asserts the two
exceptions have the same parameter name, value and message, so a raw and a decorated composition fail the same
way. This is the unit's own guard, exercised without the chat-client factory; it is not the first check on the
factory path.

#### AgentKitAgentsOllama-OllamaCallCapabilities-DeclaresTheWireLimits: The Profile Carries Ollama's Limits

**Test**: `OllamaCallCapabilities_Create_DeclaresTheGivenOptionsWithTheThirtyTwoBitSeedRange`

Builds a profile for the seed and temperature options with an output-token ceiling of 512 and a temperature
ceiling of 2, and asserts the provider is `ollama`, exactly the two options are supported, the seed range is
`int.MinValue` to `int.MaxValue` and the two ceilings are carried. Error paths: a missing option set is refused
with `ArgumentNullException`, and an output-token ceiling of zero and a negative temperature ceiling with
`ArgumentOutOfRangeException`.

#### AgentKitAgentsOllama-OllamaCallMetadataChatClient-RejectsInvalidArguments: Bad Composition Is Refused

**Test**: `OllamaCallMetadataChatClient_Constructor_RejectsBadArguments`

Error paths at composition: a missing inner client and a missing Ollama client are refused with
`ArgumentNullException`, and a digest lifetime of zero with `ArgumentOutOfRangeException`.
