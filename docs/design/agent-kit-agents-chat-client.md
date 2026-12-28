# AgentKitAgentsChatClient System Design

![AgentKit ChatClient Agents Structure](AgentKitAgentsChatClientView.svg)

The AgentKitAgentsChatClient system builds a Microsoft Agent Framework agent from any
`Microsoft.Extensions.AI` `IChatClient` and a supplied tool list, installing AgentKit Core's
image-promoting decorator automatically and unconditionally, and carries AgentKit Core's compacting
session over that same `IChatClient`.

## Purpose

AgentKitAgentsChatClient exists so that an application can turn any `IChatClient` provider into a
tool-using agent with a single call, without learning the one thing that would otherwise break
images silently. A provider reached through an `IChatClient` preserves an image a tool returns all
the way through the framework and then drops it at the wire, because that interface accepts images
on messages rather than in tool responses. The model answers anyway, describing an image it never
received, and nothing in the exchange reports an error.

The remedy is Core's `ImagePromotingChatClient`, which carries a tool-returned image onto a
following user message. Core deliberately makes that decorator opt-in and supplies no agent loop to
install it into. This system is the place that installs it: it wraps the supplied client in the
decorator on **every** agent it builds and exposes no parameter to disable it. Omission is made
impossible rather than merely discouraged, because a guard a caller can forget is a guard that will
be forgotten and whose absence produces no error to notice. A host that builds its own agent or raw
pipeline instead installs the same decorator with one `ChatClientBuilder` call, `UseImagePromotion()`,
which refuses to build a pipeline that places it above the function-invocation loop. It is required on
Ollama through OllamaSharp, which writes a tool-result image into the tool message as base64 text, and
not needed on the GitHub Copilot SDK, which delivers tool-result images natively.

The system is also where Core's session engine meets a stateless provider. Core keeps a long-running
agent alive by compacting context, and it holds no token arithmetic of its own: it asks the provider
session how full it is and out of how much, and believes the answer. This system supplies that
answer for the whole stateless family — Ollama, OpenAI and AI Foundry all arrive as an `IChatClient`
and none of them keeps the conversation — and supplies the summarizer the engine consolidates
through. One adapter serves all of them because none of them holds the conversation: seeding a
session is starting a message list, and releasing one is forgetting it.

The system is a thin adapter throughout. Beyond validation, the unconditional decorator, the mapping
between this library's transcript entries and chat messages, and the small pipeline it builds around
the client an application hands it, its only jobs are to construct the framework's own
`ChatClientAgent` and to answer the engine's one token question. It implements no agent runtime, no
tool-calling loop, no provider abstraction and no compaction policy — those belong to Microsoft Agent
Framework and to Core, on both of which it depends. It does decide *where* the tool-calling loop
sits, because that placement is what makes the occupancy figure honest, and an application asked to
get it right would sometimes get it wrong silently.

**Retention of large tool outputs needs nothing from this system's agents and sessions.** Core retains
an oversized output inside the tool itself (see *ToolOutputSpill Unit Design*), so the
function-invocation loop this system installs carries the bounded preview and every page a reader
returns as ordinary tool results, and the transcript records exactly those.

**A host-built agent gets AgentKit's tools per conversation.** A host that builds its own
`ChatClientAgent` rather than calling the factory adds a `ToolPackContextProvider` to the agent's
context providers. The provider composes AgentKit's tools — from tool packs, or from any function list,
bounded by the result ceilings — once per conversation, contributes them with optional instructions on
every run, and keeps each conversation's `ToolOutputRetention` in the session's state bag so a
reference survives the agent persisting and reloading the conversation. The framework merges
contributed tools only for a `ChatClientAgent`, so the provider refuses any other agent. The same host
can reduce its history with Core's `AgentKitChatReducer` in the framework's in-memory history provider.

**A model the user chose rides on every request.** An application that let its user choose a model
and an effort hands the validated `ModelSelection` to either factory. Core's `ModelSettingsChatClient`
is then placed directly over the supplied client, so every request the agent or the session sends —
including those sent after a tool ran — carries the model, the effort and the output limit. A host
that builds its own pipeline gets the same through `UseModelSettings`. A selection carrying a context
tier, or an effort with no provider-neutral equivalent, is refused, because an `IChatClient` cannot
apply either.

**A single call can be made tool-free and auditable.** A model call that processes untrusted text
must be unable to act, so an empty tool list is the documented no-tools posture: the agent factory
builds an agent with no tools, and a session built with no tools never places a tool definition — not
even an empty list — on a request. The same session takes per-call options (an output-token ceiling,
a temperature, a seed, a JSON or JSON-schema response) and honors or refuses each, never ignoring one:
an `IChatClient` cannot say which options it applies, so the host declares them through the session
factory, and an option outside that declaration is refused before a session is created and so before a
request is made; the declaration also carries value limits, so a seed outside the range the host's
profile declares (an Ollama seed beyond 32 bits, say) is refused, never narrowed, over a raw Ollama client
as over the decorated one. Nothing is inferred from the client's name: with no profile the factory
declares no option. A JSON schema is always asked for strictly, under
the key the OpenAI-compatible mapping reads (`strict`), pinned by a wire test over the real OpenAI chat
client. Every turn returns metadata naming the provider, the requested model, the model that answered,
any genuine model version, any catalog observation, the token usage, the finish reason, the timing and
the requested and sent options, and any fact the provider did not reveal is reported as not
reported. Such a call has no conversation to compact, so the window is optional — with none the
session never rotates and needs no usage. A session with a finite window requires the provider to report
usage by default (`requireUsage` defaults from `windowTokens`), failing on the first turn with an error
naming both settings and retiring the session (the provider has by then completed the turn), because without
usage it would silently never compact; `requireUsage: false` opts
out, and the session then never rotates. Usage is never estimated. This is the path
`ProviderCompletionExtensions.CompleteAsync` takes over this adapter; see *AgentKitCore System
Design*.

