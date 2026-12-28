## CopilotProviderSessionFactory

![AgentKit Copilot Agents Structure](AgentKitAgentsCopilotView.svg)

The `CopilotProviderSessionFactory` class creates `CopilotProviderSession` instances, once at the
start of a conversation and again at every rotation.

### Purpose

This is where a rotation becomes a Copilot session. It holds the runtime and, optionally, the model and
the working directory, so an application states them once — where it configures its provider — and a
rotating session asks for none of them again. Everything decided about a session is decided here, at
creation, because that is the only moment at which Copilot accepts configuration.

**The working directory is a parameter here because nowhere else can carry it.** AgentKit sets no
working directory on the runtime process; the runtime takes one per session, and only this package builds
a session's options. A host that built a session by hand to reach the setting would forfeit the
confinement. When none is supplied the runtime uses the host process's working directory. It grants
nothing: what the conversation may read or write is decided by the tools' own path policy.

**There is no required window parameter, unlike the stateless factory.** Copilot reports its own
occupancy and its own limit, so the application is not asked for a figure the provider already knows.
An application may state an optional ceiling, which only ever lowers the window a session accounts
against and is never raised above what the runtime reports. See *CopilotProviderSession Unit Design*.

**There is no permission-handler parameter either.** A session created here is driven by AgentKit's
session engine rather than by the host turn by turn, so there is no host present to adjudicate a
prompt and the default must be safe without asking. A host that wants a policy of its own composes
an agent, where that choice is offered. This is a reversible judgment call, recorded rather than
assumed.

**Ownership follows the contract this package already records.** The host starts and disposes the `CopilotRuntime`; this
factory holds the runtime — never its client — and disposes nothing. It takes no client of the host's, so every session
it creates runs under the confinement that runtime guarantees. Each session it opens belongs to the
`CopilotProviderSession` it hands back — and where it cannot hand one back, to this factory's own failure path.

Safe for concurrent use: creating a session reads the runtime and the model name and
touches nothing else this factory owns, and each session gets an observer and a runtime session of
its own.

### Seeding History Onto the First Message

A rotation produces a `ProviderSessionSeed` carrying instructions, tools and a rewritten history.
Copilot's session options have **no history or messages field of any kind** — every property of the
create options and their shared base was enumerated against the shipped assembly — so the history has
to travel some other way.

The session's system message carries the seed's instructions as its content and nothing else — the
confinement's removal of the host environment context is a section override, not content. The history is
rendered as a labeled record between a fixed opening and a fixed closing line, and handed to the
session to carry ahead of the first message it sends:

```text
--- begin record of earlier turns in this conversation ---
RECORD: …
USER: …
ASSISTANT: …
TOOL CALL [id]: …
TOOL RESULT [id]: …
--- end record of earlier turns; the message below is the current one ---

{the message the engine was already sending}
```

**A rotated session is briefed, not replayed.** The Copilot SDK has no history channel of any kind,
so the earlier conversation cannot arrive as role-bearing messages the way it can on the stateless
path. The record is a written handover document. The two fixed lines are punctuation, marking where
the handover ends and the current message begins; they were once a marker drawn per record, and are
plain text now because the model read that marker back out and offered it as an answer.

Each entry is rendered with Core's own `TranscriptEntry.ToTranscriptLine`, which is already the
labeled, mechanical rendering a consolidation is performed on. Using it rather than writing a second
renderer means the history a model is seeded with and the material a consolidation reads describe
the conversation the same way, and that the rendering is deterministic enough for a test to assert
on exactly.

**Why the first user message, and not the system message — the engine's accounting.** The engine
reasons about the window as overhead — the system message and the tool declarations — against the
conversation. A record placed in the system message is charged as overhead, so overhead grows at
every rotation while the conversation appears small, and the engine's model of its own window drifts
from the runtime's. Compacted content belongs in the region that gets compacted. Secondarily, tool
output in the instructions channel reads with more authority than it has earned.

**It costs no extra request.** The record is prepended to the message the engine was already about to
send, so a rotation still produces exactly one call, and the runtime holds the result for the rest of
the session as it holds any other turn.

**The rendering is a block of labeled text, not a sequence of role-bearing messages, and that is
still decisive.** The defect that shipped to review on the stateless path was a seeded tool result
rendered as a text-only tool-role message, a shape the OpenAI wire mapping discards without an error
— fifty-five green tests and a live sample run never noticed. Here that class of defect is
*unrepresentable*: a seeded tool result is a labeled line inside one message, and no provider's role
mapping can drop part of a message without dropping the message.

