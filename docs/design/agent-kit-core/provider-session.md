## ProviderSession

![AgentKit Core Structure](AgentKitCoreView.svg)

### Purpose

`ProviderSession` defines the provider-adapter seam. The compaction engine never calls a provider API
directly; it creates seeds, sends messages through a provider session, records provider turns, and
asks a factory for replacements.

### Data Model

`ProviderSessionSeed` properties:

- **`Instructions`** (`string?`) — System instructions, or null for none.
- **`Tools`** (`IReadOnlyList<AIFunction>`) — Owned read-only copy of the tools.
- **`History`** (`IReadOnlyList<TranscriptEntry>`) — Owned read-only copy of seed history, most
  stable first.

`ProviderTurn` properties:

- **`ResponseText`** (`string`) — Provider answer; never null and may be empty.
- **`Entries`** (`IReadOnlyList<TranscriptEntry>`) — History entries produced by the turn, always
  ending with the answer exactly once.
- **`Metadata`** (`ProviderCallMetadata`) — What the call did, for audit; never null. A turn whose
  adapter supplied none carries `ProviderCallMetadata.Unreported()`.
- **`MetadataSupplied`** (`bool`, internal) — Whether the constructor was given metadata rather than
  defaulting it. Metadata compares by value, so the default and an explicitly supplied unreported
  record cannot be told apart by comparison; the in-memory session reads this instead.

`IProviderSession` is one live provider conversation and inherits `IAsyncDisposable`. It answers
`CurrentUsage` — how much of its provider's window it occupies and out of how much —
without contacting the provider. It also requires per-call options to be honored or refused:

- **`Capabilities`** (`ProviderCapabilities`) — Abstract. The per-call options the session honors: the same
  profile its factory declares.
- **`SendAsync(string, ProviderCallOptions, CancellationToken)`** — Abstract. Sends a message with per-call
  options, preparing them through `Capabilities` before anything is sent.
- **`SendAsync(string, CancellationToken)`** — A default member that forwards to the option-aware send with
  `ProviderCallOptions.Default`; an implementation does not override it. An implementing class that has a
  public constructor and is held by its concrete type repeats it, because a default interface member is not
  reachable through the class.

`IProviderSessionFactory` creates a live provider session from a seed. It also requires one declaration:

- **`Capabilities`** (`ProviderCapabilities`) — Abstract. The per-call options, and the value limits, the
  sessions this factory creates honor, readable **without creating a session or doing any I/O**. A composition
  that honors nothing declares `ProviderCapabilities.None` explicitly. A declaration is never wider than the
  sessions' own, and a fact only learned at run time (such as a runtime version) must be known to the factory
  when it is constructed or be left undeclared. It lets `ProviderCompletion` refuse an unsupported option
  before any session is created.

### Key Methods

#### The ProviderSessionSeed Constructor

**Purpose:** Capture the complete state a replacement provider session needs.

**Algorithm:** Require tools and history, reject null entries, copy both collections into owned
read-only storage, and store instructions.

**Preconditions:** `tools` and `history` are not null and contain no null entries.

**Postconditions:** The seed is immutable. Later caller mutations cannot change what an adapter sees.

#### ProviderTurn(string responseText, IReadOnlyList&lt;TranscriptEntry&gt;? entries, ProviderCallMetadata? metadata)

**Purpose:** Record what a provider turn produced and ensure the answer is present exactly once.

**Algorithm:** Require `responseText`, reject null supplied entries, and inspect the final supplied
entry. If it is an assistant entry whose text equals the response, reuse the supplied entries;
otherwise append an assistant entry carrying the response. Keep the supplied metadata, or
`ProviderCallMetadata.Unreported()` when none was supplied, remembering which of the two happened
(`MetadataSupplied`).

**Preconditions:** `responseText` is not null; supplied entries contain no null entries. Both
`entries` and `metadata` are optional.

**Postconditions:** `Entries` is never empty and ends with the answer exactly once. `Metadata` is
never null.

#### IProviderSession.SendAsync(string message, CancellationToken cancellationToken)

**Purpose:** Send one message with no per-call options.

**Algorithm:** Forward to the option-aware send with `ProviderCallOptions.Default`.

**Preconditions:** `message` is not null and the provider session has not been disposed.

**Postconditions:** As for the option-aware send, with no option set.

#### IProviderSession.SendAsync(string message, ProviderCallOptions options, CancellationToken cancellationToken)

**Purpose:** Send one message with per-call options and return the provider turn. An option is honored or
refused, never ignored.

**Algorithm:** Adapter-specific. An adapter declares the options it honors through `Capabilities` and
prepares every call with `ProviderCapabilities.Prepare` before it sends, which refuses an undeclared option
with `ProviderOptionNotSupportedException` and an invalid or out-of-range value with
`ArgumentOutOfRangeException`. The implementation should include any tool calls and results in the returned
entries so the engine's transcript matches the provider conversation.

