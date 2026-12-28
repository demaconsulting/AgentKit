## CopilotProviderSession

![AgentKit Copilot Agents Structure](AgentKitAgentsCopilotView.svg)

The `CopilotProviderSession` class carries one AgentKit Core session over one GitHub Copilot
session, for a provider that holds the conversation itself and reports what it holds.

### Purpose

`CopilotProviderSession` is what lets the session engine run on GitHub Copilot at all. Until it
existed the engine had exactly one adapter, for the stateless `IChatClient` family, and the Copilot
package produced only an agent — so the compaction engine could not be exercised against the one
provider this project's continuous integration can reach.

**It is the opposite shape to the stateless adapter, and almost everything follows from that.** A
stateless provider is resent the whole conversation each turn, so its adapter keeps a message list
and can count what it sent. Copilot keeps the conversation server-side: a turn sends one prompt, and
what the session holds afterwards is the runtime's business. So this class keeps no running history.
The one exception is the seeded record a rotation produced, which it holds only until the first
message carries it — Copilot's session options have no history channel of any kind, and a record
configured as part of the system message would be charged to the engine's overhead rather than to the
conversation it describes. Composing that record is
`CopilotProviderSessionFactory`'s work; carrying it is this class's. Releasing is releasing the
runtime's session handle and deleting the session.

**There is no window parameter in the sense the stateless adapter has one.** That adapter has to be
told its window because an `IChatClient` publishes none. Copilot reports both figures — occupancy and
limit — in the same usage event, so asking an application for a number the provider already knows
would create a second source of truth for one fact, which is exactly what the engine's single-reading
design retired. Nothing here is estimated. A host may state a **ceiling**, which only ever lowers the
window the session accounts against; the runtime's figure still governs, and a ceiling above it is
ignored.

**No image-promoting decorator**, for the reason *CopilotAgentFactory Unit Design* records: the
Copilot runtime already delivers a tool's binary results to the model — the SDK's tool-completion
result carries them explicitly — so promoting an image onto a user message here would duplicate
content the model already received. The absence is intentional and is restated in this class's own
remarks so a future maintainer does not add it.

The class implements `IProviderSession`. Instances are not safe for concurrent use, consistent with
that contract.

**Construction is internal.** A session is obtained from `CopilotProviderSessionFactory`, which is
the only thing that can build one correctly: a channel opened without the observer registered as the
session's event handler would answer turns and report no occupancy at all. See
*CopilotProviderSessionFactory Unit Design*.

### Data Model

- **`_channel`** (`ICopilotTurnChannel`) — The runtime session this instance owns. Invariant: the
  same session the observer beside it was registered on. Released by `DisposeAsync` and by nothing
  else. See *CopilotTurnChannel Unit Design*.
- **`_observer`** (`CopilotSessionObserver`) — Watches the runtime's event stream, holds the session's
  occupancy reading, and returns each turn's own record when the turn ends. Invariant: registered on
  `_channel`'s session before that session was created. See *CopilotSessionObserver Unit Design*.
- **`_maxWindowTokens`** (`int?`) — The ceiling a host stated on the window this session accounts
  against, or null for none. Invariant: it only ever lowers — the effective window is the smaller of
  this and the runtime's reported limit.
- **`_historyPreamble`** (`string?`) — The seeded conversation record, until the first message
  carries it, and null thereafter. Invariant: consumed at most once, so a long conversation carries
  it exactly once. Held rather than configured because a record charged to the engine's overhead
  makes its accounting drift; see *CopilotProviderSessionFactory Unit Design*.
- **`_unusableReason`** (`string?`) — Why this session may no longer be used, or null while it may.
  Invariant: it latches — once set, never cleared. The failure's text it quotes is redacted.
- **`_sessionMaxAiCredits`** (`double?`, readonly) — The AI-credit ceiling this session was created with, or null when
  it was created with none. Invariant: fixed at construction by `CopilotProviderSessionFactory`, never changed; reported
  as the `ConfiguredSessionMaxAiCredits` of every call. A session-creation setting, never a per-call one, because the
  SDK's limit belongs to the session's accounting window and can be neither cleared nor restored per request (see
  *SendAsync*).
