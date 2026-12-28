## PromptSizeRecordingChatClient

![AgentKit ChatClient Agents Structure](AgentKitAgentsChatClientView.svg)

The `PromptSizeRecordingChatClient` class records the prompt size of each individual request a turn
makes, so occupancy is read from the last one rather than from the sum of them all.

### Purpose

`PromptSizeRecordingChatClient` exists because **a turn is not one request**. When the model calls
tools, the function-invoking layer answers them and asks again, as many times as the model keeps
calling tools, and the `ChatResponse` it finally returns carries usage *aggregated across every
request it made*. A turn with six tool calls therefore reports roughly six times the conversation.

Read as occupancy that figure is badly wrong, and wrong in the direction that does harm: a tool-using
agent — which is every agent this library exists for — would conclude its window was full on its
first turn, rotate on every turn after it, compact harder each time, and eventually discard history
to reclaim room it never occupied. That is precisely the failure the session engine exists to
prevent.

What a session actually needs is how much of the window the conversation occupies, and that is the
prompt of the **last** request the turn made: by then the tool calls and their results are part of
the conversation being sent. So this class sits underneath the function-invoking layer, where each
request is visible separately, and keeps the most recent figure.

The class derives from `DelegatingChatClient` and is internal: an application never constructs one.
`ChatClientProviderSessionFactory` builds it, one per session, and hands it to the session it
creates; see *ChatClientProviderSessionFactory Unit Design*. Instances are not safe for concurrent
use, because the figure they hold belongs to one conversation.

### Data Model

- **`LastPromptTokens`** (`long?`) — The prompt tokens the most recent request reported, or null
  when no request has reported any. Invariant: set only from a figure a request actually reported,
  never estimated, and never cleared by a request that reported nothing. It is cleared only by an
  explicit per-turn reset, `Forget()`, which the session calls before the turn begins — and the
  session's "the provider answered without reporting token usage" refusal, where the host required
  usage, depends on that clearing.
- **`LastModelId`** (`string?`) — The model identifier the most recent response named, or null.
- **`LastFinishReason`** (`ChatFinishReason?`) — The finish reason the most recent response reported,
  or null.
- **`LastModelVersion`** (`string?`) — The model version a decorator stamped on the most recent
  response under `agentkit.model_version`, or null.
- **`LastCatalogObservation`** (`ProviderCatalogObservation?`) — The catalog observation a decorator
  stamped on the most recent response under `agentkit.catalog_observation`, or null.
- **`TurnUsage`** (`ProviderTokenUsage`) — The input and output tokens the turn's requests consumed,
  summed over the requests since the last `Forget()`. A counter is reported only when every request of
  the turn reported it, and is null when no request was made, so a partial subtotal never looks like a
  total. Backed by the request count, the two running sums and an incomplete flag per counter.

The last four describe the **last raw response**, because the tool-invoking layer above this class
merges the responses of a turn and the last raw one is the truthful source for the call metadata a
turn reports. Unlike the prompt size, each is overwritten by every response — including with nothing
— so the facts describe one request and never a mixture of two, and each is cleared by `Forget()`
along with the prompt size so a turn can never report a fact left behind by the one before it. They
are recorded for whole responses only; a streamed response records the prompt size and nothing else,
and a streamed request clears all of them when it starts.
The turn usage is summed here, beneath the loop, because the loop treats a counter a request omitted as
zero and so cannot tell a total from a subtotal.

The class holds nothing else. It observes a conversation rather than participating in one.

### Key Methods

#### Forget()

**Purpose:** Discard everything recorded, so the next reading can only come from a request made after
this call.

**Algorithm:** Set `LastPromptTokens`, `LastModelId`, `LastFinishReason`, `LastModelVersion` and
`LastCatalogObservation` to null and reset the turn usage sums, request count and incomplete flags.

This is what makes the session's refusal mean *this turn* rather than *ever*. Without it the recorded
figure outlives the turn that produced it, and a provider that reports usage once and then stops
would hold occupancy frozen at that first reading — never reaching the rotation threshold again while
the conversation grew without limit behind it. Clearing at the start of a turn and clearing on every
request that reports nothing are the same rule at two scales: the figure is always the last request's.

