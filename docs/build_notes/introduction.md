# Introduction

This document contains the build notes for the AgentKit project.

## Purpose

This report serves as a comprehensive record of changes and bug fixes for this
release of AgentKit. It provides transparency about what has changed since the
previous version and helps users understand the improvements and fixes included
in this build.

## Scope

This build notes report covers:

- Version information and commit details
- Changes and new features implemented
- Bugs fixed in this release
- The software bill of materials (SBOM) of each package: the components it ships, grouped by license. The embedded
  CycloneDX and SPDX SBOMs conform to the NTIA 2021 minimum elements

## Breaking Change: .NET 8 and .NET 9 Dropped

AgentKit no longer targets `net8.0` or `net9.0`, which are out of Microsoft support. Every package now targets
`net10.0` and `net11.0`, so consumers need .NET 10 or later. A project that targets an older framework must move to
.NET 10 or later before it can reference this release.

## Breaking and Behavioral Changes: Tool-Free Calls

Release 0.3.0 makes a single model call safe and auditable for text the application does not trust. The API
remains 0.x and carries no stable 1.0 contract. These changes can affect existing code:

- **Empty tool lists are accepted.** `ChatClientAgentFactory.Create` no longer throws `ArgumentException` for an empty
  tool list; it builds a no-tools agent. A composition that accidentally builds an empty list now builds a tool-less
  agent silently.
- **The window is optional.** `ChatClientProviderSessionFactory` takes `int? windowTokens` (it was `int`), and
  `ChatClientProviderSession.WindowTokens` is `int?`. This is binary-breaking and source compatible. A session with no
  window performs no compaction.
- **A finite window requires usage by default.** `requireUsage` is a `bool?` that defaults to whether a window was
  given. A windowed session over a provider that answers without reporting token usage throws
  `InvalidOperationException` naming `requireUsage` and `windowTokens`, as 0.2.0 did, because the session cannot tell
  when it is filling and AgentKit never estimates, and retires the session (every later send throws, naming the
  cause: the provider already completed that turn, tools included). A session with no window (a single call) needs
  no usage. Pass
  `requireUsage: false` to run a windowed session over such a provider; usage is then recorded as not reported and the
  session never rotates, since compaction cannot happen without usage.
- **Options are refused before a session is created.** `IProviderSessionFactory` and `IProviderSession` gain an
  abstract `Capabilities`, and `IProviderSession` an abstract option-aware `SendAsync`; the
  `SendAsync(message, cancellationToken)` overload is a default member that forwards to it. A third-party
  implementer must add the members. `CompleteAsync` and `CompleteAsync<T>` run `ProviderCapabilities.Prepare` against
  the factory's profile before they create a session, so an unsupported option, an invalid value or a value beyond a
  declared limit is refused with nothing created or sent; the session prepares the options again as a second line.
  The structured-output mode is chosen from the factory's profile too.
- **A client declares what it honors, or honors nothing.** `ChatClientProviderSessionFactory` takes an optional
  `ProviderCapabilities? capabilities` parameter after `selection`; omitted, it declares no option. Nothing is inferred
  from a provider name. `OllamaCallCapabilities.Create` builds an Ollama profile with the 32-bit seed range, and
  `OllamaCallMetadataChatClient` refuses an out-of-range seed with the identical exception for a raw client.
- **`ProviderCallOptions.ResponseFormat` is `Microsoft.Extensions.AI`'s `ChatResponseFormat`.** `Prepare` validates it
  (a schema must be a JSON object; a schema name is 1 to 64 characters of `[A-Za-z0-9_-]`; an unnamed schema is sent
  as `response`) and copies the schema. `ProviderOptionLimits` carries `MinSeed`, `MaxSeed`, `MaxOutputTokens` and
  `MaxTemperature`. There is no per-call AI-credit option.
