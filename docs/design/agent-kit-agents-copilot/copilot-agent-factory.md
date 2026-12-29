## CopilotAgentFactory

![AgentKit Copilot Agents Structure](AgentKitAgentsCopilotView.svg)

The `CopilotAgentFactory` class builds AgentKit's own Microsoft Agent Framework `AIAgent` on a GitHub Copilot runtime
AgentKit owns (`CopilotRuntime`) and a supplied tool list, suppressing the runtime's built-in tools by deriving the
session allow-list from the supplied tools, and is the single place any Copilot session's options are built.

### Purpose

`CopilotAgentFactory` builds the agent this package began as, and is also the **single place a
Copilot session's options are built** anywhere in the system. Its essential job is suppression: the
Copilot runtime injects its own tools, and an application confining an agent to a supplied tool set
must withhold them. The available-tools list on the session options is an allow-list, so the factory
derives it from the same collection it assigns as the session's tool definitions. Deriving both from
one collection, in one place, makes them impossible to drift apart.

That "one place" has four callers: an agent's first run, which creates a session; every later run of
that agent, which resumes it; `CopilotProviderSessionFactory`, for a compacting session; and
`CopilotSummarizer`, for a consolidation. All four end in the same confinement block. A second
builder with its own derivation is precisely the drift this design exists to prevent, so there is
not one. The half of the confinement that needs the live client and session — disabling every
ambient MCP server before any turn and clearing the session's installed plugins — is applied by the
production turn channel
on the one path every opener and resumer shares; see *CopilotTurnChannel Unit Design*.

The class is static and holds no state.

### Data Model

The factory constructs `CreateSessionOptions` for a created session and `ResumeSessionOptions` for a
resumed one. Every confinement setting lives on `SessionOptionsBase`, the base the two share, so the
confinement block targets that base and a resumed session is confined exactly as a created one. Only
a handful of members — the session's identifier and name, its cloud settings, filesystem trust and
the refresh of custom instructions — are create-only, and AgentKit sets none of them.

**Tools and permissions:**

| Member | Value | Purpose |
| --- | --- | --- |
| `Tools.Definitions` | the supplied tools | the tools published to the session |
| `Tools.AvailableTools` | `custom:<name>` for each of the **same** tools | the allow-list suppressing the built-ins |
| `Permissions.Mode` | `PermissionMode.Manual` | every request reaches the handler |
| `Permissions.OnRequest` | the host handler, or the default-deny one | adjudicates each permission request |

**Every other channel of injected capability is withheld.** Each is set explicitly on every session,
so the confinement does not rest on the runtime's Empty mode alone:

| Member | Value | Reason |
| --- | --- | --- |
| `Tools.LargeOutput.Enabled` | `false` | a result diverted to a file is a path no confined tool can read |
| `Tools.Search.Enabled` | `false` | would hide allowed tools behind a search tool the list never grants |
| `Tools.ManageScheduleEnabled` | `false` | scheduling is runtime capability the host never granted |
| `Tools.ImageGeneration.Enabled` | `false` | a further capability the runtime can offer a session |
| `Skills.Enabled`, `Skills.IncludedBuiltinSkills` | `false`, empty | withholds installed and built-in skills |
| `Instructions.SkipCustomInstructions` | `true` | withholds instructions discovered on disk |
| `Instructions.OnDemandDiscovery` | `false` | withholds instructions discovered during a run |
| `Hooks.EnableRepositoryHooks` | `false` | a repository's hooks would run code the host never saw |
| `Git.EnableHostGitOperations` | `false` | withholds git operations on the host |
| `Git.CoauthorEnabled` | `false` | no co-author trailer is added to a commit the host never chose |
| `State.EnableCrossSessionStore` | `false` | nothing carries over from another session |
| `State.Memory.Enabled` | `false` | withholds the runtime's own memory |
| `Agents.IncludedBuiltInAgents` | empty | withholds the built-in sub-agents |
| `Agents.LocalDiscoveryOnly` | `true` | no organization-level or remote agent discovery |
| `Extensions.Enabled` | `false` | withholds runtime extensions |
| `EnableConfigDiscovery` | `false` | withholds on-disk configuration, agent definitions included |
| `SystemMessage` | `Customize`; `EnvironmentContext` removed | no host environment detail in the prompt |
| `Experiments.EnableExperimentalMode` | `false` | withholds behavior the host never chose |
| `State.SkipEmbeddingRetrieval` | `true` | no context retrieved from a cache shared across sessions |
| `Mcp.DisabledServers` | the built-in GitHub MCP server | the production channel adds every discovered server |