- **`_requestedModelId`** (`string?`) — The model the host explicitly selected, by name or through a model selection, or
  null when it selected none. Invariant: fixed at construction; reported as the `RequestedModelId` of every call, and
  never as the model that answered.
- **`_signIn`** (`CopilotSignInPlan?`) — The sign-in of the runtime the session runs on, whose tokens
  are redacted from the runtime text a refusal quotes and from a turn's relayed failure, or null to
  redact token-shaped text only.
  Supplied by `CopilotProviderSessionFactory` (`runtime.SignIn` in production).
- **`Capabilities`** (`ProviderCapabilities`) — The per-call options this session honors. Invariant: the one
  immutable profile instance `CopilotProviderSessionFactory` built and passed to every session it creates (the
  factory's own `Capabilities` is the same instance), so a factory can never declare more than its sessions honor.
  It declares the tool-turn limit (`MaxToolTurns`) only when the runtime version is verified to honor it
  (`CopilotCli.HonorsMaxToolTurns`), and nothing else; never the AI-credit ceiling (a session-creation option),
  output tokens, temperature, seed, JSON response or JSON schema, which the Copilot SDK has no per-call setting
  for.
- **`_runtimeVersion`** (`string?`) — The runtime's version as it reported, recorded on every call's
  metadata; null when it reported none, in which case the version the runtime states at session start
  is used.
- **`_timeProvider`** (`TimeProvider`) — The clock timing each call; the system clock outside a test.
- **`MinimumAiCredits`** (`const double`, 30) — The smallest credit ceiling the SDK documents accepting;
  `CopilotProviderSessionFactory` refuses a smaller session-creation ceiling when it is constructed.
- **`IsReleased`** (`bool`) — Whether this session has been released. Invariant: once true, never
  false again.
- **`ProvisionalWindowTokens`** (`const int`, one) — The window reported before the runtime has
  reported one. Deliberately not a plausible window; see `CurrentUsage` below.

### Key Methods

#### The CopilotProviderSession Constructor (ICopilotTurnChannel, CopilotSessionObserver, ProviderCapabilities, int?, string?, CopilotSignInPlan?, string?, string?, TimeProvider?, double?)

**Purpose:** Take ownership of one runtime session and the observer watching it, and hold what the
seed produced until the first turn carries it.

**Algorithm:** Reject a null channel, a null observer and a null capabilities profile, and record
them, along with the window ceiling where the host stated one, the composed history preamble where
the seed carried history, and the runtime's sign-in, whose tokens the session's refusals redact, the
runtime's version, the model the host requested, the clock and the AI-credit ceiling the session was
created with. The capabilities are the factory's shared profile, which already reflects the
tool-turn gate.
There is nothing else to do: the confinement and the instructions were settled when the session was
created, so a constructed session is ready to take its first turn.

The constructor is internal because only the factory can supply a channel whose session was created
with this observer already registered, and a pair that does not match is an arrangement no
application can have. Its argument checks are therefore a guard on an internal contract rather than
a message to an application.

**Preconditions:** `channel`, `observer` and `capabilities` are not null.

**Postconditions:** The session is ready to take its first turn. Nothing has been sent.

#### CurrentUsage

**Purpose:** Answer the engine's one token question, from the runtime's own reporting.

**Algorithm:** Where the observer holds no reading, report nothing occupied out of
`ProvisionalWindowTokens`. Otherwise take the runtime's three figures: the occupancy, the limit, and
the conversation's share where the runtime reported one — or the whole occupancy where it did not,
which credits the session with no overhead at all and so rotates strictly earlier than a correct
split would. Where the host stated a ceiling, the window reported is the smaller of that ceiling and
the runtime's limit, so a ceiling can lower the accounted window and never raise it.

Three properties of that arithmetic are deliberate and are each stated where they happen:

- **The narrowing from the runtime's wider counters is a clamp, not a checked conversion.** Reading
  usage is documented as unable to fail, so a throw here would be a contract violation. A context
  window is some millions of tokens against a limit of some billions, so the clamp is unreachable in
  practice; it exists to say in one place what happens if that ever stops being true.
- **A conversation reported larger than the total is held to the total.** `ContextUsage` refuses
  that combination — correctly, because a negative overhead would enlarge the effective window and
  rotate later than the provider's own limit allows — and this property must not throw.
- **The occupancy is reported as it came back, including past the window.** A session that has
  overrun its own limit is the condition an application most needs to see.

**Before the first reading**, the placeholder window is reported. It cannot affect a decision: the
rotation test compares the conversation against a threshold that is never below one token, the
conversation is zero until the runtime has reported, and zero is below one. It is deliberately not a
plausible number, because a plausible one would be mistaken for a measurement by anyone reading it.
A turn that completes with no reading at all is refused by `SendAsync` rather than reported from
here, because reporting is not allowed to fail and that condition must not pass silently.

**Preconditions:** None beyond construction invariants.

**Postconditions:** A `ContextUsage` produced through `ContextUsage.FromProvider`, because that is
exactly what it is. Reading it contacts nothing and cannot fail.

#### Capabilities

Published `ProviderCapabilities` for provider `copilot`, as above: the tool-turn limit on a verified runtime and
nothing else. `CopilotProviderSessionFactory.Capabilities` is the same instance, so Core's `CompleteAsync`
refuses an unsupported option before it creates a session, and this session's own preparation in `SendAsync` is
the second line, for a caller that drives a session directly.

#### SendAsync(string message, CancellationToken cancellationToken)

Forwards to the option-aware overload with `ProviderCallOptions.Default`; it is kept on the class because an
interface's default member is not reachable through the class.

#### SendAsync(string message, ProviderCallOptions options, CancellationToken cancellationToken)

**Purpose:** Take one turn and record what it produced, honoring the per-call options Copilot can
carry and refusing the rest.

**Algorithm:** Reject a null message and a released session. Prepare the options against `Capabilities`
(`ProviderCapabilities.Prepare`) — an invalid value throws `ArgumentOutOfRangeException` and an option not declared
throws `ProviderOptionNotSupportedException` naming it, **before anything is asked of the runtime**; the prepared
snapshot is what the rest of the call uses. Then reject a session already found unusable and a canceled token. Open the
turn's capture on the observer (`BeginTurn`), and take the start time. Then, under a guard: take the text to send — the
caller's message, preceded by the seeded record where one is still pending — send it through the channel as the prompt
of a `MessageOptions` carrying no attachments and, where the call asked for one, the tool-turn limit, and wait for the
session to become idle. A failure of the send is relayed through `CopilotSignIn.RedactRelayed(failure, signIn)`: a new
exception of the same kind with a redacted message and the failure's redacted copy as its cause, never the SDK's own
exception, whose message, chain or RPC data can quote a token; a cancellation carrying nothing to redact passes
unchanged. However the send ends, close the capture (`EndTurn`), which yields the turn's record. Then, under a second
guard, hand what came back to `CompleteTurn`, which in order refuses three conditions and, only if none holds, builds
the turn from the runtime's answer and the entries in the turn's record; its refusals are composed from text already
redacted and are rethrown unchanged. A failure out of either guard is recorded through `MarkUnusable` as the reason this
session may no longer be used, its message redacted with `CopilotSignIn.Redact(signIn, text)`.

**Call metadata.** The turn carries a `ProviderCallMetadata` built from the call facts of the turn's own record
(`BuildMetadata`): the provider `copilot`; the requested model, which is the model the host selected and is a request
rather than evidence of what answered; the model that answered, `ModelId`, which is the provider's returned
identifier for the turn's last model call, else the model the runtime used for that call, else not reported (a dated
or different identifier is still an identifier, so `ModelVersion` is always null — Copilot publishes no revision);
the session-selected model, `SessionSelectedModelId`, which is the model the runtime stated at session start and is a
different fact that never stands in for the answering model; the runtime's version; the tokens summed over the turn's
model calls, which are not reported (null, never zero or a partial subtotal) when no call reported a counter or any call
omitted it; the finish reason of the last call, passed through as the runtime reported it as a
`ChatFinishReason` (a content-filter flag wins and gives `ChatFinishReason.ContentFilter`; a blank or absent reason
is not reported); the start time and the duration measured around the send; the options as requested and as sent (the
prepared options, which carry only what the call set); the session's AI-credit ceiling as
`ConfiguredSessionMaxAiCredits`; and structured output `None`, because Copilot enforces no format (a typed call
stamps `Prompt` itself). Nothing is estimated.

