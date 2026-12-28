## OllamaCallMetadataChatClient

![AgentKit Ollama Agents Structure](AgentKitAgentsOllamaView.svg)

The `OllamaCallMetadataChatClient` decorator reports what the Ollama model catalog said about the model
that answered each request and refuses a seed Ollama cannot carry, so a call recorded for audit carries
an observation of the model and runs with the seed it was asked for. The unit also holds
`OllamaCallCapabilities`, the helper that builds the capability profile of an Ollama composition.

### Purpose

A tag such as `qwen3:8b` is a moving name: the same tag can point at different weights after a pull,
so a call recorded only by tag cannot later be checked against the model that really answered it.
Ollama's local-model listing carries a content digest for each installed model, so when a response
reports its model this decorator looks that model up there and stamps a `ProviderCatalogObservation`
(the catalog's model name, its digest, the observation time and whether it came from the cache) on the
response under `ProviderCallMetadata.CatalogObservationKey` (`agentkit.catalog_observation`), where the
chat-client adapter reads it into the call metadata's catalog observation. The model's own description
endpoint (`/api/show`) carries no digest, which is why the listing is used.

**An observation, not a version.** A listing says only that, at observation time, this installed name had
this digest. It does not prove the call ran those weights, and a cached observation is weaker still, so
it is marked `FromCache` and keeps the time it was really observed. It is never stamped under the
model-version key, and a requested or default model name is never used to attribute the answer: a
response that reports no model gets no lookup and no observation.

**A missing observation is "not reported", never a failed call.** The observation is audit detail, and a
failure to read it must not fail the call it describes. If the lookup fails, or the listing does not
carry the model, nothing is stamped and the call goes on; the audit record then says nothing was
observed, which is true, rather than carrying an invented one. A caller's cancellation during the lookup
is likewise not a failed call once the model call has completed: the completed response is returned
without the observation, because an exception here would make the session repeat a turn that already ran.

**A seed outside the 32-bit range is refused.** The Ollama client this library uses (OllamaSharp
5.5.2) narrows the provider-neutral 64-bit seed to a 32-bit integer without a range check, which would
silently run the call with a different seed than the one recorded. A seed that does not fit is refused
with `ArgumentOutOfRangeException` before anything is forwarded, honoring the rule that an option is honored
or refused, never changed.

**This guard is defense in depth.** A host that composes through `ChatClientProviderSessionFactory`
(in AgentKitAgentsChatClient) with a profile from `OllamaCallCapabilities.Create` has an out-of-range seed
refused before any session is created, on every path (`CompleteAsync`, a session, with or without this
decorator). This guard remains for a host that wraps a raw client and calls it without that factory. It
refuses by preparing a call against its own seed-only Ollama profile, so a raw and a decorated
composition raise the identical exception; the packages do not reference each other, so the range
is stated here, once, and used by both.

Only whole-response requests are stamped; a streamed request passes through unchanged apart from the
seed check. Disposing the decorator disposes the client it wraps, as every delegating client does; the
Ollama client used for the lookup is the caller's and is never disposed here. The class is safe for
concurrent use.

### Data Model

- **`SeedGuard`** (`static ProviderCapabilities`) — A profile declaring only the seed, with the
  Ollama seed range, built by `OllamaCallCapabilities.Create`. Used only to refuse an out-of-range seed
  the way every other layer does.
- **`_api`** (`IOllamaApiClient`) — The client used to list the installed models. Invariant: not null;
  never disposed by this unit.
- **`_lifetime`** (`TimeSpan`) — How long a found observation is remembered. Invariant: positive; five
  minutes when the caller did not choose one.
- **`_timeProvider`** (`TimeProvider`) — The clock that ages the cache; the system clock unless one
  was supplied, so expiry is exercised without waiting.
- **`_observations`** (`ConcurrentDictionary<string, ProviderCatalogObservation>`) — Observations made
  so far, keyed by the tagged model name, compared without regard to case. Invariant: holds only an
  observation with a digest actually found; a failed or empty lookup adds nothing.

This cache is the only state the class holds, and it is **cross-call data by design**, not a fact of one
call: an entry is what the catalog said about an installed model name, kept for a stated lifetime so one
listing serves many calls, and a reused entry says so (`FromCache`, with its original time). It can never
make a call's response carry another call's facts, because an observation is stamped only on a response
that itself names the model the entry is keyed by; a response that names no model is returned unstamped
whatever the cache holds. The facts of a call itself (its model, finish reason, usage and the stamps) live
on that call's response and, beyond it, in the per-turn capture the chat-client adapter keeps.

### Key Methods

#### OllamaCallMetadataChatClient(IChatClient innerClient, IOllamaApiClient api, TimeSpan? digestLifetime, TimeProvider? timeProvider)

**Purpose:** Compose the decorator over the client the application already owns.

**Algorithm:** Delegate the inner client to the base, which rejects a null one. Reject a null `api` and
a lifetime that is given but zero or less. Record the client, the lifetime or its default, and the
clock or the system clock.

**Preconditions:** `innerClient` and `api` are not null; `digestLifetime`, when given, is positive.

**Postconditions:** A decorator that forwards to `innerClient`, owns it for disposal as the delegating
base defines, and has performed no I/O.

#### GetResponseAsync(IEnumerable&lt;ChatMessage&gt; messages, ChatOptions? options, CancellationToken cancellationToken)

**Purpose:** Forward a request and stamp a catalog observation of the reported model on the response.

**Algorithm:**

1. Refuse an unrepresentable seed (see `RefuseUnrepresentableSeed`), so nothing is forwarded.
2. Forward the request and await the response.
3. Take the model the response reports. When it names none, stamp nothing and make no lookup.
4. Observe that model (see `ObserveAsync`). When an observation is found, create the response's
   additional properties if absent and set the catalog-observation key to it. When the caller cancels
   during this optional lookup, the model call has already completed, so catch that cancellation, stamp
   nothing and return the completed response.
5. Return the response.

**Postconditions:** The response is the wrapped client's own, with the observation added when it was
found, and the model-version key untouched. Cancellation of the model call itself propagates.

#### GetStreamingResponseAsync(IEnumerable&lt;ChatMessage&gt; messages, ChatOptions? options, CancellationToken cancellationToken)

**Purpose:** Forward a streaming request, refusing a seed Ollama cannot carry.

**Algorithm:** Refuse an unrepresentable seed, then return the wrapped client's updates unchanged. The
refusal is raised when the method is called rather than when the sequence is enumerated, so nothing is
forwarded.

#### RefuseUnrepresentableSeed(ChatOptions? options)

**Purpose:** Refuse a seed that would be silently changed on its way to Ollama.

**Algorithm:** When the options carry a seed, prepare a call carrying only that seed against `SeedGuard`.
A seed below `int.MinValue` or above `int.MaxValue` makes preparation throw `ArgumentOutOfRangeException`
for the option `Seed` — the exception, parameter, value and message a capability profile declaring this
range raises anywhere else, so the option contract is one whichever layer refuses first. The bounds
themselves are accepted, so the refusal is no wider than the fault.

#### ObserveAsync(string model, CancellationToken cancellationToken)

**Purpose:** Observe an installed model in the catalog, from the cache or the server's listing.

**Algorithm:** Normalize the model name to its tagged form, so a bare name and its `latest` tag are the
same model — the helper `OllamaContextWindow` uses, so a name resolves the same way in both. Return a
remembered observation younger than the lifetime, marked as from the cache and keeping its original
observation time. Otherwise list the installed models, find the entry whose tagged name matches without
regard to case, and, when it carries a non-empty digest, remember an observation of it (the catalog's
name, the digest, the current time, not from the cache) and return it. Any failure other than
cancellation, a model the listing does not carry, and an entry with no digest all yield no observation,
and nothing is remembered.

**Postconditions:** An observation actually made, or null. Never an invented one.

#### OllamaCallCapabilities.Create(IEnumerable&lt;ProviderCallOption&gt; supported, int? maxOutputTokens, float? maxTemperature)

**Purpose:** Build the capability profile of an Ollama composition.

**Algorithm:** Build a `ProviderCapabilities` named `ollama` declaring the options given and limits
carrying the 32-bit seed range (`int.MinValue` to `int.MaxValue`) and the output-token and temperature
ceilings when given. The profile's own construction rejects a missing option set and a limit that is out
of range.

The supported set stays the host's declaration of what its configured backend and model honor; this
helper only adds what is true of Ollama's wire. Pass the profile to the chat-client session factory,
over a raw client or one wrapped in this decorator.

**Postconditions:** An immutable profile; no I/O.

### Error Handling

| Condition | Handling |
| --- | --- |
| Null inner client | `ArgumentNullException` from the delegating base, at composition |
| Null `api` | `ArgumentNullException`, at composition |
| Digest lifetime of zero or less | `ArgumentOutOfRangeException`, at composition |
| Seed outside the 32-bit range | `ArgumentOutOfRangeException` before anything is forwarded (defense in depth) |
| Listing fails, or the model is not listed or has no digest | No observation; the call succeeds; nothing cached |
| Cancellation during the model call | `OperationCanceledException` propagates |
| Cancellation of the optional lookup, after the model call | Completed response returned, unstamped; nothing cached |
| The wrapped client fails the request | Propagates unchanged |
| `Create` given no option set, or a limit out of range | `ArgumentNullException` or `ArgumentOutOfRangeException` |

The lookup failure is the one condition deliberately swallowed, because the observation describes the
call and must not fail it. Cancellation of the model call is never swallowed. Cancellation of the optional
lookup is absorbed only in `GetResponseAsync`, after the model call has completed: the caller's session would
otherwise see an exception for a turn that already ran and might repeat it, so the completed response is
returned without the observation. `ObserveAsync` itself still propagates cancellation, and the streaming path
has no optional observation to absorb.

### Dependencies

- **Microsoft.Extensions.AI.Abstractions** — supplies `IChatClient`, `ChatOptions`, `ChatResponse` and
  the delegating chat-client base this unit extends.
- **AgentKitCore** — supplies `ProviderCallMetadata.CatalogObservationKey`, the key the observation is
  stamped under and the chat-client adapter reads, `ProviderCatalogObservation`, the stamped value, and
  `ProviderCapabilities`, `ProviderCallOption`, `ProviderOptionLimits` and `ProviderCallOptions`, which
  the profile helper builds and the seed guard prepares against; see *AgentKitCore System Design*.
- **OllamaContextWindow** — supplies the tag-normalization helper; see *OllamaContextWindow Unit
  Design*.
- **OllamaSharp** — supplies the Ollama client interface and its installed-model listing
  (`ListLocalModelsAsync`); see *OllamaSharp Design*.

### Callers

An application composes this decorator around the Ollama chat client its calls run through, handing it
the same Ollama client for the lookup, and builds the capability profile it passes to the chat-client
session factory with `OllamaCallCapabilities.Create`. The chat-client adapter's session reads the stamped
observation into the metadata of the turn; see *ChatClientProviderSession Unit Design*. Within this
system nothing else calls it.
