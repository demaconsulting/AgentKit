## ProviderCallMetadata

![AgentKit Core Structure](AgentKitCoreView.svg)

The `ProviderCallMetadata` unit holds the record of what one call to a provider did, so the call can be
audited. It comprises the `ProviderCallMetadata` record, `ProviderTokenUsage`, the `ProviderFinishReason`
enumeration and the `StructuredOutputMode` enumeration.

### Purpose

**Explicitly not reported, never guessed.** Every adapter fills in what its provider reveals and leaves the
rest as a stated absence: a null identifier, `ProviderTokenUsage.NotReported` or
`ProviderFinishReason.NotReported`. Nothing is estimated or defaulted to look plausible, so an auditor can
tell what the provider said from what it did not. For the same reason token figures are nullable rather than
zero: "the provider did not say" and "none were used" are different facts.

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

`ProviderFinishReason` — `NotReported`, `Stop`, `Length`, `ContentFilter`, `ToolCalls`, `Error` or `Other`.

`StructuredOutputMode` — `None` (no structured output asked for), `Prompt` (the schema was stated in the
instructions and the reply validated by this library) or `Native` (the provider was asked to enforce the
schema, and the reply was validated by this library as well).

`ProviderCallMetadata` — a sealed record:

- **`Provider`** (`string`, required) — The provider that served the call, such as `ollama`.
- **`ModelId`** (`string?`) — The model that served the call, or null when the provider did not say.
- **`ModelVersion`** (`string?`) — The model's version or digest where revealed.
- **`RuntimeVersion`** (`string?`) — The version of the runtime that served the call, where there is one.
- **`Usage`** (`ProviderTokenUsage`) — Not reported by default; for a tool-using turn, the turn's total.
- **`FinishReason`** (`ProviderFinishReason`) — Not reported by default.
- **`RawFinishReason`** (`string?`) — The provider's own string when the reason is `Other`.
- **`StartedAt`** (`DateTimeOffset`) and **`Duration`** (`TimeSpan`) — When the call started and how long it
  took.
- **`EffectiveOptions`** (`ProviderCallOptions`) — The options the call actually ran with, after any default
  the adapter applied; `ProviderCallOptions.Default` by default.
- **`StructuredOutput`** (`StructuredOutputMode`) — `None` by default.
- **`ModelVersionKey`** (`const string`) — `agentkit.model_version`, the key under which a chat-client
  decorator stamps the model version on `ChatResponse.AdditionalProperties` for an adapter to report.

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

**Postconditions:** A record whose `ModelId`, `ModelVersion`, `RuntimeVersion` and `RawFinishReason` are null,
whose usage and finish reason are not reported, whose structured-output mode is `None`, and whose effective
options are the default instance.

### Error Handling

| Condition | Handling |
| --- | --- |
| A blank provider name given to `Unreported` | `ArgumentException` propagates |
| A record built without a `Provider` | The compiler refuses it: the member is required |

### Dependencies

- **ProviderCallOptions** — `EffectiveOptions` is a `ProviderCallOptions`; see *ProviderCallOptions Unit
  Design*.

### Callers

- **ProviderSession** — `ProviderTurn` carries the record as its `Metadata`, never null, and supplies the
  unreported record when an adapter gives none; see *ProviderSession Unit Design*.
- **InMemoryProviderSession** — stamps a record with real timing when a responder gives none; see
  *InMemoryProviderSession Unit Design*.
- **ProviderCompletion** — records the structured-output mode on each attempt's metadata and returns the
  record with the result; see *ProviderCompletion Unit Design*.
- **Provider adapters** — fill in the record from what their provider reveals.
