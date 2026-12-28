# AgentKitAgentsOllama System Verification Design

This document describes the system-level verification strategy for the AgentKitAgentsOllama system.

## Verification Approach

The AgentKitAgentsOllama system is verified through three system-level tests that exercise the package
as a consumer meets it. The first covers reading: given what an Ollama server reported, the package
must answer with the window a conversation should be accounted against and with an honest account of
where that number came from, across the three states a real server moves between over a
conversation's life — the model loaded and running a length, the model known but not loaded, and an
application that stated the size it asked for. The second covers asking: the figure reported as
stated must be the figure every request actually asks the server for, proven by reading it back off
the bodies the real Ollama client sent.

A third covers choosing: a model chosen from the server's own catalog, with a window and an effort,
must run at exactly those. The catalog's listing and each model's description are replayed from
payloads captured from a live Ollama server, and the window and the thinking option are read
back off the chat request the real client sent.

The call-metadata behavior is verified at the unit level only. The system requirement
`AgentKitAgentsOllama-CallMetadata-ObservesTheCatalogAndCarriesTheSeedFaithfully` is evidenced by
two scenarios from *OllamaCallMetadataChatClient Unit Verification Design*, described below, because
the decorator's whole behavior — the catalog observation read from a stubbed installed-model listing and the
seed it refuses — is observable at its own boundary and a system-level run would add a server without adding
an assertion. The seed refusal is also verified one level up, where it is first enforced: the chat-client
package's system test
`AgentKitAgentsChatClient_CompleteAsync_OverRawOllamaSharp_SeedOutsideThirtyTwoBits_IsRefusedAndNothingReachesTheWire`
drives a raw Ollama client, given a profile declaring Ollama's seed range, through `CompleteAsync` and asserts the
out-of-range seed is refused before any session exists and nothing reaches the wire, so this package's guard is
defense in depth (see *AgentKitAgentsChatClient System Verification Design*).

The precedence is verified rather than trusted because its failure mode is silent. A session told a
window larger than the instance is running keeps going until the provider has already truncated the
conversation, and nothing downstream reports an error or can detect it afterwards.

Most tests in this system run with nothing started. The precedence is a pure function of what the
server reported, so hand-built and captured loaded-model values exercise it completely. The tests
that involve a transport — the system-level sizing scenario and the unit-level reading tests — start
an HTTP server on loopback, replay captured payloads from it or record what was sent to it, and
drive the real Ollama client against it. No outbound network access is made and no Ollama server is
contacted — the only server involved is started by the test and stops with it — but this is where
the repository's first mocking library is used, and why. See *OllamaContextWindow Unit Verification
Design* and *OllamaContextSizingChatClient Unit Verification Design*.

**What the system-level scope is, stated honestly.** The first scenario exercises the precedence,
which is where a wrong window would actually come from; it does not read a server. The reading of
one, including a server that declines a query, is verified at the unit level against payloads
captured verbatim from a live Ollama server. What is not automated is a run against a *live*
server: the captured payloads are replayed rather than re-fetched, so a future Ollama that changed
the shape of the loaded-model report would not be detected until the payloads were captured again.
Nor is it automated that an Ollama server *honors* a requested context length — that was measured by
hand and is recorded in *OllamaContextWindow Unit Verification Design*; what the tests prove is that
the request carries it. A live catalog run — the real listing, `think` and `num_ctx` received by a real
server, and the refusal of a window above the trained length — is recorded by the opt-in live suite and
described in *OllamaModelCatalog Unit Verification Design*; it is supplementary.

System tests reside in `AgentKitAgentsOllamaTests.cs` within the
`DemaConsulting.AgentKit.Agents.Ollama.Tests` project.

## Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None. No Ollama server is contacted and **no outbound network access is
  made**; the sizing scenario and the unit-level reading tests start their own HTTP server on
  loopback and stop it with the test
- **File system**: None
- **Mocking**: The precedence scenario uses hand-built `OllamaSharp` values. The sizing scenario and
  the unit level use WireMock.Net on loopback HTTP
- **Isolation**: Each test constructs its own reports and, where one is needed, its own server and
  client; no state is shared

