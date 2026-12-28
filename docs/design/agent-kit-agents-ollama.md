# AgentKitAgentsOllama System Design

![AgentKit Ollama Agents Structure](AgentKitAgentsOllamaView.svg)

The AgentKitAgentsOllama system makes the context window a conversation on an Ollama model is
accounted against the window the Ollama instance is actually using — by asking the server to run at
a size the application chose, and by reporting the size a running instance is using when none was
chosen — and describes the models the server holds as a model catalog. It also reports what the server's
catalog says about the model that answered a call, states Ollama's wire limits as a capability profile,
and refuses a seed Ollama would silently change, so a call recorded for audit is exact.

## Purpose

Ollama is reached through AgentKitAgentsChatClient, because an Ollama client is an `IChatClient`.
There is one thing about Ollama that the generic adapter cannot supply: an `IChatClient` publishes
no context window, so `ChatClientProviderSessionFactory` must be told one — and the application has
to obtain it from somewhere.

Getting it wrong is costly in a specific direction. Too low, and the session rotates earlier than it
needed to, which costs summarizer calls. Too high, and it rotates *after* the server has already
discarded the start of the conversation: history is lost, nothing reports an error, and no later
turn can tell. That asymmetry is the reason this system exists rather than a constant.

The decisive fact about Ollama is that a model has two context lengths and only one of them is
enforced. The model file publishes a maximum; the server decides at load time what the running
instance will use. The published figure describes the file and is routinely far larger than what the
instance runs at, so this system never accounts against it. Only two figures are honest: the one the
application asked the server to run at, and the one the running instance reports. Where neither is
available, a conservative default is reported and named as an assumption.

The server is also the only source for which of its models can run an agent and which can see. An
application with a model picker needs that list, and needs a window the model cannot honor refused
before a session starts. The catalog reads the server's own description of each model for this, and
it reads the trained length **only** as the ceiling a stated window is refused above.

A call that is to be audited needs two more things from Ollama. A tag such as `qwen3:8b` is a moving
name — the same tag can point at different weights after a pull — so the call record carries what the
server's catalog said about the model that answered: its name and content digest, which Ollama's listing
of installed models carries and its description endpoint does not, and when that was observed. It is
an observation, not a version: it says that, at observation time, this installed name had this digest,
which does not prove the call ran those weights. And the Ollama client library narrows a 64-bit seed
to 32 bits without checking, which would run a call with a different seed than the one recorded; such a
seed has to be refused rather than changed. `ChatClientProviderSessionFactory` infers nothing from a
provider's name, so this package states the Ollama limit once, as a capability profile whose seed range
is 32 bits, and a host that passes the profile to the factory has the seed refused before a session
exists. The decorator refuses the same seed through the same profile as defense in depth for a raw client
called without that factory, so both compositions raise the identical exception. Both are Ollama-specific,
so both live here.

Ollama will answer, and will take direction, but only through Ollama's own APIs — which is what
makes this a package rather than a helper inside the chat-client adapter. That adapter serves every
`IChatClient` provider and must stay free of any one of them; see *AgentKitAgentsChatClient System
Design*.

The system deliberately stops at these four jobs. It does not wrap `ChatClientProviderSessionFactory`
in a convenience factory: once the window is known, configuring a session with it is one line of
ordinary chat-client use, and a wrapper would add a type without adding a capability.

## Dependency Isolation

This system carries `OllamaSharp`, and carrying it is its whole justification as a separate package.
AgentKitAgentsChatClient must not acquire a provider-specific dependency — an application reaching
OpenAI or AI Foundry through that adapter would take an Ollama client library it never calls — so
the Ollama-specific code lives here instead. The system references `OllamaSharp`, the
provider-neutral chat abstractions it decorates, and AgentKitCore. It references Core for the
provider-neutral model types — `ModelInfo`, `CachingModelCatalog` and `ModelSelection` — that appear
on the catalog's surface and on the reading's selection overload. Core depends only on the chat
abstractions this system already references, so the reference adds no agent runtime. The system
takes no reference on either provider adapter.

## Architecture

The system is four units, one for each job. The reading and the decorators need nothing of each
other; the catalog and the reading share only the tag-normalization helper and the catalog's provider
id, and the call-metadata decorator shares only that helper. A subsystem layer between them would cost
a requirements file, a design document, a verification document and a
review-set without removing anything anyone has to review.

- **OllamaContextWindow (Unit)** — the discovered window and its source, the conservative fallback,
  the reading of the server, and the pure precedence function that chooses among what it reported.
