## OllamaCallMetadataChatClient Unit Verification Design

This document describes the unit-level verification strategy for the `OllamaCallMetadataChatClient`
decorator.

### Verification Approach

The decorator's whole job is what it adds to a response and what it refuses before forwarding, so the
tests are built around two doubles. The wrapped chat client is a hand-written `IChatClient` that
contacts nothing, answers "ok" under a chosen model name, and keeps the options of every request it
received, which is exactly what the seed assertions need. The installed-model listing is the real
`OllamaApiClient` running over a stub HTTP handler that serves the `/api/tags` payload shape Ollama
sends — name, model, modified time, size, **digest** and details — and counts, and on demand fails,
the listings it is asked for. Using the real client rather than a hand-written `IOllamaApiClient` means
the digest is read from the payload shape the server actually sends, so the test asserts OllamaSharp's
mapping rather than this project's belief about it.

The cache is exercised without waiting by a hand-written clock the test advances, and the lifetime is
chosen short so a single advance crosses it. Streaming is verified only for the seed guard, because
that is the only behavior the decorator adds to a stream; the pass-through of updates is the delegating
base's, not this unit's.

**What is out of automated scope, stated honestly.** A run against a live Ollama server is not
automated: the stub serves the payload shape as Ollama documents it, so a future Ollama that moved the
digest would not be detected until the payload was re-captured. That OllamaSharp narrows an out-of-range
seed without a check is a fact about version 5.5.2 recorded in the unit design; what the tests prove is
that this unit refuses such a seed before anything is forwarded. The unit's refusal is defense in depth: the
chat-client package's session factory declares the same 32-bit range for a client reporting the provider
`ollama` and refuses an out-of-range seed first, before any session exists, with or without this decorator; that
is verified in the chat-client package, and the two ranges are duplicated on purpose because the packages do not
reference each other.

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
explicitly asserted. Any response answered by an installed model that carries no digest or another
model's, any second listing inside the digest lifetime, any listing not repeated after it, any bare
model name that fails to match its latest tag, any failed lookup that fails the call, is cached or is
reported as a version, any model absent from the listing that is given a digest, any seed outside the
32-bit range forwarded or any seed inside it altered, any streamed request that forwards an
out-of-range seed, and any invalid argument accepted at composition constitutes a failure.

### Test Scenarios

#### AgentKitAgentsOllama-OllamaCallMetadataChatClient-StampsTheAnsweringModelsDigest: The Digest Rides on the Response

**Tests**:

- `OllamaCallMetadataChatClient_GetResponse_StampsTheDigestOfTheAnsweringModel`
- `OllamaCallMetadataChatClient_GetResponse_BareNameMatchesTheLatestTag`

Normal operation. The first serves a listing of two models with different digests and wraps a client
answering as `qwen3:8b`, and asserts the response carries the first model's digest under the documented
model-version key — not the other model's — after exactly one listing. The second serves `llama3:latest`
and wraps a client answering as the bare `llama3`, and asserts the digest is found, because a bare name
and its latest tag are the same model.

#### AgentKitAgentsOllama-OllamaCallMetadataChatClient-CachesTheDigestForALifetime: One Listing per Lifetime

**Test**: `OllamaCallMetadataChatClient_GetResponse_CachesTheDigestUntilItExpires`

Boundary on time. With a one-minute lifetime and a clock under the test's control, two calls inside the
lifetime are asserted to have caused one listing, and a third after the clock advanced two minutes is
asserted to have caused a second. A decorator that never cached would fail the first assertion, and one
that never expired would fail the second.

#### AgentKitAgentsOllama-OllamaCallMetadataChatClient-MissingDigestIsNotReported: Silence Is Not an Invented Version

**Tests**:

- `OllamaCallMetadataChatClient_GetResponse_LookupFails_IsNotReportedAndRetriedNextCall`
- `OllamaCallMetadataChatClient_GetResponse_ModelNotListed_IsNotReported`

Error paths. The first makes the server fail the first listing and asserts the call still returned its
answer with no version property, then that the next call — having found nothing cached — listed again
and stamped the digest, for two listings in all. The second wraps a client answering as a model the
server does not list and asserts no version property is added, rather than a guess.

#### AgentKitAgentsOllama-OllamaCallMetadataChatClient-RefusesASeedOllamaCannotCarry: A Seed That Would Change Is Refused

**Test**: `OllamaCallMetadataChatClient_GetResponse_Seed_IsRefusedWhenItDoesNotFitInt32`

A theory over six seeds. A small seed and both bounds of the 32-bit range are accepted, forwarded unchanged and seen by
the wrapped client with the same value. One above the range, one below it and the largest 64-bit value are each refused
with `ArgumentOutOfRangeException` — the exception the option contract requires for an out-of-limit value, naming the
`options` parameter and carrying the seed — the wrapped client having received no request, and the streaming path is
asserted to refuse them as well, again with nothing forwarded. The bounds are included so the refusal is no wider than
the fault. This is the unit's own guard, exercised without the chat-client factory; it is not the first check on the
factory path.

#### AgentKitAgentsOllama-OllamaCallMetadataChatClient-RejectsInvalidArguments: Bad Composition Is Refused

**Test**: `OllamaCallMetadataChatClient_Constructor_RejectsBadArguments`

Error paths at composition: a missing inner client and a missing Ollama client are refused with
`ArgumentNullException`, and a digest lifetime of zero with `ArgumentOutOfRangeException`.
