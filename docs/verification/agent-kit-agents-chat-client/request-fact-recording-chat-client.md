## RequestFactRecordingChatClient Unit Verification Design

This document describes the unit-level verification strategy for the
`RequestFactRecordingChatClient` class and the `TurnCapture` and `RequestFacts` types it owns.

### Verification Approach

`RequestFactRecordingChatClient` is verified through unit tests that use it as its callers do — as an
`IChatClient` — rather than by reaching past that interface. The classes are internal and are reachable
here only because the package makes their internals visible to this test project; the recorder is
nonetheless exercised through the two members a chat client has, so a test proves what a caller would
observe. The capture is created and read as the session does: put in the request options, filled by the
recorder, read afterwards.

**The decisive scenario runs it in the arrangement it exists for.** The class is placed beneath a
real `FunctionInvokingChatClient`, a tool is offered, and a provider is scripted to call that tool
and then answer — which is two requests reporting two different prompt sizes — with a capture in the
options the loop is given. The scenario asserts that the capture holds one record per request, in order,
that each request really reached the recorder carrying the capture (so the loop's copying of the options
keeps it), that the last record is the last request's prompt, and that the response the loop returns
reports the **sum**. Asserting only the last would leave the reader to take the aggregation on trust, and
the difference between the numbers is the whole reason the class exists. The tool-invoking layer is used
as itself rather than simulated: whether it aggregates usage and how it copies options are properties of
that off-the-shelf component and are exactly what is under verification; a stand-in would verify the
stand-in. The provider beneath it is the hand-written recording `IChatClient` the rest of this system's
unit tests use, which contacts nothing and answers from a script — and whose usage figures are scripted
because usage is the fact under test. Its streaming member renders the same scripted answer as the
stream a provider would produce.

**The invariant is asserted as one scenario.** Through a single recorder, calls that report everything
alternate with calls that report nothing, as responses and as streams, each with a capture of its own;
each call's record must equal exactly what that call reported. A tool-calling turn through the real loop
whose final request reports nothing is then asserted to have that request as its last record. Because the
class holds no state, the only way these assertions can pass is that no fact crossed from one call to the
next.

**What is out of automated scope, stated honestly.** A live run against a real provider is not
automated: no assertion here needs a network, credentials or a model's non-determinism. That the capture
is absent from what a real provider's client puts on the wire is asserted by the session adapter's
wire tests, over the real OllamaSharp and OpenAI chat clients, which are linked to the requirement here.