- **OllamaContextSizingChatClient (Unit)** — a decorator over the application's chat client that
  names the chosen context length on every request it forwards, so the instance the server runs is
  the one the session accounts against.
- **OllamaModelCatalog (Unit)** — describes the models the server holds: what each can do, whether an
  agent can run on it, the efforts it accepts, and its trained length as a ceiling. It shares the
  tag-normalization helper with `OllamaContextWindow`, so a bare model name resolves the same way in
  both, and supplies the provider id the reading's selection overload checks.
- **OllamaCallMetadataChatClient (Unit)** — a decorator over the application's Ollama chat client
  that stamps a catalog observation of the model the response reports, read from the server's
  installed-model listing and cached for a limited time, on the response under the catalog-observation
  key the chat-client adapter reads, leaves it unreported rather than failing the call when it cannot
  be found, and refuses a seed outside the 32-bit range before anything is forwarded. The unit also
  holds `OllamaCallCapabilities`, the helper that builds the capability profile of an Ollama
  composition with that seed range; the decorator's seed guard refuses through the same profile.

The reading and the decorator meet only in the application that composes them, and only through one
integer: the window the
application ends up with — stated by it, or read back from the running instance, or assumed — is
handed to the decorator and, where it was stated, to the reading as well, which is why the reading
reports such a figure as `Stated` without asking the server about it.

The split inside `OllamaContextWindow` is the other design decision worth naming: reading the server
and choosing among what it said are separate operations, so the whole precedence — which is the part
that can be subtly and silently wrong — is exercisable without a server.

## External Interfaces

- **`OllamaContextWindow.ReadAsync`** — inbound, called by the host. Takes an Ollama client, a model
  name and an optionally stated window. Performs network I/O; tolerates the server query failing;
  propagates cancellation.
- **`OllamaContextWindow.ReadAsync(client, ModelSelection, cancellationToken)`** — inbound, called by
  the host with a selection from the catalog. Takes the model and the stated window from the
  selection, and refuses a selection of another provider's model.
- **`OllamaContextWindow.Select`** — inbound, called by the host or by `ReadAsync`. Takes what the
  server reported. Pure; contacts nothing. Its signature no longer carries a model-metadata
  argument, which is a breaking change from the previous shape and is the point of this design
  rather than a consequence of it.
- **`OllamaContextWindow`** — outbound. A token count, always positive, and the source it came from.
- **`OllamaContextSizingChatClient`** — inbound, constructed by the host around the client it
  already owns. Presents `IChatClient`, so it composes anywhere that interface is accepted.
- **`OllamaModelCatalog`** — inbound, constructed by the host over its Ollama client. Presents
  Core's `IModelCatalog` — `ListAsync`, `GetAsync` and `RefreshAsync` — and so serves Core's
  `SelectAsync` gate. Cached for five minutes; performs network I/O on a read.
- **`OllamaCallMetadataChatClient`** — inbound, constructed by the host around the Ollama chat client
  it already owns, with the Ollama client used for the lookup. Presents `IChatClient`. Performs
  network I/O on a listing, at most once per model per lifetime; the lookup failing is not an error.
- **`OllamaCallCapabilities.Create`** — inbound, called by the host with the options its backend
  honors and optional ceilings. Pure; returns the `ProviderCapabilities` profile to hand to
  `ChatClientProviderSessionFactory`.
- **Ollama HTTP API** — outbound, through `OllamaSharp`. The running-models query, which is
  optional; the chat requests the application sends, which carry the chosen context length; the
  model listing (`/api/tags`), which the catalog reads for the models themselves and the call-metadata
  decorator reads for the catalog observation; and, for the catalog only, each model's description
  (`/api/show`).

The window is delivered as a plain integer on the returned record, so a host hands it to
`ChatClientProviderSessionFactory` directly. The decorator presents only `IChatClient`. None of this
system's types appear in the session the application goes on to build.

## Dependencies

- **OllamaSharp** — supplies the Ollama client interface, the running-models report, and the
  translation of a named context-length option into the Ollama request's own options block; for the
  catalog, the model listing (`ListLocalModelsAsync`) and each model's description
  (`ShowModelAsync`); for the call-metadata decorator, the digest each listed model carries; and the
  mapping of a provider-neutral reasoning effort to Ollama's `think`
  option. See *OllamaSharp Design*.
- **Microsoft.Extensions.AI.Abstractions** — supplies `IChatClient`, `ChatOptions` and the
  delegating chat-client base the sizing decorator is built on. Referenced directly because these
  types appear on this system's own public surface.