**Preconditions:** `message` and `options` are not null; the session has not been disposed.

**Postconditions:** On success, the provider session has accepted the turn and the returned turn describes
the exchange and carries its metadata. On a refusal nothing was sent, so the call can be repeated without the
option.

#### IProviderSession.Capabilities

**Purpose:** Declare which per-call options the session honors.

**Algorithm:** Adapter-specific. The session holds the same immutable profile as its factory.

**Postconditions:** The declaration is what the session prepares each call against, and what callers,
including the completion API, check options against.

#### IProviderSession.CurrentUsage

**Purpose:** Report how much of the provider's context window this session occupies and out of how
much.

**Algorithm:** Adapter-specific, and answered from what the last exchange already revealed rather than
by contacting the provider, so reading it is free and cannot fail. An adapter whose provider publishes
current and limit counts passes them through; one whose provider publishes only a context length
counts occupancy against the window it was told at construction; one whose provider reveals nothing
estimates and owns that choice. An adapter that can distinguish the conversation from the system
prompt and tool declarations passes that split, rather than leaving it to be inferred.

**Preconditions:** The session has been created and not yet disposed.

**Postconditions:** The reading is the one token figure the engine consumes. Because the window, the
overhead and the conversation all come from it, the rotation trigger is computed in a single currency.

#### IProviderSessionFactory.Capabilities

**Purpose:** Declare, before any session exists, which per-call options and value ranges the sessions the
factory creates honor.

**Algorithm:** Adapter-specific, and answered from what the factory already knows: reading it must not create a
session, send anything, block or do I/O. A factory about which nothing is known declares
`ProviderCapabilities.None`, so it refuses every option instead of ignoring it, and still serves a plain call.

**Postconditions:** The declaration is what the completion API checks options against before it creates a
session. It must not name an option, or a range, its sessions would refuse; the factory passes its one
immutable profile to every session it creates. A session whose own profile is narrower still refuses what it
does not honor.

#### IProviderSessionFactory.CreateAsync(ProviderSessionSeed seed, CancellationToken cancellationToken)

**Purpose:** Create a live provider session carrying the seeded instructions, tools and history.

**Algorithm:** Adapter-specific. Ownership of the returned session passes to the caller.

**Preconditions:** `seed` is not null.

**Postconditions:** The returned provider session is ready for the next message and must eventually be
disposed by the caller.

### Error Handling

- **Null tools, history, response text, message or seed** — `ArgumentNullException` propagates.
- **Null entry inside tools, history or turn entries** — `ArgumentException` propagates.
- **Option the session does not honor** — `ProviderOptionNotSupportedException` propagates, before
  anything is sent. A value outside a range the declaration allows throws `ArgumentOutOfRangeException` the
  same way.
- **Option the factory does not honor** — refused by the caller from `IProviderSessionFactory.Capabilities`
  before any session is created, with the same exceptions.
- **Disposed provider session** — The adapter throws `ObjectDisposedException`.
- **Cancellation** — The adapter propagates `OperationCanceledException`.

### Design Constraints

- The factory must be safe for concurrent use.
- A provider session serves one conversation and need not be safe for concurrent use.
- Every provider session answers for its own context window, however its provider allows: reading the
  figures from a native API, counting against a window it was told once, or estimating and owning
  that choice.
- The seed history is most-stable-first: coarse records first, then verbatim turns.
- Options are honored or refused, never ignored. `Capabilities` and the option-aware `SendAsync` are required
  members, so an implementer cannot leave options out and silently drop one. The send without options only
  forwards the default options.
- A factory's `Capabilities` is never wider than its sessions' and needs no session and no I/O to read; the
  factory and its sessions share one profile instance.
- The interface API is 0.x. Its members may change in a later 0.x release; no stable 1.0 contract is
  claimed.

### Dependencies

- **TranscriptEntry** — Shared history currency.
- **ContextUsage** — The shape `CurrentUsage` answers with.
- **ProviderCallOptions** — Supplies `ProviderCallOptions` and `ProviderCapabilities`, which the
  options-bearing send and `Capabilities` use; see *ProviderCallOptions Unit Design*.
- **ProviderCallMetadata** — Supplies the record a turn carries; see *ProviderCallMetadata Unit Design*.
- **Microsoft.Extensions.AI.Abstractions** — Supplies `AIFunction`.

### Callers

`CompactingAgentSession` creates seeds, sends messages through `IProviderSession`, and calls the
factory on creation and rotation. `ProviderCompletion` creates tool-free sessions and sends through the
options-bearing member; see *ProviderCompletion Unit Design*. Provider adapters implement this unit.