- **Call metadata separates provenance.** `ProviderCallMetadata` has `RequestedModelId`, `ModelId`, `ModelVersion`,
  `SessionSelectedModelId`, `RuntimeVersion`, `CatalogObservation` (`ProviderCatalogObservation`), `RequestedOptions`,
  `SentOptions` and `ConfiguredSessionMaxAiCredits`. `ModelId` is call-level evidence only, `FinishReason` is a
  `ChatFinishReason?`, `StartedAt` and `Duration` are nullable, and a token count is `null` unless every call in the
  turn reported it.
- **Structured output uses a strict contract.** A reply is deserialized once with strict options built from the
  caller's, every settable member is required, and the schema is exported from the same options. A reply that fails is
  one sanitized `InvalidReply` error with a one-based line and UTF-8 `ByteColumn`; `StructuredOutputErrorKind` is
  `InvalidReply` or `BusinessRule`. A non-object root, extension data, a serialization-only member and an invalid
  explicit schema name are refused before a session is created. A reply longer than 1,048,576 characters is refused
  before it is parsed, the caller's rules yield at most 20 non-blank problems of 200 characters from at most 1,000
  inspected entries (a longer list is refused), and the correction sent to the model describes at most 4,000 characters
  of them.
- **Native structured output over an OpenAI-compatible client is strict.** The JSON-schema response format is sent
  with `strict`, and wire tests assert `strict`, the output-token ceiling, and that no `tools` are sent.
- **`ProviderTurn` carries metadata.** The constructor gains an optional `metadata` parameter, which is
  binary-breaking.
- **Output names are trimmed.** `image_crop` and `image_auto_crop` trim whitespace around `destination`, as
  `diagram_render` does for `save_as` (issue 46).
- **The GitHub Copilot SDK reference moves to a later 2.x release** (the project file names it), which every
  consumer of the Copilot package receives transitively. The SDK turned its account-list entry type into
  `AuthIdentity`, the one source change AgentKit needed; the protocol version and the minimum Copilot CLI version
  are unchanged. The SDK adds the per-request tool-turn limit that the Copilot per-call option needs.
- **The Copilot adapter accepts an empty tool list as the no-tools posture** (issue 76). `CopilotAgentFactory.Create`
  no longer throws `ArgumentException` for one. Every Copilot session created with an empty allow-list, the
  summarizer's included, also excludes every reserved built-in tool by name. A permission handler supplied with an
  empty list is refused with `ArgumentException`, so a no-tools session always uses the default-deny handler.
- **A Copilot no-tools session is refused if the runtime lists a tool, or no tool listing.** The production seal reads
  the runtime's own tool listing after the MCP servers are disabled, and refuses a session that exposes a tool. The
  user guide states what the SDK can and cannot guarantee, including that managed-catalog and account MCP servers are
  contained rather than prevented and that the runtime's default system prompt remains.
- **Copilot per-call options and metadata** (issues 73 and 74). One capability profile per factory is shared with
  every session. It declares only the tool-turn limit, and only on a runtime version verified to honor it (it fails
  closed, on positive evidence from the runtime); output tokens, temperature, seed and JSON responses are refused
  before any session is created. Each turn carries metadata: `ModelId` from the runtime's usage event or the call's
  model, `SessionSelectedModelId` separately, no `ModelVersion`, the runtime version, tokens summed over the turn (or
  not reported), the finish reason and timing. The AI-credit ceiling is the Copilot session's, not the request's, and
  the SDK cannot clear or restore it per request, so it is a session-creation option: the `maxAiCredits` argument of
  `CopilotProviderSessionFactory` (at least 30) is applied once through the session's creation options and reported
  as `ConfiguredSessionMaxAiCredits` on every call.
- **A Copilot `ModelSelection` sends the catalog's capabilities** for the selected model (issue 49): tool calling,
  vision and reasoning effort where stated, the maximum output tokens and the vision limits, on create and resume. The
  context window and prompt limit are not sent. Why the runtime's own model-list fetch fails on `*.ghe.com` accounts is
  outside AgentKit.