**Sub-agents are locked twice.** First, none reaches the session: the empty built-in list removes the
built-in sub-agents, and configuration discovery being off keeps user, project and plugin agent
definitions from being loaded. Both are session-level options the SDK forwards identically in every
mode; Empty mode adds only the local-discovery default the factory already sets. Second, dispatching to
a sub-agent goes through the runtime's built-in `task` tool, which the `custom:` allow-list never
grants. Measured against the live runtime with configuration discovery deliberately re-enabled and the
built-ins included, the session listed the agents yet still offered only the supplied tools; the
opt-in live suite's scenario L13 shows the production case, in which a CodingAgent client's session
lists no agent at all.

**The host environment context is removed from the system prompt.** The runtime's environment
context names the working directory, the operating system, the git root, a directory listing and the
available tools. Empty mode removes it client-side; the factory removes it on every session through
the system message's section overrides, the same shape Empty mode sends, so it is removed whatever
the client's mode. On the Empty-mode runtime AgentKit owns, the wire payload is unchanged. The host's
instructions,
if any, are this message's content, which the runtime appends in this mode just as it does in append mode.

**Commit co-author trailers are set off, not left unset.** Off is an Empty-mode default: in Empty
mode the SDK sends the setting as off unless it is set, but in any other mode it forwards the
setting only when it is set, in the options patch it sends after the session opens. Leaving it
unset would hand a non-Empty client's own default to the session, so the factory sets it off.

**The built-in GitHub MCP server is disabled by name.** Measured against the live runtime, it is
started on a session's first turn and authenticated with the user's GitHub identity, even in Empty
mode. The source-qualified allow-list already keeps its tools out of reach, but a server holding the
user's identity is disabled outright rather than merely filtered. Naming it here is what prevents it:
the session's MCP listing does not report the built-in server even while it is connected, so the
turn channel's post-create seal could not see it. Every other MCP server — from the user, workspace,
plugin, builtin, managed or account source — is handled by the production turn channel, which adds
every server the runtime discovers to this list before the session is created, then disables and
verifies whatever the session still lists enabled once it exists; a server discovery cannot name may
start during creation and is then contained, not prevented. That needs the live client and session,
which this builder does not have.

**Large-output diversion stays disabled.** The runtime would divert a result larger than about twenty
kilobytes to a temporary file and hand the model its path. A confined agent cannot read that file —
the runtime's read tool is suppressed and the application's tools are confined to their grants — and,
measured against the live runtime, a model handed such a path failed the task. AgentKit's tools bound
their own output through Core's tool limits, so a result reaching the runtime is already the size the
application chose to deliver. See *Tool Results Are Delivered Inline* in *AgentKitAgentsCopilot System
Design*. A composition that retains large outputs hands the runtime the tool's bounded preview
instead, and its readers are published, allow-listed and approved like any supplied tool; nothing in
the factory changes for it. See *Large Tool Outputs Are Retained in the Tools, Not by the Runtime* in
*AgentKitAgentsCopilot System Design*.

**The host's settings**, each assigned only when the host supplied a non-blank value, so that leaving
it unset preserves the runtime's own default:

| Member | Source | Purpose |
| ------------------------- | ---------------------------------------- | --------------------------------------------- |
| `Model` | the supplied model name | backs the session with the chosen model |
| `WorkingDirectory` | the supplied working directory | the directory the runtime gives the session |
| `SystemMessage.Content` | the supplied instructions | governs a confined agent as the host intended |

**Per-path settings:**

| Member | Value | Path |
| --- | --- | --- |
| `Events.Streaming` | `true` | agent, created and resumed |
| `State.InfiniteSessions` | enablement false, threshold 0.95 | engine and consolidation only |

**`ReservedBuiltInToolNames`** (`FrozenSet<string>`, case-insensitive) — The names no supplied tool may
carry: the built-ins the runtime lists on Windows (`create`, `edit`, `glob`, `grep`, `list_agents`,
`list_powershell`, `powershell`, `read_agent`, `read_powershell`, `skill`, `stop_powershell`, `task`,
`view`, `web_fetch`, `write_agent`, `write_powershell`); the shell family it uses on Linux and macOS
(`bash`, `read_bash`, `write_bash`, `stop_bash`, `list_bash`); the model- or feature-gated built-ins
(`apply_patch`, `str_replace_editor`, `report_intent`, `update_todo`, `web_search`,
`image_generation`); and the SDK's own published set of isolated built-in names, taken from the SDK at
type initialization rather than copied. Invariant: a conservative union across platforms.

