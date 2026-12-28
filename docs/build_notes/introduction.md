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
- **Options are refused before a session is created.** `IProviderSessionFactory` gains a default interface member,
  `Capabilities` (binary compatible; a factory that does not override it declares nothing and refuses every option,
  while plain calls still work). `CompleteAsync` and `CompleteAsync<T>` read it and refuse an unsupported option, or an
  out-of-limit value, before they create a session, so nothing is created or sent; the session's own check stays as a
  second line. The structured-output mode is chosen from the factory's declaration too.
- **Option limits are part of the declaration.** A new `ProviderOptionLimits` record (`MinSeed`, `MaxSeed`,
  `MinAiCredits`) is carried by `ProviderCapabilities.Limits`, and a value outside a limit throws
  `ArgumentOutOfRangeException`. `ChatClientProviderSessionFactory` declares the 32-bit seed range for a client that
  reports the provider `ollama`, so an out-of-range Ollama seed is refused on every path before anything is sent;
  `OllamaCallMetadataChatClient` keeps its own refusal as a second line.
- **A JSON-schema response name is checked against the provider alphabet.** `ProviderResponseFormat.JsonSchema` and
  `ProviderCallOptions.Validate` (which covers a format built directly or with a `with` expression) refuse a name
  that is blank, longer than 64 characters or outside `[A-Za-z0-9_-]`, so a provider-invalid schema name fails before
  any session is created. `ProviderCompletion` already sanitizes the name it derives.
- **Behavior change: native structured output over an OpenAI-compatible client is now strict.** AgentKit set the
  wrong `ChatOptions` key (`strictJsonSchema`), so the OpenAI mapping silently sent the JSON-schema response format
  without `strict`. The key is now `strict`, and wire tests assert `strict` and the output-token ceiling on the
  request and that no `tools` are sent.
- **Structured-output validation is bounded.** A reply longer than 1,048,576 characters is refused before it is parsed,
  the walk stops after 20 recorded problems, and the correction sent to the model describes at most 4,000
  characters of them.
- **`ProviderTurn` carries metadata.** The constructor gains an optional `metadata` parameter, which is
  binary-breaking, and `IProviderSession` gains two default interface members (`Capabilities` and an options overload
  of `SendAsync`), which are source compatible and refuse every option for an implementation that does not override
  them.
- **Output names are trimmed.** `image_crop` and `image_auto_crop` trim whitespace around `destination`, as
  `diagram_render` does for `save_as` (issue 46).
- **The GitHub Copilot SDK reference moves to a later 2.x release** (the project file names it), which every
  consumer of the Copilot package receives transitively. The SDK turned its account-list entry type into
  `AuthIdentity`, the one source change AgentKit needed; the protocol version and the minimum Copilot CLI version
  are unchanged. The SDK adds the per-request tool-turn limit that the Copilot per-call option needs.
- **The Copilot adapter accepts an empty tool list as the no-tools posture** (issue 76). `CopilotAgentFactory.Create`
  no longer throws `ArgumentException` for one. Every Copilot session created with an empty allow-list, the
  summarizer's included, also excludes every reserved built-in tool by name.
- **A Copilot no-tools session is refused if the runtime lists a tool, or no tool listing.** The production seal reads
  the runtime's own tool listing after the MCP servers are disabled; a session that was previously handed out
  unchecked is now refused when it exposes a tool. The user guide states what the SDK can and cannot guarantee,
  including that managed-catalog and account MCP servers are contained rather than prevented and that the runtime's
  default system prompt remains.
- **Copilot per-call options and metadata** (issues 73 and 74). `CopilotProviderSession` declares only the tool-turn
  limit, and only on a runtime version verified to honor it (it fails closed, on positive evidence from the runtime);
  output tokens, temperature, seed, JSON response and a per-call AI-credit ceiling are refused before any session is
  created. Each turn carries metadata: the model, the runtime version, tokens summed over the turn (or not reported),
  the finish reason, timing and options.
  The AI-credit ceiling is the Copilot session's, not the request's, and the SDK cannot clear or restore it per
  request, so it is a session-creation option: the `maxAiCredits` argument of `CopilotProviderSessionFactory` (at least
  30) is applied once through the session's creation options and reported as the effective `MaxAiCredits` of every
  call.
- **A Copilot `ModelSelection` now sends the catalog's capabilities** for the selected model (issue 49): tool calling,
  vision and reasoning effort where stated, the maximum output tokens and the vision limits, on create and resume. The
  context window and prompt limit are not sent. Why the runtime's own model-list fetch fails on `*.ghe.com` accounts is
  outside AgentKit.

New: `ProviderCompletionExtensions.CompleteAsync` and `CompleteAsync<T>`, per-call options with declared capabilities,
call metadata, structured output over System.Text.Json, `OllamaCallMetadataChatClient`, and the Copilot
capabilities and call metadata on `CopilotProviderSession`.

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