**Preconditions:** None. The session calls it at the start of every turn, before any request is made.

**Postconditions:** `LastPromptTokens`, the last-response facts and the turn usage are cleared, so a
reading taken before the turn's first reporting request cannot be mistaken for this turn's.

#### GetResponseAsync(IEnumerable&lt;ChatMessage&gt; messages, ChatOptions? options, CancellationToken cancellationToken)

**Purpose:** Pass the request down and record what the answer reported about it.

**Algorithm:** Forward the request to the inner client and count it. Where the answer carries an
input-token count, record it as the most recent prompt size and add it to the turn's input sum;
otherwise mark the input counter incomplete. Do the same for the output-token count against the output
sum. Replace the last-response facts with the answer's model identifier, finish reason, stamped model
version (a non-blank string under the model-version key) and catalog observation (a
`ProviderCatalogObservation` under the catalog-observation key). Return the answer unchanged.

An answer reporting no usage clears the prompt size: occupancy is the last request's prompt, and an
earlier request's smaller figure is never left standing in for it. A tool-calling turn whose final
request reports nothing therefore ends with no recorded prompt size, which is the condition the session
records as not reported, or refuses and retires over where the host required usage. The last-response
facts behave the same way: they are replaced by every answer, so an answer that names nothing leaves
nothing.

**Preconditions:** None beyond those of the inner client.

**Postconditions:** The answer is returned exactly as the inner client produced it, the recorded
prompt size is this answer's own (null when it reported none), the last-response facts are those of
this answer, and the turn usage includes it.

#### GetStreamingResponseAsync(IEnumerable&lt;ChatMessage&gt; messages, ChatOptions? options, CancellationToken cancellationToken)

**Purpose:** Do the same for a streamed answer, which reports usage differently, recording occupancy only.

**Algorithm:** Forward the request and yield every update through unchanged. Clear every last-request
fact (`LastPromptTokens`, `LastModelId`, `LastFinishReason`, `LastModelVersion` and
`LastCatalogObservation`) when the request starts, then, where an update carries
usage content holding an input-token count, record it as the most recent prompt size. Nothing else is
recorded: the model, finish reason, revision, catalog observation and turn usage are facts of a whole
response, and a stream is not given any it did not state, so a streamed request never reports an
earlier request's identity facts.

A streaming provider reports usage as one more update in the sequence rather than on a response, so
the figure has to be taken from the stream. The updates are yielded on rather than collected, because
this class observes the exchange and must not change what a caller receives or when.

**Preconditions:** None beyond those of the inner client.

**Postconditions:** Every update the inner client produced reaches the caller, in order, and the
recorded figure is the most recent reported input-token count.

### Error Handling

| Condition | Handling |
| --- | --- |
| Inner client fails a request | The exception propagates unchanged |
| Answer reports no usage | The previously recorded prompt size is kept; the turn's counters are incomplete |
| No request has reported usage | The recorded figure remains null |
| Answer names no model or finish reason | The last-response facts become null |

Nothing is caught here. This class reports what a provider said and adds no failure mode of its own;
a request that failed reports nothing about a prompt, and a session reading an unchanged figure after
a failed turn is reading the last turn that succeeded.

### Dependencies

- **Microsoft.Extensions.AI.Abstractions** — supplies `DelegatingChatClient`, `IChatClient`,
  `ChatMessage`, `ChatOptions`, `ChatResponse`, `ChatResponseUpdate` and `UsageContent`; see
  *Microsoft.Extensions.AI.Abstractions Design*.

### Callers

`ChatClientProviderSessionFactory` constructs one per session and hands it to the session alongside
the pipeline built over it; see *ChatClientProviderSessionFactory Unit Design*.
`ChatClientProviderSession` calls `Forget()` at the start of every turn and reads `LastPromptTokens`
afterwards to answer for the window, and the last-response facts to build the turn's call metadata;
see *ChatClientProviderSession Unit Design*. Within this system
nothing else uses it, and being internal it is reachable from nowhere outside.