## Acceptance Criteria

A system-level test run passes when all four scenarios below pass without error or exception beyond
those explicitly asserted. Any window reported under a source it did not come from, any figure other
than the conservative default when no instance was described, any assumed figure presented as
measured, any request reaching the server without the size the package reported as stated, any
window above the trained length accepted, and any chosen window or effort missing from the wire as
`num_ctx` or `think` constitutes a failure. For the call-metadata requirement, any response from an
installed model that carries no catalog observation or another model's, any observation reported as a
model version, and any seed outside the 32-bit range forwarded rather than refused, constitutes a failure.

## Test Scenarios

### Context Window: The Enforced Window Is Reported, and Every Figure Names Its Source

**Test**: `AgentKitAgentsOllama_ContextWindow_ReportsTheEnforcedWindowAndNamesItsSource`

Verifies the promise an application acts on, across the whole ladder in one scenario. One model is
asked about three times — reported as loaded at a length of the server's choosing, reported as not
loaded at all, and with the application stating the size it asked the server to run at — and the
scenario asserts that the first yields the loaded length sourced as the loaded model, the second the
conservative default sourced as assumed, and the third the stated figure sourced as stated. An
implementation that reported any of the three under the wrong source, or that invented a figure for
a model no instance was running, fails here.

### Context Sizing: Every Request Asks the Server for the Stated Window

**Test**: `AgentKitAgentsOllama_ContextSizing_EveryRequestAsksTheServerForTheStatedWindow`

Verifies that a stated window is true rather than merely claimed, end to end and over the wire. One
size chosen by the application is stated to the reading and composed onto the chat client; the
reading reports it as stated, two ordinary turns are then held through that client, and the scenario
asserts that both request bodies the server received asked for exactly that size. An implementation
that reported a figure it never asked for, or that asked only on the first turn, fails here — and
that second failure is the one nothing downstream could otherwise detect.

### Model Selection: The Chosen Model Runs With Its Window and Effort

**Test**: `AgentKitAgentsOllama_ModelSelection_ChosenModelRunsWithItsWindowAndEffort`

Verifies `AgentKitAgentsOllama-ModelCatalog-ListsWhatTheServerCanRun` and
`AgentKitAgentsOllama-ModelSelection-RunsAsChosen`, over HTTP through the real client. A WireMock
server replays the captured listing and descriptions and answers chat requests. An
`OllamaModelCatalog` over it selects `gemma4:e4b` with an 8,192-token window and the effort `none`,
requiring `Vision | ToolCalls`. `OllamaContextWindow.ReadAsync(ollama, selection, …)` reports 8,192
sourced as `Stated`, and one turn through a `ModelSettingsChatClient` over an
`OllamaContextSizingChatClient` sends a chat request naming the model, `num_ctx` 8,192 and
`think: false`. An implementation that reported the trained length instead, or dropped either
setting on the wire, fails here.

### Call Metadata: The Answering Model's Catalog Observation Is Reported and an Unrepresentable Seed Is Refused

**Tests**:

- `OllamaCallMetadataChatClient_GetResponse_StampsACatalogObservation_NeverAModelVersion`
- `OllamaCallMetadataChatClient_GetResponse_Seed_IsRefusedWhenItDoesNotFitInt32`

Verifies `AgentKitAgentsOllama-CallMetadata-ObservesTheCatalogAndCarriesTheSeedFaithfully`. The
first serves a listing of two installed models over the real Ollama client and asserts a response from
one of them carries an observation of that model, with its digest, under the catalog-observation key the
chat-client adapter reads, and no model version. The
second asserts a seed that does not fit in 32 bits is refused before anything is forwarded, and one
that fits reaches the wrapped client unchanged. The refusal is this unit's own, the second line of defense: a
host that gives the chat-client package's session factory a profile declaring Ollama's range has the seed
refused first, before any session exists, as the system verification of that package shows. The remaining
scenarios — the cache, a failed lookup, a model the server does not list, the raw-versus-decorated comparison,
the profile helper and the composition guards — are in *OllamaCallMetadataChatClient
Unit Verification Design*.