**`BuiltInGitHubMcpServer`** (`const string`) — The name of the runtime's built-in GitHub MCP server.

### Key Methods

#### Create(CopilotRuntime runtime, IList&lt;AIFunction&gt; tools, instructions, onPermissionRequest, name, model, workingDirectory, selection)

The single public entry point for an agent. It takes the runtime AgentKit owns; no overload takes a
client the host built, because none of the runtime's guarantees could hold on one.

**Algorithm:**

1. Reject a null `runtime`; check it is not disposed (`CopilotRuntime.ThrowIfDisposed`), which throws
   `ObjectDisposedException` when it has been. Refuse an ambiguous or foreign selection, and one
   carrying a context window or an output limit, through `ValidateSelection` with
   `windowAccounted: false`.
2. Hand the arguments to `CreateAgent` with the production channels over that runtime: an opener that
   creates a session and **keeps** it on release, a resumer that resumes a recorded session and keeps
   it too, and an opener for a run made without a conversation that **deletes** the session on
   release. A conversation continues on its next run, so its sessions are never deleted by AgentKit.
   A run made without a conversation has nothing that could resume it, so its session is deleted;
   see *CopilotTurnChannel Unit Design*. The channels are handed the runtime, not its client, and
   each open, resume and release reads the client: the SDK restarts a disposed client on demand, so
   an agent that held the client would bring a runtime the host had disposed back to life. Once the
   runtime is disposed, every run fails with `ObjectDisposedException` and nothing is started. The
   runtime's sign-in (`runtime.SignIn`) is passed too, so a session error's text is redacted of
   every token the runtime knows, and so is its redacting logger (`runtime.Logger`), where a canceled
   run's failed or unfinished abort is logged (see *CopilotAgent Unit Design*).
3. Return the agent as an `AIAgent`.

**Throws:** `ArgumentNullException` when `runtime` or `tools` is null, or a tool is null;
`ObjectDisposedException` when `runtime` has been disposed;
`ArgumentException` when two tools share a name, a tool carries a reserved built-in name,
`tools` is empty and `onPermissionRequest` is supplied, or
`selection` is ambiguous, names another provider's model, or carries a context
window or an output limit.

**An empty tool list** is the deliberate **no-tools posture**, not an error: the agent offers the
model nothing to call. `ApplyConfinement` then derives an empty allow-list, excludes every reserved
built-in tool by name, and installs a handler that approves nothing (a host handler supplied with an
empty list is refused, so this is always the default-deny one); the production channel refuses
the session unless the runtime's own tool listing shows it exposes none (see *CopilotTurnChannel
Unit Design*). The user guide states what this does and does not guarantee.

**The selection** is a `ModelSelection` the host validated against a `CopilotModelCatalog`. It names
the model in place of `model`, and its reasoning effort and context tier, each only when chosen, are
set on every session the agent creates or resumes; the catalog's capabilities for the model are
passed too (see `ApplySessionSettings`). It is the last optional parameter for the same
compatibility reason as `model` and `workingDirectory` below.

**Parameter ordering.** `model` and `workingDirectory` are trailing optional parameters rather than
sitting beside `instructions`, which is where they would read most naturally. The two goals conflict:
inserting a parameter earlier would shift `onPermissionRequest` and `name`, breaking source
compatibility for every positional caller of a released public API. Compatibility wins, and the
awkward position is recorded here so a later maintainer does not "tidy" it.

**The working directory** is the directory the runtime gives the agent's sessions — typically the
root of the workspace the tools are confined to. AgentKit sets no working directory on the runtime
process, so this parameter is the only place a host can set one without building a session by hand,
which would forfeit the confinement. It is not validated here: the runtime resolves it when a
session is created. It grants nothing: what the agent may read or write is decided by the tools' own
path policy.

#### CreateAgent(tools, instructions, onPermissionRequest, name, model, workingDirectory, opener, resumer, ephemeralOpener, selection, signIn, logger, abortTimeout)

Internal seam behind `Create`: production passes channels over the runtime, a test passes a
scripted runtime, and everything else is shared.

**Algorithm:**

1. Validate `tools` (see `ValidateTools`), so a malformed tool list fails at composition time rather
   than on the first run, and refuse a host permission handler supplied with an empty list (the
   no-tools posture always uses the default-deny handler) with `ArgumentException` naming
   `onPermissionRequest`.
2. Snapshot the tool list, so a later change to the host's list can neither widen nor narrow sessions
   the agent opens afterwards: every run is confined to the tools validated here.
