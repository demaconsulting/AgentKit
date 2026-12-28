## ProviderCallMetadata

![AgentKit Core Structure](AgentKitCoreView.svg)

The `ProviderCallMetadata` unit holds the record of what one call to a provider did, so the call can be
audited. It comprises the `ProviderCallMetadata` record, `ProviderTokenUsage`, `ProviderCatalogObservation`
and the `StructuredOutputMode` enumeration.

### Purpose

**Explicitly not reported, never guessed.** Every adapter fills in what its provider reveals and leaves the
rest as a stated absence: a null identifier, a null finish reason, null timing or `ProviderTokenUsage.NotReported`.
Nothing is estimated or defaulted to look plausible, so an auditor can tell what the provider said from what it
did not. For the same reason token figures are nullable rather than zero: "the provider did not say" and "none
were used" are different facts.

**Each fact keeps its provenance.** The model the host requested, the model that answered, a genuinely
reported revision, the model a runtime selected for the session and a catalog observation are separate
fields, and none is substituted for another. The answering model is filled only from call-level evidence;
never from the request, a configured default, the session selection, an earlier call or a catalog. A dated or
different model name is not a version.

**A total is complete or not reported.** For a call that makes several requests, a token figure is the total
across all of them and is null when any one request did not report it, so a partial subtotal never looks like
a complete total.

**The record carries no message text.** It has no member for the input, the instructions or the reply. It
describes the call, not its content, so it can be logged, stored with a result, or returned to a caller
without carrying untrusted text with it.

**The API is 0.x.** Members may be added in a later 0.x release; nothing here is a stable 1.0 contract.

### Data Model

`ProviderTokenUsage` — a read-only record struct:

- **`InputTokens`** (`long?`) — The prompt tokens, or null when not reported.
- **`OutputTokens`** (`long?`) — The generated tokens, or null when not reported.
- **`NotReported`** — The default value, with both figures null.
- **`IsReported`** (`bool`) — True when at least one figure is reported. A reported zero counts.

`StructuredOutputMode` — `None` (no structured output asked for), `Prompt` (the schema was stated in the
instructions and the reply validated by this library) or `Native` (a native JSON-schema request was sent and
the reply was validated by this library as well; the mode records what was requested, not an attestation that
the backend enforced it).

`ProviderCatalogObservation` — a sealed record of what a model catalog said at one moment: **`ModelId`** (the
catalog's name for the model), **`Digest`**, **`ObservedAt`** (the original reading time, for a cached
observation) and **`FromCache`**. A listing says only that, at observation time, an installed model name had
this digest; it does not prove that a call used those weights.

`ProviderCallMetadata` — a sealed record:

- **`Provider`** (`string`, required) — The provider integration that served the call, such as `ollama`.
- **`RequestedModelId`** (`string?`) — The model the host explicitly selected, or null.
- **`ModelId`** (`string?`) — The model that call-level evidence identified as answering, as reported, or null.
- **`ModelVersion`** (`string?`) — A revision or digest explicitly reported for the answering call, or null.
- **`SessionSelectedModelId`** (`string?`) — The model the runtime reported as selected for the session; not
  evidence of which model answered a call.
- **`RuntimeVersion`** (`string?`) — The version of the runtime, from its status or events, where there is one.
- **`CatalogObservation`** (`ProviderCatalogObservation?`) — A separately identified catalog observation.
- **`Usage`** (`ProviderTokenUsage`) — Not reported by default; for a multi-request call, the complete total or
  not reported.
- **`FinishReason`** (`ChatFinishReason?`) — Why the reply ended, as the provider reported it, an unknown
  reason preserved; null when none was reported.
- **`StartedAt`** (`DateTimeOffset?`) and **`Duration`** (`TimeSpan?`) — When the call started and how long it
  took; null when unknown.
- **`RequestedOptions`** (`ProviderCallOptions?`) — The caller's request snapshot; null when the adapter records
  none.
- **`SentOptions`** (`ProviderCallOptions?`) — The settings the adapter put on the request after any default it
  applied; what was sent, not an independently reported backend configuration.
- **`ConfiguredSessionMaxAiCredits`** (`double?`) — The AI-credit ceiling configured when the session was
  created, cumulative over the session including correction attempts; null when AgentKit configured none
  (which does not mean unlimited).
- **`StructuredOutput`** (`StructuredOutputMode`) — `None` by default.
- **`ModelVersionKey`** (`const string`) — `agentkit.model_version`, the key under which a chat-client
  decorator stamps a genuinely reported revision on `ChatResponse.AdditionalProperties`.
- **`CatalogObservationKey`** (`const string`) — `agentkit.catalog_observation`, the key under which a
  decorator stamps a `ProviderCatalogObservation`; distinct from the revision key.

The record is immutable; a `with` expression produces a changed copy, which is how the completion API stamps
the structured-output mode onto a turn's metadata.

### Key Methods

#### ProviderTokenUsage.IsReported

**Purpose:** Tell a reported figure from an absent one.

**Algorithm:** True when either figure is non-null. A figure of zero is reported, so
`new ProviderTokenUsage(0, 0)` is distinct from `NotReported`, and equality compares the figures.

#### ProviderCallMetadata.Unreported(string provider)

**Purpose:** Describe a call for an adapter that reports nothing about it.

**Algorithm:** Reject a blank provider name; return a record carrying it, with every optional member left at
its explicit not-reported default. The default provider name is `unknown`.

**Postconditions:** A record whose model, version, session-selected model, runtime version, catalog
observation, finish reason, timing, options and session credit ceiling are null, whose usage is not reported,
and whose structured-output mode is `None`.

### Error Handling

| Condition | Handling |
| --- | --- |
| A blank provider name given to `Unreported` | `ArgumentException` propagates |
| A record built without a `Provider` | The compiler refuses it: the member is required |

### Dependencies

- **ProviderCallOptions** — `RequestedOptions` and `SentOptions` are `ProviderCallOptions`; see
  *ProviderCallOptions Unit Design*.
- **Microsoft.Extensions.AI.Abstractions** — Supplies `ChatFinishReason`.

### Callers

- **ProviderSession** — `ProviderTurn` carries the record as its `Metadata`, never null, and supplies the
  unreported record when an adapter gives none; see *ProviderSession Unit Design*.
- **InMemoryProviderSession** — stamps a record with real timing when a responder gives none; see
  *InMemoryProviderSession Unit Design*.
- **ProviderCompletion** — records the structured-output mode on each attempt's metadata and returns the
  record with the result; see *ProviderCompletion Unit Design*.
- **Provider adapters** — fill in the record from what their provider reveals.