**The one per-call option Copilot carries, and the credit ceiling it does not.** The tool-turn limit rides on the
request. The AI-credit ceiling is the SDK session's, not a request's, and **it cannot be made per call**: the only
typed route after creation, `SessionUpdateExecutionOptions.Limits`, is documented "pass null to clear" but is
serialized only when non-null, so a null patch is the omitted field, which the SDK documents as retaining the current
value, and restoring a previous number is no better (there may be none, and the runtime refuses a ceiling not above
what the session has used). A ceiling set per call could not be honored truthfully, so the ceiling is a
**session-creation option** of
`CopilotProviderSessionFactory`, applied once through the session's creation options
(`SessionOptionsBase.Execution.Limits`) before any turn exists. The session reports it as the
`ConfiguredSessionMaxAiCredits` of every call, separate from the options the call sent, so the audit record states the
ceiling the session ran under; it is cumulative over the session, correction attempts included. The tool-turn option
is never
applied silently: an unverified runtime refuses it, so a caller cannot believe a single-turn call cannot loop when the
runtime would ignore the field.

The three refusals are ordered because the first invalidates the others:

1. **The runtime rewrote this session's history.** Every session the engine drives is created with the
   runtime's own compaction threshold raised clear of the engine's rotation point, which is a margin
   rather than a guarantee; if it reshaped the history anyway — compacting, truncating, clearing the
   context or rewinding to a snapshot — the engine's transcript describes a conversation the provider
   no longer holds, and every figure below is about that vanished conversation. See *The Runtime's
   Own Compaction Is Held Clear of Rotation* in *AgentKitAgentsCopilot System Design*.