3. Construct a `CopilotAgent` with two builder delegates — one calling `BuildSessionConfig`, one
   calling `BuildResumeSessionConfig`, both over the snapshot and the host's settings — together with
   the opener, the ephemeral opener (the opener itself when none is supplied, as a test may), the
   resumer, the name, the optional sign-in, whose tokens a session error is redacted of, the optional
   logger for a canceled run's abort, and the optional abort bound, which only a test sets.

The agent calls a builder on every run, so each run receives a **fresh** options object. The SDK
mutates the options it is handed when it applies its mode defaults, and its clone is shallow, so an
options object is never reused or cloned.

#### BuildSessionConfig(tools, instructions, onPermissionRequest, model, workingDirectory, selection)

Internal seam producing the `CreateSessionOptions` for an agent's first run. It exists as a named,
internal method so a test can assert the safety-critical property — that the allow-list is derived
from the same collection as the tool definitions — without a live `CopilotClient`, since the options
type is a plain constructable object.

**Algorithm:** Validate `tools` (an empty list is accepted); build the options through
`CreateSessionConfig`; turn on `Events.Streaming`, because an agent's caller reads a run as it happens.

It leaves `State.InfiniteSessions` untouched, so a plain agent keeps the runtime's own compaction at
the runtime's own threshold. See *Session Options Are Built on One Path* below.

**Throws:** `ArgumentNullException` when `tools` is null or contains a null entry;
`ArgumentException` when two tools share a name, or a tool carries a reserved name.

#### BuildResumeSessionConfig(tools, instructions, onPermissionRequest, model, workingDirectory, selection)

Internal seam producing the `ResumeSessionOptions` an agent resumes a recorded session with.

**A resumed session is confined afresh, not trusted to remember.** The runtime applies a resume's
options to the session it reopens, so a resume built without the allow-list, the withheld channels and
the permission handler would hand an existing conversation the runtime's defaults — every built-in
tool, and permission requests no handler answers.

**Algorithm:** Validate `tools`; construct a new `ResumeSessionOptions`; apply `ApplyConfinement` and
`ApplySessionSettings` exactly as the create path does; turn on `Events.Streaming`. It differs from
`BuildSessionConfig` only in its type, and like it leaves the runtime's compaction alone.

**Throws:** as `BuildSessionConfig`.

#### BuildEngineSessionConfig(IList&lt;AIFunction&gt; tools, string? instructions, string? model, string? workingDirectory, ModelSelection? selection)

Internal seam producing the `CreateSessionOptions` for a session whose context AgentKit's own session
engine manages — a compacting conversation, or a consolidation. It applies exactly the same
confinement as the agent path, through the same private helper, and then sets one further property:
the Copilot runtime's background-compaction threshold is raised to **0.95**, a quarter of the window
clear of the engine's rotation point at 0.70. The infinite-session enablement flag is also set false,
but only as a statement of intent — the runtime ignores it, and nothing on this path depends on it.
See *The Runtime's Own Compaction Is Held Clear of Rotation* in *AgentKitAgentsCopilot System Design*
for the measurement behind that. Streaming is not turned on: the engine and the summarizer take only
a turn's final answer and would gain nothing but extra events.

An **empty** tool list is accepted here, as it is on the agent path: a consolidation, and an
application's tool-free call over untrusted text, run on a session that must offer no tools at all.
The confinement is identical either way — see *The No-Tools Posture* below.

**Throws:** `ArgumentNullException` when `tools` is null or contains a null entry;
`ArgumentException` when two tools share a name or a tool carries a reserved built-in name.

#### CreateSessionConfig(tools, instructions, onPermissionRequest, model, workingDirectory, selection)

Private helper: the single place a `CreateSessionOptions` is constructed in this package. Both
creating builders reach it, which is what keeps the confinement, the model choice, the working
directory and the system message on one path; they differ only in which tool lists they accept and in
what they adjust afterwards. A new object is built on every call and never reused.

#### ApplyConfinement(SessionOptionsBase config, IList&lt;AIFunction&gt; tools, handler? onPermissionRequest)

Private helper: the one safety-critical block in this package, targeting the options base a created
and a resumed session share.

**Algorithm:**

1. Assign `Tools.Definitions` and `Tools.AvailableTools` from the same collection in two adjacent
   statements, qualifying each allow-list entry as `custom:<name>`, so no reachable state has a
   published tool that is not allowed or an allowed name that is not published. When the
   collection is empty, also set `Tools.ExcludedTools` to every name in `ReservedBuiltInToolNames`
   (the no-tools posture).
