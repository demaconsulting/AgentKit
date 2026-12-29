# Introduction

This document provides the verification design for AgentKit, a family of .NET libraries providing
guarded, provider-neutral agent tools.

## Purpose

The purpose of this document is to serve as the verification design entry point and document how
requirements will be tested across all software items in the AgentKit system. This
documentation enables formal review by mapping every requirement to named test scenarios, supports
compliance auditing by providing clear traceability from requirements through verification design
to tests, and ensures test completeness can be assessed without reading implementation code.

This document is intended for:

- Software developers implementing and maintaining tests
- Code reviewers validating test completeness against requirements
- Compliance auditors tracing requirements through verification design to tests
- Quality assurance teams validating test coverage and scenario adequacy

## Scope

This document covers the verification design for the AgentKit system and its
constituent software items, specifically:

- **AgentKitCore (System)** — The contract package every other AgentKit package depends upon
- **RealPathResolver (Unit)** — Reports the absolute, normalized location a path denotes, with
  relative segments collapsed
- **PathRule (Unit)** — One access rule carrying a read-only or read-write access level, confined to
  a location (the policy's internal rootless rule serves the unrestricted level), carrying its own
  denied patterns
- **PathSecurity (Unit)** — How strictly a policy confines the files a tool reads: whether links
  are followed, whether hard-linked files are readable and whether a location that cannot be
  checked as strictly is accepted, as three levels with a stricter-only comparison for sub-agents
- **PathPolicy (Unit)** — Anchors relative paths to one required working directory and permits
  locations through zero-or-more read-only or read-write access grants, keeping addressing and
  permission orthogonal, and makes the lexical containment decision that precedes every read and
  decides every write
- **PathAccess (Unit)** — The per-call read access a tool opens from its policy: it opens each file
  through a read-only file scope so the file system, not the text of a path, decides links and hard
  links, filters protected names on the real path, resolves a document's references and enumerates
  files without entering links, with refusals in AgentKit's own words
- **ToolLimits (Unit)** — The ceilings every governed tool observes when reading, returning and
  attaching content
- **ToolResult (Unit)** — The results a guarded tool returns to the model, including refusals and
  the declaration that an output is too large to return
- **ToolOutputOptions (Unit)** — The preview size and retention ceilings observed when large tool
  outputs are retained
- **ToolOutputStore (Unit)** — The in-memory, per-composition store of retained tool outputs, named
  by opaque references and bounded by count and size
- **ToolOutputSpill (Unit)** — Opt-in composition of retention into a tool list: an oversized output
  is retained and replaced by a bounded preview and a reference
- **ToolOutputRetention (Unit)** — One conversation's retention handle: wraps tools added at any
  time into one store, publishes the reader tools, and exports and restores the retained outputs
- **ToolOutputReadTool (Unit)** — Publishes the `tool_output_read` tool, which pages through a
  retained output by line number
- **ToolOutputSearchTool (Unit)** — Publishes the `tool_output_search` tool, which finds a pattern
  in a retained output
- **ToolName (Unit)** — The family-prefix naming convention and its validation
- **GuardedToolFactory (Unit)** — The only supported way to construct a tool, applying the
  result-delivery guard and the naming rules to every tool it creates
- **ToolPack (Unit)** — The contract a package implements to publish its tools as one
  capability-gated family, and the host capabilities a pack may require
- **ToolPackBuilder (Unit)** — Capability-gated composition of tool packs into the tool list an
  application offers a model
- **ImagePromotingChatClient (Unit)** — Makes an image a tool returned visible to a provider whose
  tool-result channel cannot carry one, by promoting it onto a following user message
- **AgentSession (Unit)** — The session contract an application programs against, and what one turn
  reports back about the answer, the usage, the rotation, the compaction level, and any dropped
  material
- **AgentSessionOptions (Unit)** — What an application configures about one session, including the
  maximum number of most-recent turns kept verbatim
- **ContextUsage (Unit)** — The one usage shape every provider session answers with: how full the
  context is, out of how much
- **SessionTranscript (Unit)** — The append-only verbatim history kept out of session, grouped into
  whole turns so a tool call is never separated from its result
- **ContextLayout (Unit)** — The whole context as the session engine accounts for it: the verbatim
  tail, the rings of consolidated slots, and the coarsest-first seed
- **RotationEngine (Unit)** — The deterministic aging function: consolidate older turns into a
  tier-one slot, cascade a full tier into the next, and report the consolidations and any material a
  failed consolidation left unrecorded
- **Summarizer (Unit)** — The injected out-of-session consolidation contract, the request that
  carries the consolidation instruction, and the documented default prompt
- **ProviderSession (Unit)** — The whole interface between the compaction engine and a provider
  adapter: the seed, the turn, the session that answers for its own window, and the factory
- **InMemoryProviderSession (Unit)** — A provider session that contacts nothing, so the engine can
  be exercised end to end without a live model
- **CompactingAgentSession (Unit)** — The implementation that sequences turns, usage reads,
  rotations and provider-session disposal
- **AgentKitChatReducer (Unit)** — A chat reducer for a host that owns its chat history,
  consolidating older messages through the summarizer while keeping the system messages and a
  verbatim tail
- **ModelInfo (Unit)** — The provider-neutral description of a model: its capabilities, the settings
  it accepts, its efforts and tiers, its ceiling window, whether it is usable, and its notices; and the
  conversion of its capabilities into host capabilities
- **ModelCatalog (Unit)** — The catalog contract, the query, and the caching base: a five-minute
  lifetime, one shared read at a time, no cached failures, a refresh on request, and the `SelectAsync`
  gate a session starts through
- **ModelSettings (Unit)** — The persistable settings a user chooses, their validation against a
  model, and the validated `ModelSelection` a provider factory accepts
- **ModelSettingsChatClient (Unit)** — The decorator that applies a selection to each request through an
  `IChatClient` pipeline without overriding what the caller set
- **ProviderCallOptions (Unit)** — The per-call options a call may carry, the capability profile an adapter
  declares for them, the single preparation that validates a call's options against it before anything is
  sent, and the typed refusal of an option it does not honor
- **ProviderCallMetadata (Unit)** — What one call did, recorded for audit, with each fact in a field named for
  its provenance and every fact a provider did not report stated as not reported
- **ProviderCompletion (Unit)** — Single, tool-free model calls over any provider session factory, untyped
  and typed, with a bounded same-session correction loop
- **StructuredOutput (Unit)** — The options, errors, attempts, result and exception of a structured
  completion
- **StructuredOutputContract (Unit)** — The strict contract derived from a type with System.Text.Json: the
  strict deserialization metadata, the schema sent to the provider and the names an error may quote
- **StructuredOutputValidation (Unit)** — The strict whole-reply validation, reporting one located error
  without quoting the reply
- **AgentKitTools (System)** — A general-purpose capability package of guarded tool families
  built on the AgentKitCore contract, organized as one subsystem per tool family
- **TextFile (Subsystem)** — The text file tool family: policy-governed searching, reading,
  creating and editing of text files, published as one capability-gated pack
- **TextFileSearchTool (Unit)** — Publishes the `text_file_search` tool
- **TextFileReadTool (Unit)** — Publishes the `text_file_read` tool
- **TextFileCreateTool (Unit)** — Publishes the `text_file_create` tool
- **TextFileWriteTool (Unit)** — Publishes the `text_file_write` tool
- **TextFileReplaceTool (Unit)** — Publishes the `text_file_replace` tool
- **TextFileCutLinesTool (Unit)** — Publishes the `text_file_cut_lines` tool
- **TextFileCopyLinesTool (Unit)** — Publishes the `text_file_copy_lines` tool
- **TextFilePasteLinesTool (Unit)** — Publishes the `text_file_paste_lines` tool
- **TextFileLineBuffers (Unit)** — Holds the recoverable named text buffers that `text_file_cut_lines`
  and `text_file_copy_lines` capture into, that `text_file_write` captures displaced content into,
  and that `text_file_paste_lines` restores from
- **TextFilePack (Unit)** — Publishes the text file family as one pack
- **File (Subsystem)** — The file tool family: policy-governed listing, copying, moving and deleting
  of files of any type, and creating, moving and recursively deleting the directories that hold
  them, published as one capability-gated pack
- **FileListTool (Unit)** — Publishes the `file_list` tool
- **FileCopyTool (Unit)** — Publishes the `file_copy` tool
- **FileMoveTool (Unit)** — Publishes the `file_move` tool
- **FileDeleteTool (Unit)** — Publishes the `file_delete` tool
- **FileCreateDirectoryTool (Unit)** — Publishes the `file_create_directory` tool
- **FileMoveDirectoryTool (Unit)** — Publishes the `file_move_directory` tool
- **FileDeleteDirectoryTool (Unit)** — Publishes the `file_delete_directory` tool
- **FilePack (Unit)** — Publishes the file family as one pack
- **Markdown (Subsystem)** — The Markdown tool family: policy-governed outlining of a Markdown file's
  heading structure, published as one capability-gated pack
- **MarkdownOutlineTool (Unit)** — Publishes the `markdown_outline` tool
- **MarkdownPack (Unit)** — Publishes the Markdown family as one pack
- **Todo (Subsystem)** — The todo tool family: one flat, in-memory task list per agent that the
  agent writes down, advances and closes out, published as one pack
- **TodoStore (Unit)** — Holds one agent's flat task list, allocated per composition so that a
  delegated agent cannot reach its parent's list
- **TodoListTool (Unit)** — Publishes the `todo_list` tool
- **TodoSetTool (Unit)** — Publishes the `todo_set` tool
- **TodoRemoveTool (Unit)** — Publishes the `todo_remove` tool
- **TodoPack (Unit)** — Publishes the todo family as one pack, and the instruction an application
  must give an agent for the family to be used at all
- **Memory (Subsystem)** — The memory tool family: a searchable record of what an agent has learned,
  each memory a short embedded descriptor with a richer never-embedded payload and its provenance,
  published as one pack
- **MemoryOptions (Unit)** — The author's near-duplicate threshold and recall count
- **MemoryStore (Unit)** — The memory and match records, the substitutable persistence contract for
  memories and its default in-process implementation
- **MemoryFileTool (Unit)** — Publishes the `memory_file` tool
- **MemoryRecallTool (Unit)** — Publishes the `memory_recall` tool
- **MemoryUpdateTool (Unit)** — Publishes the `memory_update` tool
- **MemoryReviseTool (Unit)** — Publishes the `memory_revise` tool
- **MemoryForgetTool (Unit)** — Publishes the `memory_forget` tool
- **MemoryPack (Unit)** — Publishes the memory family as one pack, taking the embedding generator,
  the author's controls and optional substitute persistence from the composing application
- **Agent (Subsystem)** — The agent tool family: delegation of a task to another agent the
  application registered by name, published as one capability-gated pack
- **AgentProfile (Unit)** — One named child agent the application is willing to have started: its
  instructions, the tool names it admits, and any narrowing of its path grants
- **AgentRunTool (Unit)** — Publishes the `agent_run` tool, and defines the request bundle the
  host's runner is handed for one delegated agent, carrying tools composed from the child's own
  state
- **AgentPack (Unit)** — Publishes the agent family as one pack, and composes a child's tools from
  the registered packs rather than from the parent's tool list
- **AgentKitToolsVisual (System)** — An optional capability package of guarded visual tool
  families built on the AgentKitCore contract, carrying the imaging library those families need so
  that AgentKitTools carries none
- **Image (Subsystem)** — The image tool family: policy-governed reading of images and PDF
  documents for a vision-capable agent, extraction of a region of an image — either named in
  pixels or found by trimming the image to its own content — and drawing of documents, drawings and
  diagram files as pictures, published as one capability-gated pack
- **ImageMediaTypes (Unit)** — Maps a file's extension to the media type the image family reads,
  and composes the refusal for a file whose type it cannot read
- **ImageReadTool (Unit)** — Publishes the `image_read` tool
- **ImageCropTool (Unit)** — Publishes the `image_crop` tool
- **ImageAutoCropTool (Unit)** — Publishes the `image_auto_crop` tool
- **ImageViewTool (Unit)** — Publishes the `image_view` tool
- **ImagePack (Unit)** — Publishes the image family as one pack, holding its rendering options and
  render gate
- **Diagram (Subsystem)** — The diagram tool family: drawing diagram source a model writes, showing
  a vision-capable model the picture or giving a model that cannot see a description of it, serving
  the drawing help of each language a topic at a time, and saving the picture under the write grant
- **DiagramPackOptions (Unit)** — The rendering bounds and the offered languages of a diagram pack
- **DiagramHelpTool (Unit)** — Publishes the `diagram_help` tool
- **DiagramRenderTool (Unit)** — Publishes the `diagram_render` tool
- **DiagramPack (Unit)** — Publishes the diagram family as one pack, in a preview mode that follows
  the host's vision capability
- **Rendering (Subsystem)** — The internal pieces every visual tool draws through: confinement of
  referenced files, bounded opaque rendering, failure shaping and saving under the write grant
- **VisualRenderer (Unit)** — Draws within the pack's bounds on opaque white, promoting misleading
  pictures to failures
- **RenderErrorShaper (Unit)** — Turns a failed render into text a model can act on
- **RenderDestination (Unit)** — Saves a rendered picture to a destination the write decision
  permits, replacing an earlier one in one step
- **VisualOptions (Unit)** — The rendering bounds a host gives a visual tool pack
- **AgentKitAgentsChatClient (System)** — Builds a Microsoft Agent Framework agent from any
  `IChatClient`, and carries a Core session over that same `IChatClient`, installing the
  image-promoting decorator unconditionally on both
- **ChatClientAgentFactory (Unit)** — The static factory that wraps the supplied client in the
  image-promoting decorator and builds a `ChatClientAgent`
- **ChatClientProviderSession (Unit)** — One Core session over an `IChatClient`: the seeded message
  list, the conversation resent on every turn, and the occupancy reported against a supplied window
- **ChatClientProviderSessionFactory (Unit)** — Holds the client and the window, builds the pipeline
  each session runs on, and creates a session from a seed at the start of a conversation and again
  at every rotation
- **RequestFactRecordingChatClient (Unit)** — Records the facts of each individual request of a turn
  beneath the tool-calling loop into the turn's capture, so occupancy is the last request's prompt rather
  than usage summed across a tool-calling turn, and a call's metadata holds only that call's facts
- **ChatClientSummarizer (Unit)** — Consolidates history through an `IChatClient` of the
  application's choosing, out of the session being compacted
- **ToolPackContextProvider (Unit)** — Contributes AgentKit tools and instructions to every run of a
  host-built `ChatClientAgent`, composed once per conversation, with each conversation's retention
  persisted in its session
- **AgentKitAgentsCopilot (System)** — Builds a Microsoft Agent Framework agent of its own from a
  GitHub Copilot `CopilotClient`, suppressing the runtime's built-in tools by deriving a
  source-qualified session allow-list from the supplied tools, and carries an AgentKit session over
  the same runtime
- **CopilotAgentFactory (Unit)** — The static factory that derives the allow-list, withholds every
  channel of runtime-injected capability, refuses a tool named like a runtime built-in, installs a
  default-safe permission handler, and builds the agent without taking ownership of the runtime
- **CopilotAgent (Unit)** — The agent the factory builds, and its `CopilotAgentSession`: creates a
  confined Copilot session on a conversation's first run and resumes it on every later run, streams
  what the runtime produces, delivers inline data as attachments, and serializes the conversation
- **CopilotRuntime (Unit)** — Starts, confines and owns the Copilot runtime — the installed Copilot
  CLI by default or the bundled runtime on request, Empty mode, the host's
  `COPILOT_`/`GITHUB_COPILOT_` variables withheld apart from an allow-listed credential, network and
  telemetry-off set, a data directory AgentKit owns — refuses an unsupported CLI or an
  unauthenticated runtime, and explains a runtime that cannot start
- **CopilotSignIn (Unit)** — Signs the runtime in from the host's token or token provider, the
  environment, the user's Copilot CLI sign-in or the runtime's own fallbacks, in that order and with
  the source's host, sharing only the Copilot CLI account's host and login, and explains a runtime no
  source signed in
- **CopilotCli (Unit)** — Finds the installed Copilot CLI, passing over editor launchers, reads the
  version it runs under the SDK, enforces the minimum version, and explains each refusal
- **CopilotProviderSession (Unit)** — One Core session over one Copilot session: sends a turn,
  carries the seeded record ahead of its first message, records the runtime's tool traffic, reports
  the runtime's own occupancy, and ends the session on a turn it cannot account for
- **CopilotProviderSessionFactory (Unit)** — Creates one seeded Copilot session per rotation,
  configuring the system message with the application's instructions alone, composing the seeded
  history into a fenced record for the first message to carry, and holding the runtime's own
  compaction clear of the engine's rotation point
- **CopilotSessionObserver (Unit)** — Watches the runtime's event stream for the usage reading, each
  turn's own record of tool traffic and model calls, and any sign the runtime rewrote history itself
- **CopilotSummarizer (Unit)** — Consolidates history on a short-lived, tool-free Copilot session,
  out of the session being compacted
- **CopilotModelCatalog (Unit)** — Describes the models the Copilot service offers the signed-in user,
  read through the runtime AgentKit started
- **CopilotTurnChannel (Unit)** — The internal seam over the SDK's sealed session types, opening,
  resuming and releasing a runtime session, which is what makes everything above it testable
  without a live Copilot runtime
- **AgentKitAgentsOllama (System)** — Makes the context window a compacting session accounts against
  the window the Ollama instance is actually using, by asking the server for a size and by reading
  back what a running instance reports
- **OllamaContextWindow (Unit)** — The discovered window and its source, the conservative fallback,
  the reading of the server, and the pure precedence function that chooses among what it reported
- **OllamaContextSizingChatClient (Unit)** — The decorator that names the application's chosen
  context length on every request, so the instance Ollama runs is the one the session accounts
  against
- **OllamaModelCatalog (Unit)** — Describes the models an Ollama server holds: their capabilities,
  whether an agent can run on them, their efforts, and their trained length as a ceiling

The following runtime OTS items are also covered:

- **CanvasNet** — the runtime imaging library providing image header inspection including
  decode feasibility, PNG and JPEG decoding with PNG decompression bounded by the declared size,
  rectangular region extraction and PNG encoding, and through its Viewer the confined, bounded
  drawing of documents and diagrams and its drawing help cards
- **FileScope** — the runtime file-access library providing the read-only scope through which every tool file is
  opened, with links refused or followed only within the granted locations, hard-linked files refused, the file
  identity comparison of two folders, and the resolver the CanvasNet Viewer reads referenced files through
- **HelpCards** — the help-card engine the CanvasNet Viewer's drawing help is written for, providing
  the filtering of a catalog by tag, the lookup of a card by id or alias and the rendering of a card
  and of the index
- **Microsoft.Agents.AI** — the runtime library providing `ChatClientAgent`, which builds an
  `AIAgent` from an `IChatClient`
- **Microsoft.Agents.AI.Abstractions** — the runtime library providing the `AIAgent` base type and
  the serializable `AgentSession` the Copilot agent is built on
- **Microsoft.Copilot.SDK** — the GitHub Copilot SDK providing `CopilotClient`, the session options
  shared by session creation and resumption, the session lifecycle and event stream, and the
  permission RPC
- **Microsoft.Extensions.AI** — the chat-client middleware `Microsoft.Agents.AI` brings, providing
  `FunctionInvokingChatClient` and `ChatClientBuilder`
- **Microsoft.Extensions.AI.Abstractions** — the runtime library providing the
  `AIFunction`/`AIContent` tool currency
- **OllamaSharp** — the Ollama client library providing the loaded-model report carrying a running
  instance's context length, and the carriage of a context-length option onto the wire

The following OTS tools build, test, document, and check the repository; they never ship and are
the parts of the repository's Toolchain rather than of any system:

- **ApiMark** — public API surface tracking tool
- **BuildMark** — build-notes documentation tool
- **CanvasNet Tool** — picture rendering and comparison tool (README images)
- **FileAssert** — document assertion tool
- **LintMark** — Markdown lint and auto-fix tool
- **PrintMark** — Markdown-to-PDF document compiler
- **ReqStream** — requirements traceability tool
- **ReviewMark** — file review enforcement tool
- **SarifMark** — SARIF report conversion tool
- **SbomMark** — package SBOM generation and checking tool
- **SonarMark** — SonarCloud quality report tool
- **SonarScanner** — SonarCloud static analysis scanner
- **SysML2Tools** — architecture model lint and diagram rendering tool
- **TextLint** — spell-checking tool
- **VersionMark** — tool-version documentation tool
- **xUnit** — unit-testing framework
- **YamlLint** — YAML lint and auto-fix tool

This verification documentation covers the same software items as the design documentation. It also
opens with a product-capability chapter, covering the three provider capabilities that are
requirements of the product rather than of any one package.

Version applicability: This verification design applies to all versions of the AgentKit.

The following topics are explicitly excluded from this verification documentation:

- Build pipeline and CI/CD process testing
- Infrastructure and hosting environment testing
- The demonstration samples under `samples/`, and their test projects under
  `test/DemaConsulting.AgentKit.Samples.*.Tests/`

The samples are excluded because they are not software items: a sample is a demonstration
application contained in no software package, so it has no requirements and therefore no
verification design. This does not mean the samples are untested — each has its own test
project, and those tests build and run with every other test under `build.ps1`, which is the
gate that keeps the samples working. It means only that no sample test is traced to a
requirement and no sample appears in the traceability results reported here. See the Scope
section of the design introduction for the full reasoning; it is a deliberate classification
decision, not a coverage gap to be closed by adding sample requirements.

One body of evidence is described here but lies outside the traceability results: the opt-in live
Copilot suite under `test/DemaConsulting.AgentKit.Agents.Copilot.LiveTests/`. It runs the Copilot
package against the real Copilot runtime and a real model, so it needs a credential and model quota
and is deliberately kept out of the merge gate's test run: it is not part of `AgentKit.slnx` (the
merge gate only compiles it), and every test in it skips itself unless `AGENTKIT_COPILOT_LIVE_MODEL`
is set. Because it never runs in the pipeline
that builds the trace matrix, none of its tests is linked to a requirement. It is supplementary
verification evidence, and its scenarios, how it is run, where its results are kept and its recorded
results are described in *AgentKitAgentsCopilot System Verification Design*.

