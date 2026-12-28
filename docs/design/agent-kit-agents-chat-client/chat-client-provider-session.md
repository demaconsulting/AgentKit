## ChatClientProviderSession

![AgentKit ChatClient Agents Structure](AgentKitAgentsChatClientView.svg)

The `ChatClientProviderSession` class carries one AgentKit Core session over any
`Microsoft.Extensions.AI` `IChatClient`, for providers that hold no conversation of their own.

### Purpose

`ChatClientProviderSession` is the one implementation serving the whole stateless provider family.
Ollama, OpenAI and AI Foundry all reach this library as an `IChatClient`, and none of them keeps the
conversation: every turn sends the whole message list again. Seeding a session is therefore starting
a list, and releasing one is forgetting it. Writing that once means the mapping between this
library's transcript entries and chat messages — the part most likely to rot, because tool-calling
shapes differ between providers — exists in a single place.

It is also where the session engine's one token question is answered. The engine holds no token
arithmetic: it asks how full the session is and out of how much, and believes the answer. This class
answers with the size of the **last prompt the provider was actually sent**, taken against the window
it was given at construction.

That is deliberately not the input-token count on the `ChatResponse` a turn returns. A tool-using
turn is several requests — the tool-calling loop answers a call and asks again — and the response it
finally returns carries usage summed across all of them. Read as occupancy that figure is wrong in
the direction that does harm: a tool-using agent would conclude its window was full on its first turn
and rotate on every turn after it. The prompt of the last request is the conversation, because by
then the calls and their results are part of what is being sent; a `PromptSizeRecordingChatClient`
installed beneath the loop sees each request separately and holds that figure. See
*PromptSizeRecordingChatClient Unit Design*.

**Usage is required for a finite window.** A session with a window can compact only by reading how full it
is from the provider's usage, so the factory requires usage by default whenever it was given a window. A
turn the provider answers without reporting any is refused, on the first turn, with an error naming
`requireUsage` and `windowTokens`, and the session is retired because the provider has already completed that
turn (see the send algorithm below), rather than
leaving a session that silently never rotates; nothing is estimated. Usage stays optional for a session
with no window, which has nothing to compact, and for a host that explicitly builds the factory with
`requireUsage: false`: the turn then stands, with usage recorded as not reported on the call metadata and
the occupancy at zero, so a session over it **never rotates**, because compaction cannot happen without
usage. The window is optional too: with none, the session reports a window no conversation can fill, which
is what a single, tool-free call wants.

**Per-call options are honored or refused, never ignored.** `SendAsync` takes `ProviderCallOptions`
and prepares them against `Capabilities`, the profile the host declared on the factory: an option the
profile does not declare, an invalid value, or a value outside its limits (a seed beyond the backend's
range, say) is refused before a request is made. The accepted options are forwarded through
`ChatOptions`. A one-shot call through `ProviderCompletionExtensions` is refused earlier still, from the
same declaration on the factory, before this session is created. The adapter cannot verify that an
arbitrary client applied what it was handed — the host that knows its client declares the profile — and
infers nothing from the client's name. Every turn returns metadata that names the provider, the model
requested, the model that answered, any genuine model version, any catalog observation, the usage, the
finish reason, the timing and the options requested and sent, reporting anything the provider did not
reveal as not reported.

**A session built with no tools sends no tool definition.** Its request options never carry
`ChatOptions.Tools`, even when other options are set, so a call over untrusted text offers the model
nothing to call.

The class implements `IProviderSession`. Instances are not safe for concurrent use, consistent with
that contract: one session serves one conversation, and turns within a conversation are sequential
by nature.

**Construction is internal.** An application obtains a session from
`ChatClientProviderSessionFactory`, which builds the pipeline the session runs on and hands both the
pipeline and the recorder within it to the constructor. A session cannot be assembled correctly from
the outside — a client without the recorder beneath it reports no prompt size, and one without the
tool-calling loop above it emits tool calls nothing answers — so it is not offered.

### Data Model