2. Withhold every channel in the *Data Model* table above, disabling the built-in GitHub MCP server by name, and
   configure the system message to remove the host environment context.
3. Pin `Permissions.Mode` to `PermissionMode.Manual`.
4. Install the supplied handler, or the default-deny one from `CreateDefaultPermissionHandler`.
   Before any of this, refuse a supplied handler when the collection is empty (`ArgumentException`
   naming `onPermissionRequest`): the no-tools posture always uses the default-deny handler.

**Why the qualifier.** Measured against the live runtime, and re-verified by the opt-in live suite, a
bare-name allow-list also admits a built-in tool whose name matches — the runtime's `view` or
`powershell`, for instance. The qualifier restricts each entry to a tool this client registered. The
runtime classifies a tool by where it was registered rather than by parsing its name, so a colliding
name cannot spoof the qualifier.

**Why the pinned mode.** In the runtime's allow-all mode tool, path and URL requests are approved
without asking the handler, and in its assisted mode a client may approve them itself — either would
bypass default-deny without anything here changing. Pinning the manual mode keeps the handler the only
authority, whatever mode ambient configuration would choose.

#### ApplySessionSettings(SessionOptionsBase config, string? instructions, string? model, string? workingDirectory, ModelSelection? selection)

Private helper applying the host's own preferences — kept apart from `ApplyConfinement` because they
are preferences rather than safety guarantees. Each is assigned only when non-blank: the model; the
working directory; and the instructions as the content of the system message `ApplyConfinement`
configured, which the runtime appends, never replacing that message, so the removal of the host
environment context survives every combination of settings. It runs after `ApplyConfinement`. Leaving
a member untouched
is what preserves the runtime's default for every caller that says nothing, so each parameter is
purely additive. The model name is not validated: only the runtime knows which models the signed-in
user may use.

**A selection.** When one is supplied, its `Model.Id` names the model in place of `model`. Its
reasoning effort, when chosen, is set as `config.Inference.ReasoningEffort`, and its context tier,
when chosen, as `config.Inference.ContextTier`, creating `config.Inference` only when one of them is
set. Each is sent with the catalog's own spelling of the identifier (`CanonicalEffort` and
`CanonicalTier` match the chosen value against the model's list, ignoring case). An effort or tier
not chosen leaves `Inference` untouched, so the runtime's own default applies. The selection's window
is not sent: on Copilot it is a ceiling the provider-session factory applies, not a runtime option,
and every other caller has already refused it in `ValidateSelection`.

**The catalog's capabilities (#49).** `CreateCapabilitiesOverride(ModelInfo)` turns the selected
model's catalog entry into the SDK's capability override, set as `config.Inference.Capabilities` on
create, resume and engine paths alike. It sends tool calling, vision and reasoning effort **only
where the catalog states them** (a model description cannot tell "reported unsupported" from "not
reported", and a hand-built one carries none, so sending `false` could switch off what the runtime
would have used), the model's maximum output tokens, and its vision limits (image count, image size,
media types) read from the description's additional properties. It never sends the context window or
the prompt limit: both depend on the context tier the session runs on, and a wrong value would be
worse than the runtime's own default. A model description that states nothing sends no override. The
SDK deep-merges the override over the runtime's own capabilities, which is why a runtime that could
not fetch its model list (reported for `*.ghe.com` accounts) no longer runs the model on defaults.
Why that fetch fails is the runtime's concern and outside AgentKit; whether the override also stops
the runtime's chat-completions fallback is not asserted by any test and is recorded only in the live
log.

#### ValidateSelection(string? model, ModelSelection? selection, bool windowAccounted)

Internal helper shared by every public entry point that accepts a selection — this factory's
`Create`, the provider-session factory's constructors and the summarizer's — so each refuses the same
mistakes with the same words. With no selection it does nothing. Otherwise it throws
`ArgumentException`, with parameter `selection`:

- "Pass either a model name or a model selection, not both." when `model` is also non-blank, because
  a model named twice would leave which one backs the session to a precedence rule nobody reads;
- "The selection names a model from provider '{provider}', not 'copilot'." when the selection's
  `Model.Provider` is not `CopilotModelCatalog.ProviderId`, because a selection validated against
  another provider's offering proves nothing about Copilot's;
- "The selection's MaxOutputTokens cannot be applied on Copilot: the runtime takes no output limit.
  Select without one." when the settings carry `MaxOutputTokens`. The catalog never offers the
  adjustment, so only a hand-built model description reaches this; refusing it keeps the setting from
  being dropped silently;
