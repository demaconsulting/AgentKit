## RequestFactRecordingChatClient

![AgentKit ChatClient Agents Structure](AgentKitAgentsChatClientView.svg)

The `RequestFactRecordingChatClient` class records the facts each individual request of a turn reports,
into a per-turn capture that travels with the call, so occupancy is read from the last request and a
call's metadata contains only that call's facts.

### Purpose

`RequestFactRecordingChatClient` exists because **a turn is not one request**. When the model calls
tools, the function-invoking layer answers them and asks again, as many times as the model keeps
calling tools, and the `ChatResponse` it finally returns *merges* every request it made: usage is
summed (a request that reported nothing counts as zero) and the model, finish reason and properties
are those of whichever response the merge kept. A turn with six tool calls therefore reports roughly
six times the conversation, a total that may understate what was consumed, and an identity that may be
another request's.

Read as occupancy the summed figure is badly wrong, and wrong in the direction that does harm: a
tool-using agent — which is every agent this library exists for — would conclude its window was full on
its first turn, rotate on every turn after it, compact harder each time, and eventually discard history
to reclaim room it never occupied. What a session needs is the prompt of the **last** request the turn
made, by which time the tool calls and their results are part of the conversation being sent. So
something beneath the function-invoking layer has to see each request separately.

**Facts travel with the call and cannot outlive it.** The facts of one request must never reach the
next call: a model name from an earlier call in a later call's audit record, an earlier prompt size
standing in for a later call's occupancy, or a provider that reports usage once and then stops holding
occupancy frozen forever. The design that rules this out is that the class has **no state**:

- The session creates a `TurnCapture` for each send and passes it down in
  `ChatOptions.AdditionalProperties` under `TurnCapture.Key`.
- This class, for each request that reaches it, builds a `RequestFacts` record from *that* response or
  stream alone and appends it to the capture found in *that* request's options. A request whose options
  carry no capture records nothing.
- The session reads the capture when the call completes, and drops it.

Nothing is held between requests or calls, so there is nothing to clear and nothing that can be
forgotten to be cleared. The alternative this replaced kept "last request" fields on the decorator and
reset them at the start of each turn; every new kind of fact, and every streaming path, needed its own
clearing, and the failures were exactly the ones where a clear was missed. Carrying the facts in an object
that is created per call makes the correct lifetime the only lifetime.

**The capture travels in the options because they are what every layer passes down.** The
tool-calling loop reuses one options object for the requests of a turn and may copy it as it goes; a
copy keeps the additional properties, so each request reaches this class carrying the same capture
(a test through the real loop pins that). The capture is never sent to a provider: this class forwards
a copy of the options without the key (and the caller's options untouched, since the loop reuses
them), so no layer beneath it, and no provider, can see or serialize it. The class sits directly above
the client the application supplied, or above the model-settings decorator when a selection is
supplied, so everything beneath it is outside this library's control, which is why the key is removed
here rather than trusted to be ignored there.

The class derives from `DelegatingChatClient` and is internal: an application never constructs one.
`ChatClientProviderSessionFactory` builds it once, as part of the pipeline every session shares.

### Data Model

- **`RequestFacts`** (`record`) — What one request reported about itself: `InputTokens` (`long?`),
  `OutputTokens` (`long?`), `ModelId` (`string?`), `FinishReason` (`ChatFinishReason?`),
  `ModelVersion` (`string?`) and `CatalogObservation` (`ProviderCatalogObservation?`). Invariant:
  immutable, and each member is null unless that request stated it; nothing is estimated, defaulted or
  taken from another request.
- **`TurnCapture`** (`class`) — The ordered `RequestFacts` of every request one turn made.
  - `Key` (`const string`, `agentkit.turn_capture`) — the additional-properties key it travels under.
  - `Requests` — the records, oldest first; `LastRequest` — the last, or null when none was made.
  - `Usage` (`ProviderTokenUsage`) — the input and output tokens the turn consumed, each the sum over
    the requests and reported only when *every* request reported it, null when none was made, so a
    partial subtotal never looks like a total.
  - `Add(RequestFacts)` — appends a record.
  Invariant: created by the session for one send and dropped after it; not safe for concurrent use,
  because a turn's requests are sequential.

The record is built from the response's own members — `Usage`, `ModelId`, `FinishReason` and the
stamped keys `agentkit.model_version` (a non-blank string) and `agentkit.catalog_observation` (a
`ProviderCatalogObservation`) in `AdditionalProperties`. The stamped keys are written by the layers
beneath this class (the Ollama call-metadata decorator, for one) on whole responses only.