Unit tests reside in `RequestFactRecordingChatClientTests.cs`, with the recording client in
`RecordingChatClient.cs`, both within the `DemaConsulting.AgentKit.Agents.ChatClient.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None; no provider is contacted and **no network access is used**
- **Mocking**: A hand-written recording `IChatClient` and a hand-written streaming `IChatClient`; no
  mocking framework
- **File system**: None
- **Isolation**: Each test constructs its own provider, recorder and capture; no state is shared

### Acceptance Criteria

A unit test run passes when every scenario below passes without error or exception beyond those
explicitly asserted. Any record that is not exactly what its request reported, any fact of one call
present in the record of another, any request beneath a tool-calling loop that does not reach the recorder
carrying the capture, any capture key that reaches the client beneath the recorder or changes the options
the caller holds, any request without a capture that is recorded or whose options are not passed through
untouched, any stream whose usage is not the sum of its usage contents or whose model and finish reason
are not the last named, any stream that is not recorded however it ended or loses an update, and any turn
usage counter reported as a sum when a request omitted it constitutes a failure.

### Test Scenarios

#### AgentKitAgentsChatClient-RequestFactRecordingChatClient-RecordsEachRequestSeparately: One Record per Request

**Tests**:

- `RequestFactRecordingChatClient_GetResponse_RecordsExactlyWhatTheResponseReported`
- `RequestFactRecordingChatClient_BeneathToolInvocation_CaptureSurvivesOptionCloning`

The first makes one request whose response reports input and output tokens, a model, a finish reason, a
stamped version and a catalog observation, and asserts the capture holds one record with each as
reported and that the answer came back untouched.

The second pins the rule, and it is arranged as the defect was. A tool is offered, a provider is
scripted to call it and then answer, and the class sits beneath a real tool-invoking layer given options
that carry a capture. Two requests are made; the capture holds two records with prompts 100 and 150, in
that order, the last is 150, and the response the layer returns reports 250. Both are asserted, because
the point is the difference: 250 is what a session reading `ChatResponse.Usage` would take as
occupancy, and it is larger than the conversation ever was. The key is shown to have reached the
provider on neither request while the tool still was. The scripted sizes are unequal and neither is a
factor of their sum, so no reading can be mistaken for another by coincidence.

#### AgentKitAgentsChatClient-RequestFactRecordingChatClient-CallFactsAreOnlyThatCallsFacts: Call N Reports Only Call N

**Test**: `RequestFactRecordingChatClient_Record_CallNFactsAreOnlyCallNFacts_IncludingWhenCallNReportsNothing`

Through one recorder, six calls are scripted — a response reporting everything, a response reporting
nothing, a stream reporting everything, a stream reporting nothing, a response reporting everything, a
stream reporting nothing — and each call's capture is asserted to hold exactly one record equal to what
that call reported: the full ones carry every fact (a stream carries no version or observation), and
every one that reported nothing is a record of nulls, including the one that follows a fully reported
call. Then a tool-calling turn through the real loop, whose first request reports everything and whose
final request reports nothing, is asserted to hold those two records in order, the last being the one
of nulls, and the turn's usage to be not reported rather than the first request's subtotal.

#### AgentKitAgentsChatClient-RequestFactRecordingChatClient-CaptureNeverReachesTheProvider: The Capture Stays Inside

**Tests**:

- `RequestFactRecordingChatClient_GetResponse_WithoutACapture_RecordsNothingAndPassesThrough`
- `RequestFactRecordingChatClient_GetResponse_WithACapture_ForwardsTheOptionsWithoutItsKey`
- `AgentKitAgentsChatClient_CompleteAsync_OverOllamaSharp_SendsNoToolsAndMapsOptions`
- `AgentKitAgentsChatClient_CompleteAsync_OverOpenAiCompatible_SendsNoToolsAndMapsOptions`

The first sends one request with options that carry no capture and one with no options, and asserts
the provider received the very same options instance and then none, and that nothing was recorded. The
second sends options carrying the capture next to a temperature and another additional property, and
options carrying only the capture, and asserts the provider's options lack the key while keeping the
temperature and the other property, that an otherwise empty property set is forwarded as none, and that
the caller's own options still carry the capture afterwards — so a layer that reuses them is not blinded.
The third and fourth are the wire tests of the session adapter: a completion over the real OllamaSharp
client and over the real OpenAI chat client, each reading back the request body the server would
receive, assert among their other checks that neither the capture's key nor anything named `agentkit`
is in it.

#### AgentKitAgentsChatClient-RequestFactRecordingChatClient-RecordsAStreamFromItsOwnUpdates: A Stream Is Its Own Request

**Tests**:

- `RequestFactRecordingChatClient_GetStreamingResponse_RecordsTheStreamsOwnFactsAndPassesUpdatesThrough`
- `RequestFactRecordingChatClient_GetStreamingResponse_UsageContentsAreSummedAndLastNamesWin`
- `RequestFactRecordingChatClient_GetStreamingResponse_AbandonedStream_IsStillRecorded`

The first consumes a whole streamed answer that names a model, finishes and reports usage in a last
update, and asserts every update reached the caller in order and the record holds the usage, model and
finish reason, with no version or catalog observation. The second is a stream that reports input tokens
in its first update and output tokens in its last, and names two models and a finish reason in different
updates; it asserts the record holds both counters and the last model and finish reason named. The third
reads one update from a stream and stops, and asserts the record was still appended with what the stream
had stated.

#### AgentKitAgentsChatClient-RequestFactRecordingChatClient-SumsTurnUsageOnlyWhenComplete: A Subtotal Is Not a Total

**Test**: `RequestFactRecordingChatClient_TurnUsage_IsReportedOnlyWhenEveryRequestReportedIt`

Asserts a capture that has seen no request reports no usage, then makes two requests that both report
input tokens and only the first output tokens, and asserts the input counter is the sum (14) while the
output counter is null rather than the first request's 2.