- "The selection's ContextWindowTokens cannot be applied here: AgentKit accounts this Copilot session
  against no window, so there is nothing for a ceiling to lower. Use CopilotProviderSessionFactory to
  cap the window a conversation accounts against, or select without a window." when the settings
  carry `ContextWindowTokens` and `windowAccounted` is false.

`windowAccounted` says whether the caller accounts its sessions against a window the selection's
context window can lower. Only the provider-session factory does, so it passes `true`; this factory's
`Create` and the summarizer pass `false`. The plain agent leaves history and compaction to the
runtime, and a consolidation session is one prompt and one answer, so neither has a window for a
ceiling to lower. The SDK's per-session capability override could carry a window limit, but its
effect on the runtime has not been measured, so a selection's window is never sent to the runtime.

#### CreateDefaultPermissionHandler(IList&lt;AIFunction&gt; tools)

Internal helper producing the default-deny permission handler. It captures the supplied tool names
once, compared ordinally, and returns a delegate that:

- approves **once** — `PermissionDecision.ApproveOnce()` — a request that is a custom-tool request
  naming one of those tools;
- rejects every other request with `PermissionDecision.Reject`, naming the custom tool or, for any
  other request, its kind: `'<name>' is not an allowed tool.`

A built-in request — shell, read, write, URL, MCP, memory, hook, extension and the rest — is never a
custom-tool request, so it can never match a supplied name and is always rejected. Measured against
the live runtime, every custom-tool call raises a custom-tool permission request, so this handler is
on the hot path of every tool call; approve-once means every call is adjudicated individually and no
grant outlives the call.

#### QualifyCustomToolName(string name)

Internal helper returning `custom:<name>`, the source-qualified allow-list entry.

#### ValidateTools(IList&lt;AIFunction&gt; tools)

Internal helper rejecting a null list, then applying `ValidateToolNames`. An empty list is accepted: it
is the no-tools posture on every path.

#### ValidateToolNames(IList&lt;AIFunction&gt; tools)

Internal helper rejecting a null list, a null entry, two tools sharing a name (compared ordinally) and
a tool carrying a name in `ReservedBuiltInToolNames` (compared case-insensitively), and accepting an
empty list. Kept as a separate helper from `ValidateTools` for the callers that validate names only;
everything it checks is a defect on every path.

### Built-In Tool Names Are Refused

The runtime refuses to create a session that registers a custom tool under a built-in tool's name
unless the tool is marked as overriding the built-in. **AgentKit never marks a tool so**: an override
would silently replace the runtime's tool with the application's under a name the model already
associates with other behavior. Left to the runtime, the collision would surface only when a session
is created — on an agent's first run, as a remote error. `ValidateToolNames` refuses it instead, at
composition time, with an `ArgumentException` whose parameter is `tools`:

> The tool name 'view' is the name of a built-in tool of the Copilot runtime; the runtime refuses to
> create a session that registers a custom tool under a built-in's name. Rename the tool.

The guard applies on every path — `Create`, every resume, every engine session and every
consolidation — because every builder validates.

**Why a static union, matched case-insensitively.** Validation stays synchronous and early, and can be
tested offline. The built-in set depends on the platform — the shell family is `powershell` on Windows
and `bash` elsewhere — so the union is reserved, and an application composed on one platform does not
fail later on another. Over-reserving costs only a rename; under-reserving still fails safe, because
the runtime itself refuses at session creation. The opt-in live suite lists the runtime's built-ins on
the platform it runs on and fails if any is missing from the reserved set, so a runtime that adds one
is caught by the scheduled live run rather than by an application.

### The No-Tools Posture

An empty tool list is accepted on every builder and produces the strongest confinement this factory
can express. Three layers, in this order, because the SDK does not say what the middle one means:

1. **An empty allow-list.** `Tools.AvailableTools = []`. The SDK documents the allow-list as "only
   these tools will be available when specified" and says nothing about an empty one. A client in
   Empty mode refuses a session with no allow-list at all, so this is the layer the posture rests on.
2. **Every reserved built-in excluded by name.** `Tools.ExcludedTools = ReservedBuiltInToolNames`.
   Defense in depth, in case a runtime read `[]` as "no allow-list". A session given tools excludes
   nothing by name; the exclusion belongs to the posture alone, and a test pins both sides.
3. **A checked outcome.** The production channel reads the runtime's own listing of the session's
   tools after the MCP servers are disabled and refuses the session if it lists any tool, or lists
   none at all because the runtime has not initialized them (*CopilotTurnChannel Unit Design*).