2. **The session went idle without producing an assistant message.** The runtime's wait returns
   nothing in that case, which means the turn failed rather than that the model had nothing to say.
   The message names the runtime's own error where one was reported, redacted of every token the
   runtime's sign-in knows, because a refusal an application cannot act on is little better than a
   silent empty answer.
3. **The runtime answered without reporting its occupancy.** Knowing when the window is filling is
   the one thing the engine needs a token count for, and Copilot reports both figures itself — so an
   absent reading means something an application can see and fix.

Every refusal happens **before** anything is recorded, and the turn's entries reach the returned
turn only on the successful path, so a refused turn leaves no half-recorded history behind.

**A turn's facts come from the turn's own record.** The observer outlives the turn (it must be registered
before the session exists), but everything per-turn lives in a capture that `SendAsync` opens before the
send (`BeginTurn`) and closes when the send ends in any outcome (`EndTurn`), and that leaves the observer as
an immutable `CopilotTurnRecord`. The entries, the runtime's reported error, whether usage was reported and
the call facts that become the call's metadata are all read from that record, and nowhere else. The
session keeps no per-call field: nothing a turn reported, or failed to report, can reach the next one. What
the session does hold across turns is session state, and it is reported as such: the occupancy reading (the
observer's `LatestUsage`, behind `CurrentUsage`), the model the session started with (reported as
`SessionSelectedModelId`, never as the answering model), the runtime version, the requested model and the
configured credit ceiling.

