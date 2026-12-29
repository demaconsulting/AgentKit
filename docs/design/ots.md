# OTS Integration Design

This document describes the overall Off-The-Shelf (OTS) integration strategy for the AgentKit repository.

## Overview

AgentKit Core carries exactly two runtime NuGet dependencies of its own: `Microsoft.Extensions.AI.Abstractions` and
`DemaConsulting.FileScope`, the file-scope library that confines every read to the grants and whose `LinkMode` and
`IResourceResolver` types are on Core's public surface. `AgentKitTools`
carries none of its own. `AgentKitToolsVisual` carries one, `CanvasNet` (taken through its Viewer package), the managed
imaging library the image family reads dimensions, extracts regions and draws documents with, and through the Viewer
`HelpCards`, the help-card engine of the Viewer's drawing help, which the diagram family serves; both are runtime
dependencies rather than build-time ones, so the Viewer is referenced without `PrivateAssets` and both reach a
consuming application transitively. The three provider-specific packages each carry runtime dependencies of their
own, deliberately kept out of Core: `AgentKitAgentsChatClient` carries `Microsoft.Agents.AI`
(the Microsoft Agent Framework runtime, which brings the `Microsoft.Extensions.AI` chat-client middleware),
`AgentKitAgentsCopilot` carries `Microsoft.Copilot.SDK` (the GitHub Copilot SDK, whose native runtime the hosting
application provisions by referencing the SDK directly) and `Microsoft.Agents.AI.Abstractions` (the Agent Framework's
agent and session base types, for the agent AgentKit carries over Copilot sessions), and `AgentKitAgentsOllama` carries
`OllamaSharp` (the Ollama client library) — which is precisely what keeps that provider-specific dependency out of the
chat-client adapter serving every `IChatClient` provider alike. Each is a third-party published library providing
functionality not developed within the program, so each is a runtime OTS item and appears in the first table below; its
integration is detailed in its dedicated design document, and the relevant system design records the dependency. Every
OTS tool listed below is a build-time or quality-pipeline tool rather than a runtime library dependency: each provides
one stage of the documentation, requirements-traceability, testing, and quality-reporting pipeline invoked by
`build.ps1`, `lint.ps1`, and the `.github/workflows/build.yaml` CI workflow, and none of those tools are linked into, or
shipped with, the compiled NuGet package. ApiMark is the one of those tools that runs as part of the package build
itself rather than as a separate pipeline step; it is still build-time only — referenced with `PrivateAssets="All"` so
it never becomes a transitive dependency, and never linked into or shipped as runtime code. Only its Markdown *output*
is placed inside the package.

## Runtime OTS Items

These are shipped with the AgentKit packages, directly or transitively. Each is a part of every system with a unit
that imports it, and each such unit records a dependency on it in the architecture model. The Used By column lists
those packages.

| OTS Item | Used By (`DemaConsulting.AgentKit.*`) | Purpose |
| --- | --- | --- |
| CanvasNet | Tools.Visual | Image decoding, cropping, encoding; drawing documents; drawing help cards |
| FileScope | Core, Tools, Tools.Visual, Agents.Copilot | Confined reads, references, file identity |
| HelpCards | Tools.Visual | Filtering, finding and rendering the drawing help cards |
| Microsoft.Agents.AI | Agents.ChatClient | `ChatClientAgent`, an `AIAgent` built from an `IChatClient` |
| Microsoft.Agents.AI.Abstractions | Agents.ChatClient, Agents.Copilot | `AIAgent`, `AgentSession`, context providers |
| Microsoft.Copilot.SDK | Agents.Copilot | `CopilotClient`, session options, permission RPC, events |
| Microsoft.Extensions.AI | Agents.ChatClient | `FunctionInvokingChatClient`, `ChatClientBuilder` |
| Microsoft.Extensions.AI.Abstractions | Core, Tools, Tools.Visual, Agents.* | `AIFunction`/`AIContent` tool currency |
| OllamaSharp | Agents.Ollama | Loaded-model report, context-length option |

Each runtime item's design document (`docs/design/ots/{ots-name}.md`) records its Purpose, Features Used, and
Integration Pattern; its requirements and verification evidence are recorded in `docs/reqstream/ots/{ots-name}.yaml`
and `docs/verification/ots/{ots-name}.md`.

## OTS Tools

These build, test, document, and check the repository and never ship. They are the parts of the repository's
Toolchain, not of any system.

![Toolchain](ToolchainView.svg)

| OTS Tool | Purpose |
| --- | --- |
| ApiMark | Generates Markdown API reference documentation from XML doc comments |
| BuildMark | Generates build-notes documentation from GitHub Actions metadata |
| CanvasNet Tool | Draws and compares the README picture (banner and architecture figure) at authoring time |
| FileAssert | Validates generated documents (PDF) against acceptance criteria |
| LintMark | Lints and auto-fixes the Markdown files |
| PrintMark | Compiles Markdown documentation directly to PDF/A-3u, drawing its diagrams |
| ReqStream | Enforces requirements-to-test traceability |
| ReviewMark | Enforces file review coverage and currency |
| SarifMark | Converts CodeQL SARIF results into a markdown report |
| SbomMark | Embeds, verifies, and checks the SBOMs of the shipped packages |
| SonarMark | Generates a SonarCloud quality report |
| SonarScanner | Submits the static analysis and coverage of the build to SonarCloud |
| SysML2Tools | Validates the SysML2 architecture model and renders its views to SVG |
| TextLint | Spell-checks the documentation, configuration, and source files |
| VersionMark | Captures and publishes tool-version information |
| xUnit | Discovers and executes unit and integration tests |
| YamlLint | Lints and auto-fixes the YAML files |

Each tool's design document (`docs/design/ots/tools/{tool-name}.md`) records its Purpose, Features Used, and
Integration Pattern; its requirements and verification evidence are recorded in
`docs/reqstream/ots/tools/{tool-name}.yaml` and `docs/verification/ots/tools/{tool-name}.md`.