The permission handler approves nothing in this posture (it approves only supplied tool names, and
there are none), and the environment context is removed from the system prompt as on every session.
The handler is always the default-deny one: a host handler supplied with an empty list is refused with
`ArgumentException` rather than installed or ignored, since it could approve a custom-tool request.
Measured on the live runtime (the installed CLI and the runtime bundled with the SDK), an empty
allow-list alone already lists no tool; the second and third layers are there so the claim does not
depend on that staying true. What the posture cannot do — the runtime's default system prompt remains,
managed-catalog and account MCP servers are contained rather than prevented, the runtime's own
network traffic is the runtime's — is stated in the user guide.

### Session Options Are Built on One Path

Every Copilot session this package creates or resumes — for an agent, for a compacting conversation,
and for a consolidation — is configured by this class, through `ApplyConfinement` and
`ApplySessionSettings`. The builders differ in exactly these respects, all deliberate:

| Setting | `BuildSessionConfig` | `BuildResumeSessionConfig` | `BuildEngineSessionConfig` |
| --- | --- | --- | --- |
| Options type | create | resume | create |
| Empty tool list | accepted (no-tools posture) | accepted (no-tools posture) | accepted (no-tools posture) |
| Streaming | on | on | off |
| Runtime's own compaction | untouched | untouched | threshold raised to 0.95 |
| Confinement, handler, host settings | identical | identical | identical |

**The compaction asymmetry is the one a maintainer is most likely to "tidy", and must not.** A
session the engine drives has an AgentKit compactor behind it, and two compactors reading the same
occupancy signal would fight: the runtime would rewrite history underneath a session whose transcript
the engine believes it owns. A plain agent has no AgentKit compactor behind it, so changing the
runtime's there would remove the only protection that session has when its window fills. A test pins
each side.

**The threshold is the setting that carries this, not the enablement flag.** Both are set on the
engine path, but only the threshold is honored by the runtime; the flag states the intent and nothing
depends on it. The measurement establishing that is recorded in *AgentKitAgentsCopilot System
Verification Design*.

**A model selection rides the same single path.** `ApplySessionSettings` applies the selection on
every builder, so a created session, a resumed one and an engine session all receive the same model,
effort and tier. The choice is locked when the session starts and holds when a later run resumes it.

### Ownership and Disposal Contract

**The host owns the runtime; the factory owns nothing disposable.** The host starts the
`CopilotRuntime` and therefore disposes it. Nothing the factory builds ever disposes it, and the
factory creates nothing disposable of its own, so the rule is unambiguous: *whoever started the
runtime disposes it.* The agent it returns releases each runtime session handle after the run that opened it
and keeps a conversation's session, deleting only the session of a run made without a conversation,
which nothing could resume. Deleting a finished conversation is the host's decision, through
`CopilotAgentSession.SessionId`. This is why the public entry point returns a bare `AIAgent` rather
than an agent paired with an ownership handle.

### Design Constraints

**The allow-list is derived, never independently supplied.** The tool definitions and the allow-list
are both built from the one `tools` collection in `ApplyConfinement`, so a caller cannot publish one
tool set while allowing a different one. This is the safety property the package exists for.

**The confinement is AgentKit's own path end to end.** The factory builds the options and hands them,
through the turn channel, straight to the SDK's create or resume call; no third-party agent stands
between them. A session the factory did not configure does not exist in this package.

**No image-promoting decorator.** The Copilot runtime already delivers a tool-returned image to the
model — measured against the live runtime and re-verified by the opt-in live suite — so the factory
does not install Core's `ImagePromotingChatClient`; doing so would duplicate content the model already
received. This absence is intentional and must not be "corrected".

**Default-deny permission handling with host override.** When no handler is supplied the factory
installs the default-deny handler. When one is supplied it is installed unchanged and **replaces** the
default: it is not composed with it, so a host that supplies a handler forfeits default-deny unless
its handler reproduces it. The pinned manual mode applies either way. **The no-tools posture is the
exception:** with an empty tool list a supplied handler is **refused** with `ArgumentException`
(parameter `onPermissionRequest`), never installed and never silently ignored, because a handler
could approve a custom-tool request and so contradict the guarantee that a no-tools session approves
nothing. The refusal is raised by `CreateAgent`, so `Create` fails at creation, and again by
`ApplyConfinement`, so no builder can be reached with an empty list and a handler.