**What was rejected, each checked against the shipped assembly rather than assumed:**

- **The system message, after the instructions, fenced.** Rejected on the accounting argument above:
  a record charged as overhead makes the engine's picture of its own window drift. It was the
  original design of this unit and is recorded here because a maintainer will otherwise re-propose it.
- **Send the record as a priming message of its own, before the real one.** Rejected because it costs
  a round trip and a billed answer per rotation, where prepending to the pending turn costs neither.
  A second objection made originally — that the record then lives in Copilot's conversation, where
  the runtime's own truncation can drop it — no longer distinguishes the alternatives, since the
  record lives in the conversation either way.
- **`MessageOptions.Attachments`.** Every attachment subclass is file-like or a GitHub
  reference, and several carry a reason the runtime may have omitted them. There is no
  conversational attachment, and a channel the runtime may silently omit is precisely the one not
  to use.
- **`ResumeSessionOptions` and session resumption.** Resumes *Copilot's own* stored history for
  an existing session identifier. It cannot inject a rewritten history; it would resurrect the
  history a rotation exists to discard. The agent path resumes sessions for exactly the opposite
  reason — to continue a conversation unchanged — which is why resumption serves it and not a
  rotation.
- **The session RPC's message queue.** Carries prompts, display prompts, attachments and a
  required-tool hint — a queue of user prompts, not history bearing roles.
- **A section of Copilot's own prompt, through the system message's section overrides.** It would
  place the record in the system message, charged as overhead like any other system-message
  placement, and would split the system message between the confinement, which owns its section
  overrides — it removes the host environment context — and this unit. It is doubly rejected now,
  since it is the system channel.

**Two consequences, stated rather than hidden.** Charged to the conversation, the record counts
toward the figure rotation is decided on, so a session rotates progressively *earlier* as records
accumulate — the safe direction, and well-defined at the limit because Core's rotation threshold is
never below one token. And the record arrives as one message rather than as the turns it describes,
so the model may weight it differently from turns it lived through; that is recorded as unverified
rather than asserted.

### Data Model

- **`_opener`** (`CopilotChannelOpener`) — Opens one runtime session per rotation. In production, a
  session on the runtime, whose client the opener reads at each open; in a test, a scripted channel.
  See *CopilotTurnChannel Unit Design*.
- **`_model`** (`string?`) — The model backing every session this factory creates, or null to leave
  the choice to the runtime.
- **`_maxWindowTokens`** (`int?`) — The ceiling each session accounts its window against, or null to
  account against whatever the runtime reports — stated directly, or taken from the selection's
  window. Invariant: one or greater when stated.
- **`_workingDirectory`** (`string?`) — The working directory every session this factory creates is
  given, or null or blank to leave it to the runtime.
- **`_selection`** (`ModelSelection?`) — The validated model selection every session is configured
  with, or null when the host named a model, or none, instead.
- **`_signIn`** (`CopilotSignInPlan?`) — The sign-in of the runtime the sessions run on
  (`runtime.SignIn` in production), handed to every session so its refusals and relayed turn failures
  redact the runtime's tokens, and used by `CreateAsync` to relay a failure to open a session
  redacted; or null to redact token-shaped text only.
- **`_runtimeVersion`** (`string?`) — The runtime's version (`runtime.RuntimeVersion`, or null when it
  reported none), handed to every session for its call metadata.
- **`_requestedModelId`** (`string?`) — The model the host explicitly selected, by name or through the model
  selection, or null when it selected none; handed to every session and reported as the call's requested model. It is
  a request, never evidence of the model that answered.
- **`_maxAiCredits`** (`double?`) — The AI-credit ceiling every session this factory creates is given at creation, or
  null for none (which does not mean unlimited). Invariant: finite and at least
  `CopilotProviderSession.MinimumAiCredits` (30) when stated, refused
  at construction otherwise. A session-creation option, never a per-call one: the SDK's limit belongs to the session's
  accounting window and cannot be cleared or restored per request.
- **`Capabilities`** (`ProviderCapabilities`) — The one capability profile this factory shares with every session it
  creates, declared before any session exists. Invariant: built once in the constructor by the private `ProfileFor`
  from the verdict of the tool-turn gate (`CopilotCli.HonorsMaxToolTurns`; an empty or unreadable version is not
  verified, so it fails closed): `MaxToolTurns` only on a verified runtime, and never the AI-credit ceiling. The same
  immutable instance is passed to every session, so factory and sessions cannot disagree.