- **`_client`** (`IChatClient`) — The pipeline carrying each turn: the application's client, with
  the prompt-size recorder beneath it, the image promoter above the recorder and the tool-calling
  loop above that. Built by the factory, never disposed by this session.
- **`_recorder`** (`PromptSizeRecordingChatClient`) — The layer within that pipeline holding the
  prompt size of the last request the session made. Invariant: the same instance the pipeline was
  built around, so the figure read here is the figure that pipeline recorded.
- **`_tools`** (`AITool[]?`) — The seeded tools every turn offers. Null when the seed carried none,
  so a session offering nothing places no tool definition, not even an empty list, on any request.
- **`_settings`** (`ChatClientSessionSettings`) — What the factory resolved for this session: the
  declared `ProviderCapabilities`, whether usage is required, the provider name, the model the
  selection requested, the selection's output ceiling and the clock that times each call. An internal
  record, shared by every session one factory creates.
- **`_messages`** (`List<ChatMessage>`) — The whole conversation, resent on every turn because the
  provider holds none of it. Invariant: it holds the seeded system message and history from
  construction, and thereafter grows by the message sent and everything the provider produced.
- **`WindowTokens`** (`int?`) — The provider's context window in tokens, as supplied at construction,
  or null when the session performs no compaction. Invariant: positive when present.
- **`Capabilities`** (`ProviderCapabilities`) — The per-call options and limits this session's client
  is declared to honor; the one profile instance the factory holds, shared with every session it creates.
- **`IsReleased`** (`bool`) — Whether this session has been released. Invariant: once true, never
  false again.

### Key Methods

#### The ChatClientProviderSession Constructor (IChatClient, PromptSizeRecordingChatClient, ProviderSessionSeed, int?, ChatClientSessionSettings)

**Purpose:** Turn a seed into the message list a stateless provider expects.

**Algorithm:** Reject a null client, a null seed and null settings, and a window that is given but not
positive. Record the pipeline, the recorder within it, the settings and the window. Where the seed
carries instructions, add them as a leading system message. Render each seeded history entry as a chat
message, in order. Where the seed carries tools, keep them as the tools every turn will offer.

The parameters are, in order, the pipeline the turn is sent through, the
`PromptSizeRecordingChatClient` within it, the seed the session starts from, the window every
occupancy reading is taken against — or null for none — and the settings the factory resolved.

The constructor is internal because only the factory can supply a matching pipeline and recorder.
Its argument checks are therefore a guard on an internal contract rather than a message to an
application: the factory refuses a null client and a window that is given but not positive where the
application configured its provider, and refuses a null seed where a rotation asked for a session.
See *ChatClientProviderSessionFactory Unit Design*.

The window is a parameter rather than a reading, because an `IChatClient` publishes none: the
abstraction exposes a provider name, a provider URI and a default model identifier, and nothing about
limits. One layer down the number is nearly always available — Ollama reports the loaded model's
context length and takes a configured one, and for a hosted model the window is a published property
of the model the application has already chosen — so it is asked for once, where the provider is
configured, rather than guessed at here. It is optional because a single, tool-free call has no
conversation to keep inside a window: with none, the session performs no compaction.

**Preconditions:** `client`, `recorder`, `seed` and `settings` are not null; `windowTokens`, when
given, is positive.

**Postconditions:** The session holds the seeded conversation and is ready to take its first turn.
Nothing has been sent to the provider.

#### CurrentUsage

**Purpose:** Answer the engine's one token question for this provider.

**Algorithm:** Take the window as `WindowTokens`, or `int.MaxValue` when there is none, so a
`CompactingAgentSession` over a window-less session never reaches a rotation threshold. Where the
recorder holds no prompt size, report nothing occupied out of that window: a stateless provider
receives the conversation with the request, so a session that has made
no request occupies nothing — including immediately after a rotation, when the replacement holds a
seed the provider has not seen yet, and whose own recorder has therefore recorded nothing. Otherwise
report the recorded prompt size as both the tokens used and the conversation, including past the
window. A provider that has overrun its own limit is the condition an application most needs to see,
and reporting it as merely full would say nothing about whether the overrun was forty tokens or forty
thousand. The rotation decision is the same either way, so a clamp buys nothing and costs the
reporting.