New: `ProviderCompletionExtensions.CompleteAsync` and `CompleteAsync<T>`, per-call options with declared capability
profiles, call metadata with separated provenance, strict structured output over System.Text.Json,
`OllamaCallMetadataChatClient` and `OllamaCallCapabilities`, and the Copilot capabilities and call metadata on
`CopilotProviderSession`.

## Behavioral Changes: Copilot Streaming and Cancellation

Release 0.4.0 changes how the Copilot agent reports a long generation and how it stops one (issues 47 and 48). The
API remains 0.x:

- **Reasoning and progress are streamed.** A streamed run now yields the model's reasoning as `TextReasoningContent`,
  and each tool-call argument delta, response-size tick, intent change and tool progress report as its own update
  carrying a bare `AIContent` whose `RawRepresentation` is the runtime's event. Nothing is coalesced or throttled, and
  only the root agent's events are forwarded. A host that rendered every content item of an update as text must skip
  the new bare items.
- **`RunAsync` responses carry the raw items too.** The non-streaming run gathers the same stream, so its response
  contains these raw `AIContent` items, and a large tool call can add thousands. Its text and messages are
  unchanged.
- **A canceled run aborts the runtime's turn.** When a run is canceled, or its enumeration abandoned, while the turn
  has not ended, the agent asks the runtime to abort it and waits for the session to go idle, for at most ten seconds,
  before releasing the session; the next message on the conversation then starts promptly instead of queuing behind
  the abandoned generation. The wait is not configurable. An abort that fails, or a session that does not go idle in
  time, is logged as a warning to the logger given to `CopilotRuntimeOptions` and the run ends as before.
- **`ICopilotTurnChannel` gains `AbortAsync`.** The interface is internal, so no public API changes.

## Breaking and Behavioral Changes: Path Confinement (read side)

Release 0.5.0 confines the files the tools **read** through the file system instead of the path as spelled (issue
45, step A). The API remains 0.x. A `PathPolicy` now has one security level, chosen by an optional `PathSecurity`:
level 1 trusts the file system (`PathPolicy.Unrestricted`), level 2 follows a link only to another granted location
(`LinkMode.Within`), and level 3, the default, refuses links. The checks use the DemaConsulting.FileScope package.

**The write side is unchanged in this release, except for the source of `file_copy`.** `text_file_write`,
`text_file_create`, `text_file_replace`, `text_file_cut_lines`, `text_file_paste_lines`, `file_copy` (its
destination), `file_move`, `file_delete`, `file_create_directory`,
`file_delete_directory`, `file_move_directory`, the `save_as` of `diagram_render` and the output of `image_crop` and
`image_auto_crop` still decide lexically and keep their own link pre-flight checks, so a link inside a write grant is
not yet a boundary. They move to the same levels in the next release. These changes can affect existing code, and
each has a remedy:

- **`file_copy` reads its source through the confined read.** The source was checked by its spelling and copied by
  path, so a link inside a grant carried the copy to any file the process can read. It is now opened like every
  other read: a link the level does not follow, a hard-linked file (unless allowed) and a file whose real name a deny
  pattern protects are refused, and the content is copied from the file opened. The destination is still decided
  lexically, but a destination that is itself a link (existing or dangling) is now refused, with or without
  `overwrite`, and so is a copy of a file onto itself, which is detected by file identity (a destination reached
  through a folder link or a hard link of the source is refused, and nothing is truncated), not by spelling. A link in
  a destination ancestor is otherwise not confined yet (next release, with the other write tools). With `overwrite`,
  a copy that fails mid-stream leaves the existing destination truncated or partial; that is accepted until the write
  side is confined. Name the real file instead of a link, or use `PathPolicy.Unrestricted(...)` for a source link the
  level refuses.
- **A listing omits a link a read would refuse.** `file_list` and the listing behind it named a link to a file that
  the level followed even when a parent policy of a narrowed (sub-agent) policy would refuse the file it leads to;
  every parent now confirms a link entry, as it does a read.