- **`_timeProvider`** (`TimeProvider?`) — The clock timing each call; null for the system clock.
- **`RecordOpening`**, **`RecordClosing`** (`const string`) — The fixed lines opening and closing a
  seeded record. Plain text rather than generated tokens, so the rendering is deterministic and a
  test can assert on it exactly.

### Key Methods

#### The CopilotProviderSessionFactory Constructor (CopilotRuntime, string?, int?, string?, ModelSelection?, double?)

**Purpose:** Hold what every session this factory creates needs, and nothing else.

**Algorithm:** Reject a null runtime and a ceiling below one, refuse an AI-credit ceiling that is not finite or is
below 30 (`ArgumentOutOfRangeException` naming the minimum), check the runtime is not disposed
(`CopilotRuntime.ThrowIfDisposed`), and refuse an ambiguous or foreign selection, and one carrying an
output limit the runtime cannot take, through `CopilotAgentFactory.ValidateSelection` with
`windowAccounted: true` — this factory accounts against a window, so a selection's window is accepted
here as the ceiling. Build the production channel opener over the runtime — one that
deletes each session when it is released, because a rotated session is finished with by definition —
once, so every session a rotation creates demonstrably runs on the runtime the host started. The
opener is handed the runtime, not its client, and reads the client at each open and release: the SDK
restarts a disposed client on demand, so a factory that held the client would bring a runtime the
host had disposed back to life. Record the model name without
checking it: only the runtime knows which models the signed-in user may use, so an unrecognized name
is refused at session creation rather than here. Record the window ceiling through `Ceiling`, and the
working directory without checking it: the runtime resolves it when a session is created. Record the
selection, the runtime's sign-in (`runtime.SignIn`), which every session redacts its refusals
with, the runtime's version, the requested model (the named model, else the selection's), and the AI-credit ceiling,
and build `Capabilities` from the verdict of the tool-turn gate on the version.

**Where the version comes from, and what starting the CLI means.** The runtime's version is the one the
runtime's own status reported when the *host* called `CopilotRuntime.StartAsync`, which launches the CLI and starts
the client; that is before any factory exists, and this constructor requires the started runtime. The
constructor reads the stored value and does no I/O. A version the runtime did not report, or one that does not
parse, is not verified, so `MaxToolTurns` is not declared. `CompleteAsync` over this factory therefore starts
nothing, creates no model session and sends nothing before it refuses an unsupported option.

**A session seeded with no tools is the no-tools posture**, and what a tool-free call
(`CompleteAsync` over this factory) runs on. The seed's empty list reaches `BuildEngineSessionConfig`,
which derives the empty allow-list, the excluded built-ins and the permission handler that approves
nothing, and the production opener refuses the session unless the runtime lists no tool on it. See
*The No-Tools Posture* in *CopilotAgentFactory Unit Design*.

**The selection's window is the ceiling.** `Ceiling(maxWindowTokens, selection)` returns the ceiling
stated directly or the selection's `ContextWindowTokens`, and refuses both with `ArgumentException`
"State the window ceiling either as maxWindowTokens or in the model selection, not both." The
selection's window was validated against the chosen tier when the selection was made, so it is
already no larger than the model provides. Either way it only ever lowers what a session accounts
against, and it is never sent to the runtime. A live session reports the tier's prompt budget, which
is smaller than the tier's total window; see *CopilotModelCatalog Unit Design*, "Context Tiers and the
Reported Limit".

**Parameter ordering.** The working directory, the selection and the credit ceiling are trailing optional parameters, so
every existing positional call keeps binding to the parameter it always bound to.

**The AI-credit ceiling rides on the creation request.** `BuildProviderSessionConfig` sets
`Execution.Limits.MaxAiCredits` on the creation options when a ceiling was given, and sets no limit otherwise, so
the runtime applies it to a session that has used nothing and no turn can run before it is in force. Each session a
rotation creates starts a fresh accounting window under the same ceiling. The factory hands the same value to the
session, which reports it as the `ConfiguredSessionMaxAiCredits` of every call. A runtime that refuses the creation
(below its minimum, or for any other reason) fails the creation, relayed redacted like every open failure.
The SDK also offers a later session-options update, which is deliberately not used: it cannot clear or restore a
limit per request, so it could not honor a ceiling set per call.