## Dependency Isolation

This system carries `Microsoft.Agents.AI`, the Microsoft Agent Framework runtime, whose size and
monthly churn bar it from Core, which takes exactly one runtime dependency; see *AgentKitCore
System Design*. Isolating it in its own
package is exactly what that dependency justifies: Core stays small and slow-moving, and an
application that never builds an agent through this adapter never takes the dependency. The system
references Core (for `ImagePromotingChatClient` and the session contracts) and `Microsoft.Agents.AI`
(for `AIAgent` and `ChatClientAgent`) and nothing else. `Microsoft.Agents.AI` brings
`Microsoft.Extensions.AI`, whose `FunctionInvokingChatClient` and `ChatClientBuilder` the session factory and
the agent factory use; see *Microsoft.Extensions.AI Design*. It shares no code with, and takes no
reference on, the Copilot adapter.

## Structure

The system is flat: six classes, no subsystem layer, mirroring how a small system is modeled
elsewhere in the repository. A subsystem layer would add artifacts without reducing the units anyone
has to review. The agent factory and the session adapter share a package rather than a code path:
both exist to make one `IChatClient` usable, and neither calls the other.

- **ChatClientAgentFactory (Unit)** — the static factory that validates its arguments, wraps the
  supplied client in the image-promoting decorator — over the model-settings decorator when a
  selection is supplied — and builds a `ChatClientAgent`; and the `UseImagePromotion` and
  `UseModelSettings` builder extensions that install those decorators in a pipeline a host builds.
- **ChatClientProviderSession (Unit)** — one Core session over an `IChatClient`: the seeded message
  list, the conversation resent on every turn, the transcript entries a turn produces, the occupancy
  reported against an optional window, the per-call options honored or refused, and the call metadata
  every turn returns.
- **ChatClientProviderSessionFactory (Unit)** — holds the client, the optional window, an optional
  model selection, the host's capability profile for the client (none declared when omitted) and
  whether usage is required (by default, for a finite window), builds the pipeline
  every session runs on, once — the tool-calling loop over image promotion over the recorder, with the
  model-settings decorator beneath the recorder when a selection is supplied — and creates a session
  from a seed at the start of a conversation and again at every rotation.
- **RequestFactRecordingChatClient (Unit)** — sits beneath the tool-calling loop in that pipeline and
  records, for each individual request of a turn, the facts that request reported (tokens, model, finish
  reason, stamped version and catalog observation) into the per-turn capture the request's options carry,
  so occupancy is the last request's prompt rather than usage summed across a tool-calling turn and a
  call's metadata holds only that call's facts; it holds no state, and the capture it fills is dropped
  with the turn.
- **ChatClientSummarizer (Unit)** — consolidates history through an `IChatClient` of the
  application's choosing, out of the session being compacted.
- **ToolPackContextProvider (Unit)** — the Agent Framework context provider that contributes AgentKit
  tools and instructions to every run of a host-built `ChatClientAgent`, composed once per conversation,
  with each conversation's retention persisted in its session.

## Folder Layout

```text
src/DemaConsulting.AgentKit.Agents.ChatClient/
├── ChatClientAgentFactory.cs              — builds an agent from an IChatClient, decorator always installed
├── ChatClientProviderSession.cs           — one Core session over an IChatClient
├── ChatClientProviderSessionFactory.cs    — creates those sessions, holding the client, the window, the capability profile and the pipeline
├── RequestFactRecordingChatClient.cs      — records each request's facts into the turn's capture, beneath the tool-calling loop
├── ChatClientSummarizer.cs                — consolidates history through an IChatClient
└── ToolPackContextProvider.cs             — contributes AgentKit tools per conversation to a ChatClientAgent
```

## Dependencies

- **AgentKitCore** — supplies `ImagePromotingChatClient`, the decorator the factory installs,
  `ModelSelection` and `ModelSettingsChatClient`, which apply a user's model choice,
  `ToolPackBuilder`, `GuardedToolFactory.AsGuarded` and `ToolOutputRetention`, which the context
  provider composes, and the
  session contracts the adapter implements: `IProviderSession`, `IProviderSessionFactory`,
  `ISummarizer`, `ProviderSessionSeed`, `ProviderTurn`, `TranscriptEntry`, `ContextUsage` and
  `ConsolidationPrompt`, and the per-call types `ProviderCallOptions`, `ProviderCapabilities`,
  `ProviderOptionLimits`, `ProviderCallMetadata` and `ProviderCatalogObservation`; see *AgentKitCore System Design*.
- **Microsoft.Agents.AI** — supplies `AIAgent` and `ChatClientAgent`, and brings the chat-client
  extensions carrying `FunctionInvokingChatClient`, the tool-calling loop the session factory
  installs, and `ChatClientBuilder`; see *Microsoft.Agents.AI Design*.
- **Microsoft.Agents.AI.Abstractions** — supplies `AIContextProvider`, `AIContext`, `AgentSession` and
  its state bag, reached through `Microsoft.Agents.AI`; see *Microsoft.Agents.AI.Abstractions Design*.
- **Microsoft.Extensions.AI.Abstractions** — supplies `IChatClient`, `AIFunction` and
  `DelegatingChatClient`; reached transitively through Core and directly through
  `Microsoft.Agents.AI`.

## Document Conventions

Throughout this document:

- Class names, method names, property names, and file names appear in `monospace` font.
- The word **shall** denotes a design constraint that the implementation must satisfy.
- Text tables are used in preference to diagrams, which may not render in all PDF viewers.