### Key Methods

#### GetResponseAsync(IEnumerable&lt;ChatMessage&gt; messages, ChatOptions? options, CancellationToken cancellationToken)

**Purpose:** Pass the request down and record what the answer reported about it.

**Algorithm:** Separate the capture from the options (see *Detach*), forward the request to the inner
client with the options as separated, and, when there is a capture, append one `RequestFacts` built from
the answer: its input and output token counts, model identifier, finish reason, the model version
(a non-blank string under the model-version key) and the catalog observation (a
`ProviderCatalogObservation` under the catalog-observation key), each null when the answer did not state
it. Return the answer unchanged.

An answer reporting nothing yields a record of nulls: the record is the last request's, and an earlier
request's figures are never left standing in for it. A tool-calling turn whose final request reports
nothing therefore ends with a last record holding no input tokens, which is the condition the session
records as not reported, or refuses and retires over where the host required usage.

**Preconditions:** None beyond those of the inner client.

**Postconditions:** The answer is returned exactly as the inner client produced it; when the request
carried a capture, it holds one more record, that of this answer alone.

#### GetStreamingResponseAsync(IEnumerable&lt;ChatMessage&gt; messages, ChatOptions? options, CancellationToken cancellationToken)

**Purpose:** Do the same for a streamed answer, which reports its facts differently.

**Algorithm:** Separate the capture from the options, forward the request, and yield every update
through unchanged while keeping what the stream states: the **sum** of the input and of the output
token counts of its `UsageContent` items (null for a counter no item stated), and the **last** model
identifier and finish reason its updates named. When the stream ends — normally, by failure, or because
the consumer stopped reading — append one `RequestFacts` holding them, with no model version or catalog
observation, because decorators stamp whole responses only and a stream is not given a fact it did not
state.

A streaming provider reports usage as one more update in the sequence rather than on a response, so
the figure has to be taken from the stream. It is summed because that is how the library's own
aggregation of updates counts it, which reads correctly a provider that reports input tokens at the
start and output tokens at the end. The record is appended however the stream ended so that a stream
the consumer abandoned is still the turn's last request, rather than leaving an earlier request
standing in for it. The updates are yielded on rather than collected, because this class observes the
exchange and must not change what a caller receives or when.

**Preconditions:** None beyond those of the inner client.

**Postconditions:** Every update the inner client produced reaches the caller, in order, and the
capture, when there was one, holds the record of this stream alone.

#### Detach(ChatOptions? options) (private)

**Purpose:** Take the capture out of the options and give the layers beneath options that do not
carry it.

**Algorithm:** When the options hold the capture key, return the capture (null when the value is not a
`TurnCapture`) and a copy of the options without the key, with the additional properties set to null
when nothing else remains in them. Otherwise return no capture and the very options that arrived,
including null.

The copy, rather than removing the key in place, matters: the function-invoking loop reuses one options
object for every request of a turn, and a key removed from it would leave the next request with no
capture.

### Error Handling

| Condition | Handling |
| --- | --- |
| Inner client fails a request | The exception propagates unchanged; a failed non-streamed request appends nothing |
| Answer reports no usage, model or finish reason | A record with those members null is appended |
| Request carries no capture | Nothing is recorded; the request is forwarded with its own options |
| Stream fails or is abandoned | What the stream had stated is appended; a failure still propagates |

Nothing is caught here. This class reports what a provider said and adds no failure mode of its own;
a turn whose request failed is discarded by the session with its capture.

### Dependencies

- **AgentKitCore** — supplies `ProviderTokenUsage`, `ProviderCatalogObservation` and the
  `ProviderCallMetadata` keys the stamped facts are read from; see *ProviderCallMetadata Unit Design*.
- **Microsoft.Extensions.AI.Abstractions** — supplies `DelegatingChatClient`, `IChatClient`,
  `ChatMessage`, `ChatOptions`, `ChatResponse`, `ChatResponseUpdate` and `UsageContent`; see
  *Microsoft.Extensions.AI.Abstractions Design*.

### Callers

`ChatClientProviderSessionFactory` constructs one as part of the pipeline every session shares, directly
above the client the application supplied; see *ChatClientProviderSessionFactory Unit Design*.
`ChatClientProviderSession` creates the capture for each send, puts it in the request options and reads
it when the call completes, for the call metadata, the usage requirement and the occupancy; see
*ChatClientProviderSession Unit Design*. Within this system nothing else uses it, and being internal it
is reachable from nowhere outside.