**Preconditions:** `runtime` is not null and not disposed; any stated window ceiling is one or greater; any stated
AI-credit ceiling is finite and at least 30; a model is named at most once and a window ceiling stated at most once.

**Postconditions:** A factory ready to create sessions, owning nothing disposable.

#### The CopilotProviderSessionFactory Constructor (CopilotChannelOpener, string?, int?, string?, ModelSelection?, CopilotSignInPlan?, string?, bool, TimeProvider?, double?)

**Purpose:** The test seam.

**Algorithm:** Reject a null opener, refuse an ambiguous selection and an unacceptable AI-credit ceiling as the public
constructor does, and record the opener, the model, the ceiling, the working directory, the selection and the optional
sign-in, runtime version, tool-turn verdict, clock and AI-credit ceiling (a test states each directly), and build
`Capabilities` from the verdict exactly as the public constructor does. The model it records as requested is the
named model, else the selection's. The SDK's session type is sealed with a
non-public constructor and no virtual members, and its client type is sealed, so nothing above them can be exercised
without a live runtime and credentials unless the opening of a session is injectable. See *Why a Turn-Channel Seam
Exists* in *AgentKitAgentsCopilot System Design*.

**Preconditions:** `opener` is not null.

**Postconditions:** As above.

#### Capabilities

**Purpose:** Declare, before any session exists, the per-call options a session of this factory honors, so Core's
`CompleteAsync` can refuse an unsupported option before it creates one.

**Algorithm:** Return the value built at construction. The property reads a field: it creates no session, does no I/O
and contacts neither the runtime nor a model. Core reads it, in `CompleteAsync` and `CompleteAsync<T>`, to refuse an
option that is not declared (`ProviderOptionNotSupportedException`) or a value outside its limits and to choose the
structured-output mode, all before the factory is asked for a session. Core prepares the options once against this
profile, so an AI-credit ceiling cannot be asked for per call, and a native structured-output preference is refused
here because no schema mode is declared. A session's own preparation against the same profile stays as the second
line.

**Preconditions:** None.

**Postconditions:** The one profile instance every session this factory creates also publishes.

#### CreateAsync(ProviderSessionSeed seed, CancellationToken cancellationToken)

**Purpose:** Turn one seed into a live, seeded, confined Copilot session.

**Algorithm:** Reject a null seed and a canceled token. Build the observer **first** and hand it to
the session options, together with the model, the working directory and the selection, so the SDK registers it on
the session before the create request is issued and the very first turn's events are caught. Open
the session — the only awaited allocation — through `CopilotSignIn.RelayAsync` with the runtime's
sign-in, so a failure of the create request, such as a lost connection quoting the runtime's
standard error or an RPC error carrying the runtime's data, is relayed as a redacted copy of the
same kind, never the SDK's own exception; a clean cancellation passes unchanged. Then, under a
guard, check cancellation once more and
construct the provider session, handing it the composed history preamble so the first message it
sends carries the record, the sign-in its refusals redact with, the capabilities profile, the runtime version,
the requested model, clock and AI-credit ceiling its call metadata needs; on any failure, release the
session that was opened and rethrow.

**The order is what keeps nothing unowned.** Between the create request returning and the provider
session taking ownership there is a window in which the runtime holds a session nothing references,
and a cancellation arriving in that window would otherwise discard the only handle to it. That is
the same window `CompactingAgentSession` guards when it adopts a replacement, guarded the same way.

**Preconditions:** `seed` is not null; cancellation has not been requested.

**Postconditions:** A session confined to the seeded tools, governed by the seeded instructions, and
holding the seeded history ready to travel on its first message; or nothing, with no session left
behind on the runtime.

#### BuildProviderSessionConfig(seed, Action&lt;SessionEvent&gt; onEvent, string? model, string? workingDirectory, ModelSelection? selection, double? maxAiCredits)

**Purpose:** Build the `CreateSessionOptions` one seed produces.

**Algorithm:** Take the seed's instructions as the system message's content — unchanged, and alone — hand them
with the seeded tools, the model, the working directory and the selection to
`CopilotAgentFactory.BuildEngineSessionConfig` — which refuses a tool named like a runtime built-in,
derives the source-qualified allow-list, withholds the runtime's injection channels, pins the permission
mode, installs the default-deny permission handler, applies the model, the selection's effort and tier
when chosen, and the working directory, and
raises the runtime's own compaction threshold clear of the engine's rotation point — then set the
observer's handler as `Events.OnEvent`, and, when an AI-credit ceiling was given, set it as
`Execution.Limits.MaxAiCredits` (no limit is set otherwise). The method does not validate the ceiling: the factory's
constructor does.