**Only a runtime AgentKit owns.** `Create` takes a `CopilotRuntime`, which AgentKit started in Empty
mode, as a child process with the host's `COPILOT_`/`GITHUB_COPILOT_` variables withheld apart from an
allow-listed credential, network and telemetry-off set, on a data directory AgentKit owns. A client of the host's
could be in another mode, on a shared data directory, or in-process with the host's whole environment, and
none of that can be read back, so no overload takes one. The factory still sets on each session every
capability or context default Empty mode supplies, so the confinement does not rest on the mode alone, and the
turn channel clears the
installed plugins and disables every MCP server the session lists, refusing the session if one stays
enabled. Which MCP sources that prevents and which it only contains is stated per source under
*Runtime Ownership* in *AgentKitAgentsCopilot System Design*; the class remarks state the same.

**Model and working directory are reachable through the factory, not around it.** Which Copilot model
backs a session materially changes how reliably a confined agent uses its tools and how accurately it
reads an image, and AgentKit sets no working directory on the runtime process, so the host must be able
to choose both *here*. A host that built session options itself to reach either setting would forfeit
the derived allow-list, the withheld channels and the default-deny permission handler — producing an
agent that looks configured but is not confined. Exposing the settings on the factory removes the
incentive to bypass it.

### Error Handling

| Condition | Handling |
| --- | --- |
| Null `runtime` | `ArgumentNullException` propagates |
| Disposed `runtime` | `ObjectDisposedException` propagates |
| `runtime` disposed after the agent was built | `ObjectDisposedException` on the next run; nothing started |
| Null `tools`, or a null tool entry | `ArgumentNullException` propagates |
| Empty `tools` on the agent path | Accepted: the no-tools posture |
| Empty `tools` with a host `onPermissionRequest` handler | `ArgumentException` naming the handler, at creation |
| Two tools sharing a name | `ArgumentException` propagates |
| A tool named like a runtime built-in | `ArgumentException` naming the tool propagates |
| A request the default handler does not approve | Rejected with a message naming the tool or kind |
| An MCP server stays enabled on a run's session | `InvalidOperationException` from the turn channel |
| Both a model name and a selection | `ArgumentException` naming `selection` propagates |
| A selection of another provider's model | `ArgumentException` naming `selection` propagates |
| A selection carrying an output limit | `ArgumentException` naming `selection` propagates |
| A selection carrying a window (agent or summarizer path) | `ArgumentException` naming `selection` propagates |

### Dependencies

- **CopilotAgent** — the agent `CreateAgent` constructs; see *CopilotAgent Unit Design*.
- **AgentKitCore** — supplies `ModelSelection`, the validated model choice the builders apply; see
  *ModelSettings Unit Design*. It is imported as a single type alias rather than as Core's namespace,
  because the SDK's `Microsoft.Copilot.Rpc` namespace, which this file also imports, declares
  same-named model types such as `ModelCapabilities`.
- **CopilotModelCatalog** — supplies `ProviderId`, which `ValidateSelection` checks; see
  *CopilotModelCatalog Unit Design*.
- **CopilotRuntime** — the runtime `Create` takes, whose client the channels read at every open,
  resume and release, and whose sign-in the agent redacts a session error with; see *CopilotRuntime
  Unit Design*.
- **CopilotSignIn** — the sign-in plan type `CreateAgent` hands the agent; see *CopilotSignIn Unit
  Design*.
- **CopilotTurnChannel** — supplies the keeping opener, the resumer and the deleting opener (for a run
  made without a conversation) that `Create` hands the agent; see *CopilotTurnChannel Unit Design*.
- **Microsoft.Copilot.SDK** — supplies `CopilotClient`, `CreateSessionOptions`, `ResumeSessionOptions`
  and `SessionOptionsBase` with their option groups, including `SessionInferenceOptions` and
  `ContextTier`, the permission RPC types, and the published set of
  isolated built-in tool names; see *Microsoft.Copilot.SDK Design*.
- **Microsoft.Agents.AI.Abstractions** — supplies the `AIAgent` type `Create` returns; see
  *Microsoft.Agents.AI.Abstractions Design*.
- **Microsoft.Extensions.AI.Abstractions** — supplies the `AIFunction` currency the supplied tools
  are; reached transitively.

### Callers

`CopilotAgentFactory.Create` is a public API entry point. An application calls it once, after
starting a `CopilotRuntime`, to obtain a Copilot agent confined to a supplied
tool set. Within this system, `CopilotAgent` calls the two agent builders on every run through the
delegates `CreateAgent` gave it, and `CopilotProviderSessionFactory` and `CopilotSummarizer` call
`BuildEngineSessionConfig` — which is what keeps every session in the package on one confinement path;
see *CopilotAgent Unit Design*, *CopilotProviderSessionFactory Unit Design* and *CopilotSummarizer Unit
Design*.