- **AgentKitCore** — supplies `ModelInfo`, `CachingModelCatalog` and `ModelSelection`, which appear
  on the catalog's surface and on the reading's selection overload, and `ProviderCallMetadata`, whose
  catalog-observation key the call-metadata decorator stamps under, `ProviderCatalogObservation`, the
  stamped value, and `ProviderCapabilities` with `ProviderOptionLimits`, which the capability profile
  helper builds and the seed guard prepares calls against.

The system depends on nothing else — not either provider adapter.

## Risk Control Measures

The risk this system is a control for is a session told a window larger than the server enforces,
which loses conversation history with no error raised anywhere. Five measures bound it:

- **A published maximum is never used as the window to account against.** The only figure the
  reading will report from the server is one describing the running instance. What the model file
  could support is not asked for by the reading at all, so it cannot leak into the account through
  any path. The catalog reads it, but only as a ceiling.
- **A stated window above the trained length is refused.** The catalog reports the trained length as
  the model's ceiling, and validation refuses a chosen window above it before any request is sent.
- **The reported size is asked for on every request.** Whichever rung produced it, the window the
  application will account against is put on each request the run sends, so the instance is
  loaded at it and reloaded at it, and the reported figure is true rather than merely asserted. Why
  a discovered window needs this as much as a stated one is argued in *OllamaContextSizingChatClient
  Unit Design*.
- **The fallback is conservative and is named as assumed.** When nothing can be read the reported
  figure errs low, and its source says it was not measured, so a host can present or refuse it.
- **A loaded model that is not the named one is never used.** A window borrowed from another model
  would carry the confidence of a reading while being wrong, which is the worst available failure.

No segregation beyond the package boundary is required: the system performs no privileged operation,
writes nothing, and holds no state between calls beyond the call-metadata decorator's short-lived
observation cache.

A second, smaller risk is a call recorded as made with a seed or by a model it was not. Two measures
bound it: **a seed Ollama would silently change is refused** before anything is sent (first through the
Ollama capability profile a host hands the chat-client adapter's session factory, and then by this package's
decorator through the same profile, as defense in depth), and **a catalog observation is never presented as a
model version** — a missing digest is reported as not reported, never invented, a cached observation says so
and keeps its original time, and a failed lookup never fails the call it describes.

## Data Flow

One integer reaches the session factory, and the same integer is put on every chat request. Where the
application stated it, the reading short-circuits; where it did not, the running instance is asked:

```text
stated size ──▶ ReadAsync (short-circuits) ──▶ (tokens, Stated) ──┐
                                                                  ├──▶ session factory
no stated size ──▶ model name ──▶ list running models ──▶ Select ─┘
                                        │
                                        └──▶ (tokens, LoadedModel | Assumed)

(tokens, any source) ──▶ sizing decorator ──▶ every chat request names the context length
```

A selection from the catalog reaches the same path. Its chosen window, already checked against the
trained length, is the stated size:

```text
selection ──▶ ReadAsync(selection) ──▶ (selection's window, Stated) or the running-instance path
```

The running-models query may fail; a failure contributes nothing and the conservative default is
reported as assumed. Cancellation is not treated as a failure — it stops the read rather than
yielding an assumed window. A stated size is never confirmed against the server at run time: asking
what a model would be loaded at is not free of consequence, and discovery must not change the thing
it was asked to observe.

## Design Constraints

- **Platform**: .NET 10 and .NET 11, on Windows, Linux and macOS.
- **Network**: `ReadAsync` requires a reachable Ollama server to produce anything better than the
  assumed default; `Select` requires none; the sizing decorator performs no I/O of its own, and the
  call-metadata decorator reads the installed-model listing, degrading to not reported when it
  cannot.
- **Security**: no credentials are held or transmitted by this system; the client is the
  application's, configured and owned by it, and is never disposed by the reading.
- **Thread safety**: the reported window is immutable and `Select` holds no state, so both are safe
  for concurrent use; `ReadAsync` and the decorator are as safe as the client they were handed.
- **Regulatory**: the system's requirements trace to the `AgentKit-Provider-Ollama` capability,
  which promises a guarded agent on a model served by Ollama carrying a conversation past the
  window that server enforces; the agent and the session half of that promise are delivered by
  AgentKitAgentsChatClient, and this system supplies the window figure and makes it true. The
  catalog and the selection overload also trace to the `AgentKit-ModelSelection` capability. See
  *AgentKit Product Capability Design*.

## Document Conventions

Throughout this document:

- Class names, method names, property names, and file names appear in `monospace` font.
- The word **shall** denotes a design constraint that the implementation must satisfy.
- Text tables are used in preference to diagrams, which may not render in all PDF viewers.
