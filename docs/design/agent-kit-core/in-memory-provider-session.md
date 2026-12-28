## InMemoryProviderSession

![AgentKit Core Structure](AgentKitCoreView.svg)

### Purpose

`InMemoryProviderSession` is the built-in provider-session implementation that contacts nothing. It
lets repository tests exercise creation, usage reporting, rotation evidence and disposal without a live
provider.

### Data Model

`InMemoryProviderSession` public surface:

- **`Seed`** (`ProviderSessionSeed`) — The seed used to create this session.
- **`WindowTokens`** (`int`) — Pretend provider context window.
- **`FixedOverheadTokens`** (`int`) — This session's own count of what its seeded instructions and
  tool declarations occupy.
- **`History`** (`IReadOnlyList<TranscriptEntry>`) — Live read-only view of seeded and accepted
  entries.
- **`TurnCount`** (`int`) — Number of accepted turns.
- **`IsDisposed`** (`bool`) — Whether disposal has occurred.
- **`Capabilities`** (`ProviderCapabilities`) — Declares no per-call option, under the provider name
  `in-memory`.

`InMemoryProviderSessionFactory` public surface:

- **`DefaultWindowTokens`** (`const int`) — The window created sessions pretend to have when none is
  given: large enough that a test not about the window does not accidentally rotate, small enough
  that one which is can reach it cheaply.
- **`WindowTokens`** (`int`) — Window passed to created sessions.
- **`Capabilities`** (`ProviderCapabilities`) — The same declaration of no option, shared with the
  sessions through one internal instance so the two cannot diverge. Reading it creates no session.
- **`Sessions`** (`IReadOnlyList<InMemoryProviderSession>`) — Snapshot of created sessions, oldest
  first.

The responder delegate maps an incoming message to a `ProviderTurn`. If none is supplied, the default
responder acknowledges the message. The session implements the option-aware `SendAsync` and keeps the
send without options as a convenience that forwards to it with the default options.

### Key Methods

#### The InMemoryProviderSession Constructor

**Purpose:** Create an in-memory provider session from a seed and responder.

**Algorithm:** Validate seed, responder and positive window. Copy seed history into the live history
list. Count the fixed overhead from the seeded instructions and tool declarations with this session's
own counter - four characters to the token, plus a flat per-item allowance standing in for the
framing a real provider wraps around a declaration.

**Preconditions:** `seed` and `responder` are not null; `windowTokens` is positive.

**Postconditions:** The session is ready to accept messages and can answer for its own window.

#### CurrentUsage

**Purpose:** Answer for this session's own window, as every adapter does.

**Algorithm:** Count the tokens of the current history with this session's own counter, add the fixed
overhead, saturate each figure at the largest token count so the total is never below the
conversation it contains, and return a `ContextUsage.FromProvider` reading carrying both.

**Preconditions:** None beyond construction invariants.

**Postconditions:** The reading is produced through `FromProvider` because, from the engine's point
of view, that is exactly what it is: a session answering for its own window in the shape a real
adapter uses.

#### SendAsync(string message, ProviderCallOptions options, CancellationToken cancellationToken)

**Purpose:** Accept a message, produce a provider turn, and append the whole exchange to memory.

**Algorithm:** Reject null message and disposed state. Prepare the options through `Capabilities`, which
declares no option, so anything but the default is refused. Reject cancellation. Note the start time and a
timestamp. Run the responder before editing history. Check cancellation again. When the responder's turn was
constructed with no metadata — judged by whether metadata was supplied, not by comparing the value, so a
responder that explicitly supplies the unreported record is not mistaken for one that supplied none — replace
the turn with one carrying the same answer
and entries and a metadata record naming the provider `in-memory`, with the real start time and the elapsed
duration, and every other fact not reported; a turn whose responder supplied metadata is kept as it is.
Append the user message and turn entries together, then increment `TurnCount`. The send without options
forwards here with `ProviderCallOptions.Default`.

**Preconditions:** `message` and `options` are not null; the session is not disposed; cancellation has not
been requested.

**Postconditions:** On success, history contains both the user message and response entries, and the
returned turn carries metadata: the responder's, or the in-memory description. If an option is refused, the
responder throws or cancellation is observed, history is unchanged.

#### Capabilities

**Purpose:** Declare the per-call options this session honors.

**Algorithm:** A fixed declaration of no option under the provider name `in-memory`, because the session
contacts nothing.

**Postconditions:** A call that asks for an option is refused by the send before the responder runs, so
nothing is recorded. The factory declares the same nothing, so a call made through `ProviderCompletion` is
refused earlier still, before the factory creates, and records, a session.

#### DisposeAsync()

**Purpose:** Mark the session disposed and clear observable history.

**Algorithm:** Set `IsDisposed` true and clear the backing history list. Repeated disposal is allowed.

**Preconditions:** None.

**Postconditions:** Later sends fail, and tests can observe that the session was released.

#### InMemoryProviderSessionFactory.CreateAsync(ProviderSessionSeed seed, CancellationToken cancellationToken)

**Purpose:** Create and remember an in-memory session.

**Algorithm:** Validate seed and cancellation, create the session, append it to the factory's session
record under a lock, and return it as `IProviderSession`.

**Preconditions:** `seed` is not null; cancellation has not been requested.

**Postconditions:** `Sessions` includes the created session in creation order.

### Error Handling

- **Null seed or responder** — `ArgumentNullException` propagates.
- **Non-positive window** — `ArgumentOutOfRangeException` propagates.
- **Responder returns null** — `InvalidOperationException` propagates.
- **Disposed session send** — `ObjectDisposedException` propagates.
- **Cancellation before or after responder execution** — `OperationCanceledException` propagates and
  history is unchanged.
- **Option set on a call** — `ProviderOptionNotSupportedException` propagates before the responder runs,
  because this session honors none; through `ProviderCompletion` it propagates before a session is created.

### Dependencies

- **ProviderSession** — Implements `IProviderSession` and uses seeds and turns.
- **ProviderCallOptions** — Supplies `ProviderCapabilities`, which this session declares empty.
- **ProviderCallMetadata** — Supplies the record this session stamps on a turn that has none.
- **ContextUsage** — The shape this session answers `CurrentUsage` with.
- **TranscriptEntry** — Stores in-memory history.

### Callers

The repository's tests use the in-memory provider to verify lifecycle and rotation behavior without a
model. It is part of the public surface rather than a test fixture, because an application author
writing a summarizer, choosing a verbatim tail length or acting on the reported compaction level
needs the same ability to exercise a session without a live model.
