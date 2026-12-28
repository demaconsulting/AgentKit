## OllamaCallMetadataChatClient

![AgentKit Ollama Agents Structure](AgentKitAgentsOllamaView.svg)

The `OllamaCallMetadataChatClient` decorator reports the digest of the Ollama model that answered each
request and refuses a seed Ollama cannot carry, so a call recorded for audit names the exact model and
runs with the seed it was asked for.

### Purpose

A tag such as `qwen3:8b` is a moving name: the same tag can point at different weights after a pull,
so a call recorded only by tag cannot later be checked against the model that really answered it.
Ollama's local-model listing carries a content digest for each installed model, so this decorator
looks the answering model up there and stamps the digest on the response under
`ProviderCallMetadata.ModelVersionKey` (`agentkit.model_version`), where the chat-client adapter reads
it into the call metadata's model version. The model's own description endpoint (`/api/show`) carries
no digest, which is why the listing is used.

**A missing digest is "not reported", never a failed call.** The digest is audit detail, and a failure
to read it must not fail the call it describes. If the lookup fails, or the listing does not carry the
model, nothing is stamped and the call goes on; the audit record then says the version was not
reported, which is true, rather than carrying an invented one.

**A seed outside the 32-bit range is refused.** The Ollama client this library uses (OllamaSharp
5.5.2) narrows the provider-neutral 64-bit seed to a 32-bit integer without a range check, which would
silently run the call with a different seed than the one recorded. A seed that does not fit is refused
with `ArgumentOutOfRangeException` before anything is forwarded, honoring the rule that an option is honored
or refused, never changed.

**This guard is defense in depth.** `ChatClientProviderSessionFactory` (in AgentKitAgentsChatClient) declares the
same 32-bit seed range for a client whose metadata names the provider `ollama` and refuses an out-of-range seed
with `ArgumentOutOfRangeException` before any session is created, on every path (`CompleteAsync`, a session, with or
without this decorator). This guard remains for a host that wraps a raw client and calls it without that factory.
The two ranges are intentionally duplicated, because the packages do not reference each other and so cannot share the
constant; each is tested.

Only whole-response requests are stamped; a streamed request passes through unchanged apart from the
seed check. Disposing the decorator disposes the client it wraps, as every delegating client does; the
Ollama client used for the lookup is the caller's and is never disposed here. The class is safe for
concurrent use.

### Data Model

- **`_api`** (`IOllamaApiClient`) — The client used to list the installed models. Invariant: not null;
  never disposed by this unit.
- **`_lifetime`** (`TimeSpan`) — How long a found digest is remembered. Invariant: positive; five
  minutes when the caller did not choose one.
- **`_timeProvider`** (`TimeProvider`) — The clock that ages the cache; the system clock unless one
  was supplied, so expiry is exercised without waiting.
- **`_digests`** (`ConcurrentDictionary<string, (string Digest, DateTimeOffset ReadAt)>`) — Digests
  found so far, keyed by the tagged model name, compared without regard to case. Invariant: holds only
  a digest actually found; a failed or empty lookup adds nothing.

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

**Purpose:** Forward a request and stamp the answering model's digest on the response.

**Algorithm:**

1. Refuse an unrepresentable seed (see `RefuseUnrepresentableSeed`), so nothing is forwarded.
2. Forward the request and await the response.
3. Take the model that answered: the response's model identifier, else the request's, else the
   client's default model identifier. When none is named, stamp nothing.
4. Find the digest for that model (see `FindDigestAsync`). When one is found, create the response's
   additional properties if absent and set the model-version key to the digest.
5. Return the response.

**Postconditions:** The response is the wrapped client's own, with the digest added when it was found.

#### GetStreamingResponseAsync(IEnumerable&lt;ChatMessage&gt; messages, ChatOptions? options, CancellationToken cancellationToken)

**Purpose:** Forward a streaming request, refusing a seed Ollama cannot carry.

**Algorithm:** Refuse an unrepresentable seed, then return the wrapped client's updates unchanged. The
refusal is raised when the method is called rather than when the sequence is enumerated, so nothing is
forwarded.

#### RefuseUnrepresentableSeed(ChatOptions? options)

**Purpose:** Refuse a seed that would be silently changed on its way to Ollama.

**Algorithm:** When the options carry a seed below `int.MinValue` or above `int.MaxValue`, throw
`ArgumentOutOfRangeException` — the exception, parameter (`options`) and wording the chat-client session
factory's declared range raises, so the option contract is one whichever layer refuses first — stating
the accepted range and that nothing was sent. The bounds themselves are accepted, so the refusal is no
wider than the fault.

#### FindDigestAsync(string model, CancellationToken cancellationToken)

**Purpose:** Find the digest of an installed model, from the cache or the server's listing.

**Algorithm:** Normalize the model name to its tagged form, so a bare name and its `latest` tag are the
same model — the helper `OllamaContextWindow` uses, so a name resolves the same way in both. Return a
cached digest younger than the lifetime. Otherwise list the installed models, find the entry whose
tagged name matches without regard to case, and, when it carries a non-empty digest, cache it with the
time it was read and return it. Any failure other than cancellation, a model the listing does not
carry, and an entry with no digest all yield no digest, and nothing is cached.

**Postconditions:** A digest actually found, or null. Never an invented one.

### Error Handling

| Condition | Handling |
| --- | --- |
| Null inner client | `ArgumentNullException` from the delegating base, at composition |
| Null `api` | `ArgumentNullException`, at composition |
| Digest lifetime of zero or less | `ArgumentOutOfRangeException`, at composition |
| Seed outside the 32-bit range | `ArgumentOutOfRangeException` before anything is forwarded (defense in depth) |
| Listing fails, or the model is not listed or has no digest | Version not reported; the call succeeds; nothing cached |
| Cancellation during the lookup | `OperationCanceledException` propagates |
| The wrapped client fails the request | Propagates unchanged |

The lookup failure is the one condition deliberately swallowed, because the digest describes the call
and must not fail it. Cancellation is not a failure of the lookup and is never swallowed.

### Dependencies

- **Microsoft.Extensions.AI.Abstractions** — supplies `IChatClient`, `ChatOptions`, `ChatResponse` and
  the delegating chat-client base this unit extends.
- **AgentKitCore** — supplies `ProviderCallMetadata.ModelVersionKey`, the key the digest is stamped
  under and the chat-client adapter reads; see *AgentKitCore System Design*.
- **OllamaContextWindow** — supplies the tag-normalization helper; see *OllamaContextWindow Unit
  Design*.
- **OllamaSharp** — supplies the Ollama client interface and its installed-model listing
  (`ListLocalModelsAsync`); see *OllamaSharp Design*.

### Callers

An application composes this decorator around the Ollama chat client its calls run through, handing it
the same Ollama client for the lookup. The chat-client adapter's session reads the stamped version into
the metadata of the turn; see *ChatClientProviderSession Unit Design*. Within this system nothing
else calls it.