## Companion Artifact Structure

Each software item covered by this document has corresponding artifacts in parallel directory
trees. In-house items have artifacts in these parallel locations:

- Requirements: `docs/reqstream/{system}/.../{item}.yaml` (kebab-case)
- Design docs: `docs/design/{system}/.../{item}.md` (kebab-case)
- Verification design: `docs/verification/{system}/.../{item}.md` (kebab-case)
- Source code: `src/{System}/.../{Item}.cs` (PascalCase for C#)
- Tests: `test/{System}.Tests/.../{Item}Tests.cs` (PascalCase for C#)

Runtime OTS items have parallel artifacts in:

- Requirements: `docs/reqstream/ots/{ots-name}.yaml` (kebab-case)
- Verification: `docs/verification/ots/{ots-name}.md` (kebab-case)

OTS tools have parallel artifacts in:

- Requirements: `docs/reqstream/ots/tools/{tool-name}.yaml` (kebab-case)
- Verification: `docs/verification/ots/tools/{tool-name}.md` (kebab-case)

Review-sets: defined in `.reviewmark.yaml`

Tests that depend on a file system link (a junction or symbolic link, a file symbolic link, a hard link) create it
through the shared fixture `test/Shared/LinkFixture.cs`, linked into each test project that needs it. A link kind the
machine cannot create (a file symbolic link on Windows without Developer Mode or an administrator) skips the test with
a reason unless the environment variable `FILESCOPE_REQUIRE_LINKS` is `1`, in which case the test fails. CI sets that
variable for the build matrix, so a skipped control is never reported as covered; a local run without it may skip.

## References

- AgentKit User Guide — the compiled User Guide document for this repository.
- AgentKit Repository — the AgentKit source repository hosted on
  GitHub.