The seeded history is deliberately **not** part of what this method builds. Passing the instructions
through untouched is what makes a session the engine drives configured byte for byte as the agent
path configures one: nothing a tool returned reaches the configuration at all.

The whole confinement comes from the agent factory rather than from here. A second allow-list
derivation is the drift this package exists to prevent, so there is not one; see *CopilotAgentFactory
Unit Design*.

Exposed as a seam so a test can assert what a rotation actually configures — the derived allow-list,
the raised runtime compaction threshold, the registered observer, the working directory and the
instructions-only system-message content — without a live client, for the same reason `BuildSessionConfig` is
exposed.

**Preconditions:** `seed` is not null; its tools carry no duplicate names and no built-in tool's name.

**Postconditions:** Fresh session options a Copilot session can be created from, carrying no part of
the seeded history.

#### ComposeHistoryPreamble(ProviderSessionSeed seed)

**Purpose:** Render the seeded history into the preamble the session's first message will carry.

**Algorithm:** Reject a null seed. A seed with no history composes to nothing at all — so the first
message of such a session is sent exactly as the caller wrote it, and a record around nothing never
tells a model that a conversation happened when none had. Otherwise each entry is rendered to its
transcript line and joined, and the joined lines are placed between the fixed opening and closing
lines.

Internal rather than private, because what it composes is what a rotation actually sends and a test
asserts on it directly — the configuration no longer carries it.

**Preconditions:** `seed` is not null.

**Postconditions:** The rendered record, or null when the seed carries no history.

### Error Handling

| Condition | Handling |
| --- | --- |
| Null `runtime` or `opener` | `ArgumentNullException` propagates |
| Disposed `runtime` | `ObjectDisposedException` propagates |
| `runtime` disposed after construction | `ObjectDisposedException` from the next `CreateAsync`; nothing started |
| Window ceiling below one | `ArgumentOutOfRangeException` propagates |
| Both a model name and a selection | `ArgumentException` naming `selection` propagates |
| A selection of another provider's model | `ArgumentException` naming `selection` propagates |
| A ceiling stated both directly and in the selection | `ArgumentException` naming `selection` propagates |
| A selection carrying an output limit | `ArgumentException` naming `selection` propagates |
| Null `seed` | `ArgumentNullException` propagates |
| Cancellation before opening | `OperationCanceledException`; nothing is opened |
| Cancellation after opening | `OperationCanceledException`; session released |
| Opener returned null | `InvalidOperationException` propagates |
| Opening the session fails | Relayed as a redacted copy of the same kind (`RelayAsync`); nothing to release |
| Two seeded tools carry one name | `ArgumentException` propagates |
| A seeded tool carries a built-in tool's name | `ArgumentException` propagates |
| An option the factory does not declare | `ProviderOptionNotSupportedException`; no session created |
| A credit ceiling not finite or below 30 | `ArgumentOutOfRangeException` at construction |
| The runtime refuses the creation | Redacted copy relayed; nothing to release |

### Dependencies

- **AgentKitCore** — supplies `IProviderSessionFactory`, `ProviderSessionSeed` and
  `TranscriptEntry`; see *ProviderSession Unit Design*; and `ModelSelection`; see *ModelSettings Unit
  Design*.
- **CopilotAgentFactory** — supplies the single confinement path every session in this package is
  built through; see *CopilotAgentFactory Unit Design*.
- **CopilotSessionObserver** — registered on each session before it is created; see
  *CopilotSessionObserver Unit Design*.
- **CopilotTurnChannel** — opens and owns each runtime session; see *CopilotTurnChannel Unit
  Design*.
- **CopilotRuntime** — the runtime every session runs on, whose client the opener reads at each open
  and release, and whose sign-in every session redacts its refusals with; see *CopilotRuntime Unit
  Design*.
- **CopilotSignIn** — the sign-in plan type handed to every session, and the relay of a failure to
  open a session redacted (`RelayAsync(operation, plan)`); see *CopilotSignIn Unit Design*.
- **Microsoft.Copilot.SDK** — supplies `CopilotClient`, `CreateSessionOptions` and the session event
  type; see *Microsoft.Copilot.SDK Design*.

### Callers

An application constructs one and hands it to `CompactingAgentSession.CreateAsync`, which calls it
once at the start of a conversation and again at every rotation.