**The guard opens at the send, not after it, and a failure inside it ends the session rather than
the turn.** Once the prompt has been handed to the runtime this session cannot tell whether it
arrived, so a failure of the send is as uncertain as one after it: the runtime may hold a turn the
engine's transcript does not — and on a first turn the seeded record has been consumed either way
and will not be sent again. Neither is recoverable by retrying on this session, and retrying an
`InvalidOperationException` is the ordinary host response, which would re-run the application's
tools, with their real side effects, against a conversation the engine may no longer describe. So
the reason is latched and every later turn is refused before it is sent. Cancellation arriving once
the prompt is in flight is the same case and is latched the same way. See *A Session the Engine
Cannot Account For Is Finished* in *AgentKitAgentsCopilot System Design*.

The answer reaches this method twice — as an event the observer collected into the turn's record and as the value
the wait returned — and is recorded once, because `ProviderTurn` takes a trailing assistant entry whose text
is the answer to *be* the answer.

**Preconditions:** `message` is not null; the session is not released and has not been found
unusable; cancellation has not been requested.

**Postconditions:** On success, a `ProviderTurn` carrying the answer and the entries that led to it,
and an occupancy reading the engine can rotate on; and the seeded record, if there was one, has been
sent and will not be sent again. On a refusal raised before the send, the session is exactly as it
was. On a failure of the send or of anything after it, the session is finished and says why.

#### CompleteTurn(AssistantMessageEvent? answer, CopilotTurnRecord turn, ProviderCallMetadata metadata)

**Purpose:** Turn what the runtime produced into a recorded turn, or refuse it.

**Algorithm:** Apply the three refusals above in order, the second naming the error and the third judging
the usage report from `turn`, the turn's own record, then build the `ProviderTurn` from the answer, the
turn's entries and the metadata.

Separated from the send so that everything the runtime has already answered sits in one place and
reads as the three refusals it is. Both are guarded, because both are past the point at which this
session can still know what the runtime holds; the guards are separate so only the send's failure,
the SDK's, is relayed redacted, and AgentKit's own refusals pass unchanged.

**Preconditions:** The runtime has processed the turn.

**Postconditions:** The recorded turn, or an `InvalidOperationException` naming which of the three
conditions held.

#### TakeMessageToSend(string message)

**Purpose:** Take the text to send, carrying the seeded record ahead of it on the first message.

**Algorithm:** Where no preamble is pending, return the message unchanged. Otherwise clear the
preamble and return it followed by a blank line and the message.

The preamble is consumed rather than kept, so it rides exactly one message. Prepending it to a
message the engine was already sending is what makes a rotation cost one request rather than two, and
what charges the record to the conversation rather than to the engine's overhead.

**Preconditions:** `message` is not null.

**Postconditions:** The text to send; no preamble remains pending.

#### ThrowIfUnusable()

**Purpose:** Refuse the session if an earlier turn left it describing a conversation the runtime no
longer holds.

**Algorithm:** Refuse if the observer has seen the runtime rewrite history, and refuse if a turn the
runtime processed could not be recorded, naming in that case the original failure.

One rule for two causes, because the consequence is identical: the engine's transcript and the
runtime's conversation have parted, and nothing this session does afterwards can bring them back
together. The engine's answer to a session it cannot use is to seed a replacement from its own
transcript, which is the state known to be good.

**Preconditions:** None.

**Postconditions:** Returns, or throws `InvalidOperationException` naming the cause.

#### MarkUnusable(string reason)

**Purpose:** Latch the reason this session may no longer be used after a turn it could not record.

**Algorithm:** Set `_unusableReason` to a message saying the runtime may hold a turn the transcript
does not, ending with the reason redacted with `CopilotSignIn.Redact(signIn, reason)`. Called from
both guards in `SendAsync`, so the wording is stated once.

**Preconditions:** None.

**Postconditions:** `_unusableReason` is set; every later send is refused by `ThrowIfUnusable`.

#### DisposeAsync()