- **Links and junctions in a grant** were silently followed on reads. A read through one is now refused, with a
  message that names the remedy: `new PathPolicy(workingDirectory, grants, limits, new PathSecurity { LinkMode =
  LinkMode.Within })`, or `PathPolicy.Unrestricted(...)`.
- **`PathRule.Unrestricted(access, deny)`** is removed from the public surface. Use
  `PathPolicy.Unrestricted(workingDirectory, access, deny, limits)`, read-write or read-only.
- **An unrestricted read grant next to a rooted read-write grant** is no longer expressible, because there is one
  level per policy. Choose one level, and use `ReadOnly` and `ReadWrite` grants at level 2 or 3.
- **Hard-linked files** were readable. They are refused at levels 2 and 3: set `AllowHardLinks = true`, or use
  level 1.
- **A workspace on a network share, FAT or exFAT, or a file system not known to be local** is refused. Set
  `AcceptReducedGuarantees = true`; results read there are marked as reduced.
- **A grant root** did not need to exist. A read needs the root to exist; a missing root is not granted, and the
  message names it. Create the folder.
- **`PathPolicy.EnumerateFiles`** is removed. Call `policy.Open().EnumerateFiles(...)`.
- **`file_list` and `text_file_search`** could enter a link folder. They never do now; a hard-linked file is listed
  and refused when it is read.
- **Files referenced from a picture** (an SVG image, a PlantUML include, Vega-Lite data, an OpenSCAD include) were
  always confined with links refused. The level decides now, and the default is as strict as before.
- **A sub-agent profile** could not choose its security. `AgentProfile` takes optional `security` and `access`
  arguments: the level may only be stricter than the parent's, and `access: AccessLevel.ReadOnly` caps the whole child
  at read-only (including a child of a level-1 parent).
- **A sub-agent is composed with its parent.** Every read a child makes must pass its own policy and its parent's,
  each decided by the file system on the file opened, so a profile grant outside the parent, or leading outside it
  through a link, reaches nothing, and a parent's deny pattern keeps withholding whether or not the profile repeats it.
  Profile grants are no longer compared with the parent's: a profile that did not repeat the parent's patterns used to
  be refused at composition and now composes, and `CreateTools` instead throws when a grant location that exists is not
  reachable through the parent. `PathPolicy.Narrowed(grants, security, access)` is the public method behind it.
- **Write tools** are unchanged in this release and still lexical; they move to the levels in the next release.
- **Reduced guarantees are marked.** A text result read under `AcceptReducedGuarantees` ends with one fixed note
  line, an image result carries the note in its caption, and the `markdown_outline` result carries
  `"reducedGuarantees": true`.
- **Deny patterns are globs that ignore case.** `*`, `?` and `[...]` patterns are matched against every name on the
  path, on every platform ignoring case (a case-sensitive file system withholds `KEY.PEM` for `*.pem` too), and a
  pattern that is not a valid glob throws an `ArgumentException` when the grant is created. They only narrow what the
  level allows, are applied to the path as written and to the real path of the file that was opened, and every refusal
  they cause states the remedy. The filter is AgentKit's own; at level 1 it stays so after FileScope offers deny
  patterns for the other levels.
- **The Copilot sign-in recognizes its own data directory by identity.** A `COPILOT_HOME` that is a link to AgentKit's
  data directory, that differs from it only in case or by a trailing separator, or whose `config.json` is a hard link
  to the data directory's own, is no longer read as a Copilot CLI home.
- **A deny pattern that names a grant's own folder is honored through a link.** Reading a file through a link to the
  grant's root, or through another grant's link, is refused when a pattern matches the root's real name, as a direct
  read already was; names above the root are still not held against the grant.

## Generation Source

This report is automatically generated by the BuildMark tool, analyzing the
Git repository history and issue tracking information. It serves as evidence of
changes and improvements included in this release.

## Audience

This document is intended for:

- Software developers working on AgentKit
- Users evaluating what has changed in this release
- Project stakeholders tracking progress
- Contributors understanding recent changes