The whole reading is attributed to the conversation because a chat client reports no split between
the system prompt, the tool declarations and the exchange. That credits the session with no overhead
allowance, which rotates strictly earlier than a correct split would and so cannot let the session
run past the provider's own compactor.

**Preconditions:** None beyond construction invariants.

**Postconditions:** A `ContextUsage` produced through `ContextUsage.FromProvider`, because that is
exactly what it is: a figure the provider reported. Reading it contacts nothing and cannot fail.

#### SendAsync(string message, CancellationToken cancellationToken)

**Purpose:** Take one turn with no per-call options.

**Algorithm:** Delegate to the options overload with `ProviderCallOptions.Default`. The overload is kept
on the class because a default interface member is not reachable through it.

#### SendAsync(string message, ProviderCallOptions options, CancellationToken cancellationToken)

**Purpose:** Take one turn under the options the caller chose, record what it produced, and describe
the call.

**Algorithm:**

1. Reject a null message, a released session, a retired session (throwing
   `InvalidOperationException` that names why it was retired, before anything is sent) and a canceled token.
2. Prepare the options against `Capabilities`, which rejects null options and returns the normalized
   snapshot the call is made with. An invalid option, one the client was not declared to honor, or a
   value outside a declared limit (a seed beyond the backend's range) throws before anything is built or
   sent, so the session is unchanged.
3. Send the whole conversation plus the message through the pipeline with the options built by
   `BuildChatOptions`, timing the call with the settings' clock; neither joins the conversation yet. The
   recorder is cleared first, so everything it holds afterwards comes from this turn's requests.
4. Where usage is required (the factory's default for a finite window) and the recorder still holds no
   prompt size — no request this session made reported usage at all — refuse the turn with
   `InvalidOperationException` without recording it, and **retire the session** (see below). The message
   states that the session cannot tell when its window (given in tokens, when there is one) is filling and
   would never compact, names `requireUsage: false` as the opt-out and `windowTokens` as the setting a single
   call does not need, and says the session is retired.
5. Map each produced message to the transcript entries it contributes and build the returned
   `ProviderTurn` from the answer, the entries and the metadata built by `BuildMetadata`. Steps 4 and 5 run
   under one guard: nothing in the session's conversation has been touched yet, and any failure in them
   retires the session.
6. Only then append the message and every message the pipeline produced — which, for a tool-using turn,
   includes the calls and the results the loop obtained for them — so the next turn sends again a history
   the provider has already seen, and return the turn.

**A failure after the provider has completed the turn retires the session.** By step 4 the tool-invoking
layer has already run the turn, tools and their side effects included, so the provider is ahead of this
session's conversation. Leaving the session reusable would let the next send repeat that work against a
history that no longer matches the provider. Reconciling by appending the turn and then throwing was
rejected: the caller never receives the turn, so the engine's own transcript would still disagree with the
session's. The session therefore records the failure's reason, and every later send throws
`InvalidOperationException` naming it and telling the application to create a new session (a
`CompactingAgentSession` seeds a replacement from its own transcript, which is the state known to be good).
A failure of the provider itself, which cannot have completed the turn, or a cancellation, leaves the
session as it was.

The occupancy needs no recording step here: the recorder already holds it, having seen the last
request go past on its way to the provider. Where usage is not required — a session with no window, or a
factory built with `requireUsage: false` — and none was reported, the turn stands with usage recorded as not
reported and the occupancy stays at zero, so the session never rotates on a guess, and, having no figure to
compact from, never rotates at all.

**Preconditions:** `message` and `options` are not null; the session is not released and not retired; cancellation has
not been requested.

**Postconditions:** On success, the conversation holds the message and everything the turn produced,
the occupancy reads as the last request's prompt, and the returned `ProviderTurn` carries the answer,
the entries that led to it and the call metadata.

#### BuildChatOptions(ProviderCallOptions options)

**Purpose:** Map the call's options to the chat options one request carries.

**Algorithm:** Return null when the session has no tools and the call set no option and asks for plain
text, so nothing is sent that was not asked for. Otherwise create chat options, set the tools only when
the session has some — so a session with no tools never sets `ChatOptions.Tools`, with or without other
options — and set the output-token ceiling, temperature and seed from the call. Plain text sends no
response format; a JSON response maps to the JSON response format and a JSON-schema response to the
schema format the call carries, with the strict flag always set under the `strict` key, which
`Microsoft.Extensions.AI.OpenAI` reads to send `"strict": true` in the request's `json_schema`; other
providers ignore the key. A wire test over the real OpenAI chat client pins it.

The values are set only when the call supplied them, so a call that asks for nothing leaves the
client's and the selection's own values in force. The selection decorator fills the output ceiling
only when it is unset, which is what makes the per-call ceiling win over the selection's.

**Postconditions:** No tool definition of any kind reaches a request from a session built with no
tools.

#### BuildMetadata(ProviderCallOptions options, DateTimeOffset startedAt, TimeSpan duration)

**Purpose:** Describe the finished call for audit, reporting only what the provider revealed.

**Algorithm:** Set the provider from the settings, which took it from the client's metadata or
"unknown", and the requested model from the selection. Take everything else from the recorder's
per-request facts: the model that answered is what the last request's response named, the model version
is the revision a decorator stamped, the catalog observation is the one a decorator stamped, the finish
reason is the one the last response reported as the chat abstraction gave it, and the usage is the
turn's sum, a counter reported only when every request reported it. None of them is filled from the
selection, the client's default or an earlier request: those are requests, not facts (a routing or
fallback provider may serve another model). Record the start and duration the clock measured, the
options as requested (the prepared snapshot) and as sent (the same, with the selection's output ceiling
filled in when the call set none), and a native structured-output mode when a JSON schema was sent.

The last raw request is the truthful source for the model and the finish reason because the tool-
calling layer above the recorder merges the responses of a turn.

**Postconditions:** Every fact the provider did not reveal is explicitly not reported; none is invented.

#### DisposeAsync()

**Purpose:** Release the session without releasing the application's client.

**Algorithm:** Mark the session released and clear the conversation. The client is deliberately not
disposed: it was supplied by the caller, is shared by every session a rotation creates, and outlives
all of them. Repeated disposal is permitted, because a rotation and a disposal may both reach the
same session.

**Preconditions:** None.

**Postconditions:** `IsReleased` is true and later turns are refused.

#### ToChatMessage(TranscriptEntry entry)

**Purpose:** Render one seeded transcript entry as the chat message a provider expects.

**Algorithm:** A user message becomes a user message, a tool result becomes an assistant message
carrying a fixed `Tool result:` label, and everything else — an answer, a tool call, a consolidated
record — becomes an assistant message. A tool call and its result are carried as labeled text rather
than as function-call content, because a seeded history is a record of what happened rather than a
live exchange: the call has already been answered, and replaying it as a pending call invites a
provider to answer it again — and a rotation can separate a call from its result, which is exactly
how a replayed call ends up pending.

Nothing in a seeded history goes out under the tool role. A tool-role message is addressed by call
identifier on the wire, so one carrying only text cannot be represented: the OpenAI family maps
tool-role content to a message only where it is function-result content, and discards anything else
without reporting an error. A text-only tool message would therefore leave the model a conversation
in which it called a tool and was never told the answer — once per rotation, silently, and worst in
the verbatim tail, which is kept verbatim precisely because it is the freshest material. Labeled text
is understood by every provider and can be dropped by none.

**Preconditions:** `entry` is not null, which the seed guarantees.

**Postconditions:** One chat message carrying the entry's text under the role its kind implies.

#### ToTranscriptEntries(ChatMessage message)

**Purpose:** Record what one message the provider produced contributed to the history.

**Algorithm:** Walk the message's content. A function call yields a tool-call entry carrying the
provider's own call identifier and the call rendered by name and arguments; a function result yields
a tool-result entry under the same identifier, so a rotation keeps the pair together. Where the
message carried neither, and has text, it yields the assistant entry it is. Where it carried tool
traffic, no assistant entry is yielded, so an answer delivered alongside a call is not recorded
twice — `ProviderTurn` appends the turn's answer as the final entry regardless.

**Preconditions:** `message` is not null.

**Postconditions:** The entries the message contributes, in order.

#### FormatArguments(IDictionary&lt;string, object?&gt;? arguments)

**Purpose:** Render a tool call's arguments compactly for the transcript.

**Algorithm:** No arguments render as the empty string; otherwise each pair is rendered as its name
and value, joined by commas. The transcript is read by a summarizer rather than executed, so the
arguments are recorded for what they say about the call rather than to be parsed back.

**Preconditions:** None.

**Postconditions:** A single line of rendered arguments.

### Error Handling

| Condition | Handling |
| --- | --- |
| Null `client`, `seed` or `settings` | `ArgumentNullException` propagates |
| `windowTokens` given but not positive | `ArgumentOutOfRangeException` propagates |
| Null `message` | `ArgumentNullException` propagates |
| Turn on a released session | `ObjectDisposedException` propagates |
| Cancellation before the turn | `OperationCanceledException` propagates |
| Null `options` | `ArgumentNullException` from preparation, before anything is sent |
| An out-of-range option, or a value outside a declared limit | `ArgumentOutOfRangeException`, before anything is sent |
| An option the client is not declared to honor | `ProviderOptionNotSupportedException`, before anything is sent |
| No usage reported, usage required (the default for a window) | `InvalidOperationException`; the session is retired |
| Any other failure building a turn the provider answered | The failure propagates; the session is retired |
| Any send on a retired session | `InvalidOperationException` naming the cause; nothing sent |
| No usage reported, and usage is not required | Not an error: usage is recorded as not reported |

The refusal of a turn that leaves no prompt size recorded is the one condition here that is not a
programming error, and it applies wherever usage is required, which is the default for a finite window:
such a session compacts from usage, so an absent figure means something the application can see and fix.
The message names the missing fact, the window and the settings involved — `requireUsage` and
`windowTokens` — and the remedies: use a chat client that reports usage, wrap one in an implementation that
does, or, if the conversation need not compact, build the factory with `requireUsage: false`, after which
the session never rotates. A provider that reports usage on
no request at all is caught on its first turn, which is the turn an application can act on; a turn
whose last request reports none is refused too, however many earlier requests reported a figure,
because occupancy is the last request's prompt. See *PromptSizeRecordingChatClient Unit Design*.

An invalid or unsupported option is refused before the message joins the conversation or any request
is built, so a refused call costs nothing and leaves the session as it was.

### Dependencies

- **AgentKitCore** — supplies `IProviderSession`, `ProviderSessionSeed`, `ProviderTurn`,
  `TranscriptEntry`, `ContextUsage`, `ProviderCallOptions`, `ProviderCapabilities` (and its `Prepare`),
  `ProviderOptionLimits`, `ProviderCallMetadata` and `ProviderCatalogObservation`; see
  *ProviderSession Unit Design* and *ContextUsage Unit Design*.
- **PromptSizeRecordingChatClient** — holds the prompt size, and the facts of the last raw response,
  this session answers with; see *PromptSizeRecordingChatClient Unit Design*.
- **Microsoft.Extensions.AI.Abstractions** — supplies `IChatClient`, `ChatMessage`, `ChatOptions`,
  `ChatResponse`, `ChatFinishReason`, `FunctionCallContent` and `FunctionResultContent`; see
  *Microsoft.Extensions.AI.Abstractions Design*.

### Callers

`ChatClientProviderSessionFactory` constructs one at the start of a conversation and again at every
rotation; see *ChatClientProviderSessionFactory Unit Design*. Because the constructor is internal and
takes a pipeline only that factory builds, nothing else constructs one — within this system or
outside it.