**Purpose:** Release the runtime session without releasing the application's client.

**Algorithm:** Mark the session released and release the channel, which releases the session handle
and deletes the runtime's session. The `CopilotClient` is deliberately not disposed: it was
constructed and started by the host, is shared by every session a rotation creates, and outlives all
of them. Repeated disposal is permitted, because a rotation and an application's own release may both
reach the same session.

**Preconditions:** None.

**Postconditions:** `IsReleased` is true, the runtime session is released, and later turns are
refused.

#### Narrow(long value, int minimum)

**Purpose:** Bring one of the runtime's token figures into the range Core's usage shape accepts.

**Algorithm:** Clamp between the stated minimum and the widest representable value. A named method
rather than an inline cast so the narrowing happens in exactly one place and a reader can see on
sight that it is a clamp.

**Preconditions:** None.

**Postconditions:** A value within the accepted range.

### Error Handling

| Condition | Handling |
| --- | --- |
| Null `channel` or `observer` | `ArgumentNullException` propagates |
| Null `message` | `ArgumentNullException` propagates |
| Turn on a released session | `ObjectDisposedException` propagates |
| An option the session does not declare | `ProviderOptionNotSupportedException`, before any send |
| An option out of range | `ArgumentOutOfRangeException`, before any send |
| Cancellation before the turn | `OperationCanceledException` propagates |
| Runtime rewrote the history | `InvalidOperationException` propagates |
| Session idle with no assistant message | `InvalidOperationException` propagates |
| No usage reported for the turn | `InvalidOperationException` propagates |
| Turn on a session finished by an earlier one | `InvalidOperationException` naming that failure |
| Failure of the send | Session finished naming it; relayed as a redacted copy of the same kind (`RedactRelayed`) |
| Refusal after the send | Session finished naming it; propagates |

None of the last five is a programming error, and none is softened. Each names a fact the engine
cannot proceed without, and each is something an application can see and act on. The first of them
is the one that would otherwise be invisible: two compactors acting on one conversation produce no
exception anywhere — the engine simply starts seeding replacements from a history the provider has
discarded — so it is converted into a refusal that says so.

The last row covers a failed send and a cancellation arriving once the prompt is in flight; both
leave the turn unrecorded. The "session finished by an earlier one" row is what all of these become
on the next attempt. Each is detected at or after the point where the prompt was handed to the
runtime, so each may leave the runtime holding a turn the transcript does not; the session therefore
latches unusable and names the original failure rather than reporting a fresh one. The failure
surfaces twice — once where it happened, once on every later attempt — because a host that retries
must be refused as clearly as the turn that failed. Where it happened it is the original exception,
unchanged; on every later attempt it is quoted with every token the runtime's sign-in knows, and any
text shaped like a GitHub token, redacted.

### Dependencies

- **AgentKitCore** — supplies `IProviderSession`, `ProviderTurn`, `TranscriptEntry` and
  `ContextUsage`; see *ProviderSession Unit Design* and *ContextUsage Unit Design*.
- **CopilotSessionObserver** — holds the occupancy reading and returns each turn's own record; see
  *CopilotSessionObserver Unit Design*.
- **CopilotSignIn** — redacts the runtime text a refusal quotes with the runtime's sign-in
  (`Redact(plan, text)`), and relays a turn's runtime or SDK failure redacted
  (`RedactRelayed(failure, plan)`); see *CopilotSignIn Unit Design*.
- **CopilotTurnChannel** — carries the turn and owns the runtime session; see *CopilotTurnChannel
  Unit Design*.
- **Microsoft.Copilot.SDK** — supplies `MessageOptions` and the assistant-message event a turn
  returns; see *Microsoft.Copilot.SDK Design*.

### Callers

`CopilotProviderSessionFactory` constructs one at the start of a conversation and again at every
rotation; see *CopilotProviderSessionFactory Unit Design*. Because the constructor is internal and
takes a channel only that factory opens, nothing else constructs one — within this system or outside
it.
