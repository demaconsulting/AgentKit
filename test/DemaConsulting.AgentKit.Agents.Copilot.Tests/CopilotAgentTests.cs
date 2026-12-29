using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Copilot;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace DemaConsulting.AgentKit.Agents.Copilot.Tests;

/// <summary>
///     Unit tests for <see cref="CopilotAgent"/> and <see cref="CopilotAgentSession"/>: opening and
///     resuming the runtime session, releasing it after every run, streaming, attachments,
///     serialization, and the serialization of runs on one conversation.
/// </summary>
/// <remarks>
///     The agent is built over a scripted runtime through <see cref="CopilotAgentFactory.CreateAgent"/>,
///     so the configurations it hands the runtime are the factory's real ones — the documented
///     dependency the agent is built on — and every event it maps is a real SDK event object.
/// </remarks>
public class CopilotAgentTests
{
    /// <summary>
    ///     Proves a conversation's first run creates one runtime session, confined to the agent's
    ///     tools, and records that session's identity on the conversation.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_FirstRun_CreatesAConfinedSessionAndRecordsItsId()
    {
        // Arrange: an agent over a scripted runtime, and a fresh conversation
        var runtime = new FakeCopilotRuntime(_ => [Answered("hello")]);
        var agent = MakeAgent(runtime);
        var session = (CopilotAgentSession)await agent.CreateSessionAsync(TestContext.Current.CancellationToken);

        // Act
        await agent.RunAsync("hi", session, cancellationToken: TestContext.Current.CancellationToken);

        // Assert: one session created, confined, and its identity recorded; nothing resumed
        var config = Assert.Single(runtime.Configs);
        Assert.Equal(["custom:doc_read"], config.Tools.AvailableTools);
        Assert.NotNull(config.Permissions.OnRequest);
        Assert.Empty(runtime.Resumes);
        Assert.Equal("session-1", session.SessionId);
    }

    /// <summary>
    ///     Proves a later run resumes the recorded runtime session rather than creating another, and
    ///     resumes it under the same confinement it was created with.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_LaterRun_ResumesTheRecordedSessionWithTheSameConfinement()
    {
        // Arrange
        var runtime = new FakeCopilotRuntime(_ => [Answered("ok")]);
        var agent = MakeAgent(runtime);
        var session = await agent.CreateSessionAsync(TestContext.Current.CancellationToken);

        // Act: two runs on one conversation
        await agent.RunAsync("first", session, cancellationToken: TestContext.Current.CancellationToken);
        await agent.RunAsync("second", session, cancellationToken: TestContext.Current.CancellationToken);

        // Assert: one creation, then one resumption of that same session, identically confined
        var created = Assert.Single(runtime.Configs);
        var (resumedId, resumed) = Assert.Single(runtime.Resumes);
        Assert.Equal("session-1", resumedId);
        Assert.Equal(created.Tools.AvailableTools, resumed.Tools.AvailableTools);
        Assert.Equal(
            created.Tools.Definitions!.Select(tool => tool.Name),
            resumed.Tools.Definitions!.Select(tool => tool.Name));
        Assert.Contains(CopilotAgentFactory.BuiltInGitHubMcpServer, resumed.Mcp.DisabledServers!);
        Assert.NotNull(resumed.Permissions.OnRequest);
        Assert.Equal("second", runtime.Channels[1].Prompts.Single());
    }

    /// <summary>
    ///     Proves the runtime session is released after every successful run, and stays resumable:
    ///     the next run resumes it rather than creating a replacement.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_AfterEveryRun_ReleasesTheSessionAndKeepsItResumable()
    {
        // Arrange
        var runtime = new FakeCopilotRuntime(_ => [Answered("ok")]);
        var agent = MakeAgent(runtime);
        var session = await agent.CreateSessionAsync(TestContext.Current.CancellationToken);

        // Act
        await agent.RunAsync("first", session, cancellationToken: TestContext.Current.CancellationToken);
        await agent.RunAsync("second", session, cancellationToken: TestContext.Current.CancellationToken);

        // Assert: each run's channel released exactly once, and the conversation still names the
        // session the first run created
        Assert.All(runtime.Channels, channel => Assert.Equal(1, channel.DisposeCount));
        Assert.Equal("session-1", ((CopilotAgentSession)session).SessionId);
    }

    /// <summary>
    ///     Proves a run made without a conversation opens its runtime session through the opener
    ///     whose sessions are deleted on release, because nothing could ever resume it, and still
    ///     releases it.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_WithoutASession_UsesASessionDeletedAfterTheRun()
    {
        // Arrange: separate runtimes behind the keeping and the deleting opener
        var kept = new FakeCopilotRuntime(_ => [Answered("ok")]);
        var deleted = new FakeCopilotRuntime(_ => [Answered("ok")]);
        var agent = CopilotAgentFactory.CreateAgent(
            [AIFunctionFactory.Create(() => "ok", "doc_read")],
            instructions: null,
            onPermissionRequest: null,
            name: null,
            model: null,
            workingDirectory: null,
            kept.Opener,
            kept.Resumer,
            deleted.Opener);

        // Act: a run with no conversation
        await agent.RunAsync("one-off question", cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(kept.Configs);
        Assert.Single(deleted.Configs);
        Assert.Equal(1, Assert.Single(deleted.Channels).DisposeCount);
    }

    /// <summary>
    ///     Proves a run that fails still releases its runtime session, and still records it, so the
    ///     conversation is not orphaned.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_OnFailure_ReleasesTheSession()
    {
        // Arrange: a turn the runtime fails
        var runtime = new FakeCopilotRuntime(_ =>
            [new ScriptedTurn([], Failure: new InvalidOperationException("transport lost"))]);
        var agent = MakeAgent(runtime);
        var session = (CopilotAgentSession)await agent.CreateSessionAsync(TestContext.Current.CancellationToken);

        // Act
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => agent.RunAsync("q", session, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal("transport lost", failure.Message);
        Assert.Equal(1, Assert.Single(runtime.Channels).DisposeCount);
        Assert.Equal("session-1", session.SessionId);
    }

    /// <summary>
    ///     Proves a run canceled while its turn is in flight releases its runtime session.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_OnCancellation_ReleasesTheSession()
    {
        // Arrange: a turn that runs until it is canceled, and signals when it has started
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new FakeCopilotRuntime(_ =>
        [
            new ScriptedTurn([], During: async token =>
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            }),
        ]);
        var agent = MakeAgent(runtime);
        var session = await agent.CreateSessionAsync(TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();

        // Act: cancel once the turn is running
        var run = agent.RunAsync("q", session, cancellationToken: cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(1, Assert.Single(runtime.Channels).DisposeCount);
    }

    /// <summary>
    ///     Proves a run canceled while its turn is in flight asks the runtime to abort the turn, and
    ///     does so before the session is released.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_OnCancellation_AbortsTheTurnBeforeReleasingTheSession()
    {
        // Arrange: a turn that runs until canceled
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new FakeCopilotRuntime(_ => [RunningUntilCanceled(started)]);
        var agent = MakeAgent(runtime);
        var session = await agent.CreateSessionAsync(TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();

        // Act
        var run = agent.RunAsync("q", session, cancellationToken: cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();

        // Assert: the cancellation still surfaces; one abort, made while the session was held
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        var channel = Assert.Single(runtime.Channels);
        Assert.Equal(1, channel.AbortCount);
        Assert.True(channel.OpenAtAbort);
        Assert.Equal(1, channel.DisposeCount);
        Assert.Equal(["send", "abort"], channel.Operations);
    }

    /// <summary>
    ///     Proves a streamed run whose enumeration is abandoned aborts the turn it no longer reads.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_AbandonedEnumeration_AbortsTheTurn()
    {
        // Arrange: a turn that has produced an update and then runs until canceled
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new FakeCopilotRuntime(_ =>
            [RunningUntilCanceled(started, CopilotEvents.ToolStart("call-1", "doc_read"))]);
        var agent = MakeAgent(runtime);

        // Act: read one update, then stop reading and dispose the enumeration
        var enumerator = agent.RunStreamingAsync("q", cancellationToken: TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await enumerator.MoveNextAsync());
        await enumerator.DisposeAsync();

        // Assert
        var channel = Assert.Single(runtime.Channels);
        Assert.Equal(1, channel.AbortCount);
        Assert.True(channel.OpenAtAbort);
        Assert.Equal(1, channel.DisposeCount);
    }

    /// <summary>
    ///     Proves a turn that ended on its own is never aborted: not when it completed, and not when
    ///     the runtime had already reported the session idle before the run was canceled.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_Completed_DoesNotAbort()
    {
        // Arrange: one run that completes, and one canceled after the session reported idle
        var completed = new FakeCopilotRuntime(_ => [Answered("done")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var idle = new FakeCopilotRuntime(_ => [RunningUntilCanceled(started, CopilotEvents.Idle())]);
        using var cancellation = new CancellationTokenSource();

        // Act
        await MakeAgent(completed).RunAsync("q", cancellationToken: TestContext.Current.CancellationToken);
        var run = MakeAgent(idle).RunAsync("q", cancellationToken: cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        // Assert
        Assert.Equal(0, Assert.Single(completed.Channels).AbortCount);
        Assert.Equal(0, Assert.Single(idle.Channels).AbortCount);
        Assert.Equal(1, idle.Channels[0].DisposeCount);
    }

    /// <summary>
    ///     Proves only the root agent's idle ends the turn: a sub-agent going idle does not stop a
    ///     canceled run from aborting.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_SubAgentIdle_DoesNotCountAsTheTurnEnding()
    {
        // Arrange
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new FakeCopilotRuntime(_ => [RunningUntilCanceled(started, CopilotEvents.Idle(agentId: "sub-1"))]);
        var agent = MakeAgent(runtime);
        using var cancellation = new CancellationTokenSource();

        // Act
        var run = agent.RunAsync("q", cancellationToken: cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        // Assert
        Assert.Equal(1, Assert.Single(runtime.Channels).AbortCount);
    }

    /// <summary>
    ///     Proves an abort the runtime refuses is logged and does not delay or replace anything: the
    ///     session is still released and the cancellation still surfaces.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_AbortFails_StillReleasesAndSurfacesTheCancellation()
    {
        // Arrange: an abort that throws, with the default bound, which a wait would exceed by far
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new FakeCopilotRuntime(_ =>
            [RunningUntilCanceled(started, onAbort: _ => throw new InvalidOperationException("abort refused"))]);
        var logger = new CapturingLogger();
        var agent = MakeAgent(runtime, logger: logger);
        using var cancellation = new CancellationTokenSource();

        // Act
        var run = agent.RunAsync("q", cancellationToken: cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(1, Assert.Single(runtime.Channels).DisposeCount);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal("CopilotTurnAbortFailed", entry.EventId.Name);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("abort refused", entry.Exception?.Message);
    }

    /// <summary>
    ///     Proves a turn that never goes idle after the abort is waited for only up to the bound,
    ///     logged, and then the session is released.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_AbortNeverGoesIdle_IsBoundedAndStillReleases()
    {
        // Arrange: an abort the runtime accepts but never follows with an idle, and a short bound
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new FakeCopilotRuntime(_ =>
            [RunningUntilCanceled(started, onAbort: _ => Task.CompletedTask)]);
        var logger = new CapturingLogger();
        var agent = MakeAgent(runtime, abortTimeout: TimeSpan.FromMilliseconds(50), logger: logger);
        using var cancellation = new CancellationTokenSource();

        // Act
        var run = agent.RunAsync("q", cancellationToken: cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(1, Assert.Single(runtime.Channels).DisposeCount);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal("CopilotTurnNotIdleAfterAbort", entry.EventId.Name);
        Assert.Equal(LogLevel.Warning, entry.Level);
    }

    /// <summary>
    ///     Proves a send that never returns, not even when canceled, cannot hold up the abort or the
    ///     release: both happen, and the run ends, within the bound.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_SendNeverReturns_AbortsAndReleasesWithinTheBound()
    {
        // Arrange: a send that ignores its cancellation and never completes, an abort that goes
        // idle as usual, and a bound far shorter than the test's own deadline
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new FakeCopilotRuntime(_ =>
        [
            new ScriptedTurn(
                [],
                During: _ =>
                {
                    started.TrySetResult();
                    return never.Task;
                }),
        ]);
        var agent = MakeAgent(runtime, abortTimeout: TimeSpan.FromMilliseconds(200));
        using var cancellation = new CancellationTokenSource();

        // Act
        var run = agent.RunAsync("q", cancellationToken: cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();

        // Assert: the run ends within the bound rather than waiting on the send, after the abort
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        var channel = Assert.Single(runtime.Channels);
        Assert.Equal(1, channel.AbortCount);
        Assert.True(channel.OpenAtAbort);
        Assert.Equal(1, channel.DisposeCount);

        // The abandoned send's eventual failure is observed, not thrown anywhere
        never.SetException(new InvalidOperationException("late failure"));
    }

    /// <summary>
    ///     Proves an abort call that never returns, not even when canceled, is given up on at the
    ///     bound, so the release still happens.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_AbortNeverReturns_IsBoundedAndStillReleases()
    {
        // Arrange: an abort that ignores its token and never completes, and a short bound
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hung = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new FakeCopilotRuntime(_ =>
            [RunningUntilCanceled(started, onAbort: _ => hung.Task)]);
        var logger = new CapturingLogger();
        var agent = MakeAgent(runtime, abortTimeout: TimeSpan.FromMilliseconds(200), logger: logger);
        using var cancellation = new CancellationTokenSource();

        // Act
        var run = agent.RunAsync("q", cancellationToken: cancellation.Token);
        await started.Task;
        await cancellation.CancelAsync();

        // Assert: the run ends within the bound, with one abort made and one release
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        var channel = Assert.Single(runtime.Channels);
        Assert.Equal(1, channel.AbortCount);
        Assert.Equal(1, channel.DisposeCount);
        Assert.Equal("CopilotTurnNotIdleAfterAbort", Assert.Single(logger.Entries).EventId.Name);

        // The abandoned abort's eventual failure is observed, not thrown anywhere
        hung.SetException(new InvalidOperationException("late failure"));
    }

    /// <summary>
    ///     Proves the model's reasoning deltas are streamed as reasoning content.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_ReasoningDeltas_AreStreamedAsReasoningContent()
    {
        // Arrange: two reasoning deltas and an empty one
        SessionEvent[] events =
        [
            CopilotEvents.ReasoningDelta("Let me "),
            CopilotEvents.ReasoningDelta(string.Empty),
            CopilotEvents.ReasoningDelta("think."),
        ];
        var runtime = new FakeCopilotRuntime(_ => [new ScriptedTurn(events)]);
        var agent = MakeAgent(runtime);

        // Act
        var updates = await Collect(agent, "q");

        // Assert: each non-empty delta is its own reasoning update, not text, carrying its own event
        Assert.Equal(2, updates.Count);
        var reasoning = updates.SelectMany(update => update.Contents).OfType<TextReasoningContent>().ToList();
        Assert.Equal(["Let me ", "think."], reasoning.Select(r => r.Text));
        Assert.Same(events[0], reasoning[0].RawRepresentation);
        Assert.Same(events[2], reasoning[1].RawRepresentation);
        Assert.All(updates, update => Assert.IsType<TextReasoningContent>(Assert.Single(update.Contents)));
    }

    /// <summary>
    ///     Proves tool-call argument deltas, response-size ticks, intent changes and tool progress are
    ///     each forwarded raw as their own update, in order, and never merged.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_ProgressEvents_AreForwardedRawAndNotCoalesced()
    {
        // Arrange: two deltas of one call, which must stay two updates, among the other kinds
        SessionEvent[] events =
        [
            CopilotEvents.ToolCallDelta("call-1", "{\"pa"),
            CopilotEvents.ToolCallDelta("call-1", "th\":1}"),
            CopilotEvents.StreamingDelta(4096),
            CopilotEvents.Intent("Reading the notes"),
            CopilotEvents.ToolProgress("call-1", "50%"),
        ];
        var runtime = new FakeCopilotRuntime(_ => [new ScriptedTurn(events)]);
        var agent = MakeAgent(runtime);

        // Act
        var updates = await Collect(agent, "q");

        // Assert: one update per event, the raw event attached, nothing but a bare content item
        Assert.Equal(events.Length, updates.Count);
        for (var index = 0; index < events.Length; index++)
        {
            var content = Assert.Single(updates[index].Contents);
            Assert.Equal(typeof(AIContent), content.GetType());
            Assert.Same(events[index], content.RawRepresentation);
            Assert.Same(events[index], updates[index].RawRepresentation);
            Assert.Equal(ChatRole.Assistant, updates[index].Role);
            Assert.Equal(agent.Id, updates[index].AgentId);
        }
    }

    /// <summary>
    ///     Proves progress and reasoning events a sub-agent produced are not forwarded.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_NestedProgressEvents_AreNotForwarded()
    {
        // Arrange
        var runtime = new FakeCopilotRuntime(_ =>
        [
            new ScriptedTurn(
            [
                CopilotEvents.ToolCallDelta("nested-1", "{}", agentId: "sub-1"),
                WithAgent(CopilotEvents.StreamingDelta(10), "sub-1"),
                WithAgent(CopilotEvents.Intent("nested intent"), "sub-1"),
                WithAgent(CopilotEvents.ToolProgress("nested-1", "50%"), "sub-1"),
                WithAgent(CopilotEvents.ReasoningDelta("nested thought"), "sub-1"),
            ]),
        ]);
        var agent = MakeAgent(runtime);

        // Act
        var updates = await Collect(agent, "q");

        // Assert
        Assert.Empty(updates);
    }

    /// <summary>
    ///     Proves the non-streaming run's answer and message structure are the same with progress
    ///     events interleaved as without them: the forwarded raw items add content, never text or
    ///     messages.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_ProgressEvents_LeaveTheResponseTextUnchanged()
    {
        // Arrange: the same answer streamed plain, and with every progress kind between its deltas
        var plain = new FakeCopilotRuntime(_ =>
        [
            new ScriptedTurn(
            [
                CopilotEvents.Delta("The notes ", "m1"),
                CopilotEvents.Delta("say hello.", "m1"),
                CopilotEvents.Assistant("The notes say hello.", messageId: "m1"),
            ]),
        ]);
        var busy = new FakeCopilotRuntime(_ =>
        [
            new ScriptedTurn(
            [
                CopilotEvents.Intent("Reading"),
                CopilotEvents.ToolCallDelta("call-1", "{}"),
                CopilotEvents.Delta("The notes ", "m1"),
                CopilotEvents.StreamingDelta(10),
                CopilotEvents.ReasoningDelta("thinking"),
                CopilotEvents.Delta("say hello.", "m1"),
                CopilotEvents.ToolProgress("call-1", "50%"),
                CopilotEvents.Assistant("The notes say hello.", messageId: "m1"),
            ]),
        ]);

        // Act
        var expected = await MakeAgent(plain).RunAsync("q", cancellationToken: TestContext.Current.CancellationToken);
        var actual = await MakeAgent(busy).RunAsync("q", cancellationToken: TestContext.Current.CancellationToken);

        // Assert: the text is identical, and so are the messages that carry it
        Assert.Equal("The notes say hello.", actual.Text);
        Assert.Equal(expected.Messages.Select(message => (message.Role, message.Text)), actual.Messages.Select(message => (message.Role, message.Text)));
    }

    /// <summary>
    ///     Proves an agent with no tools forwards progress events and runs like any other.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_NoToolsAgent_ForwardsProgressEventsAndRuns()
    {
        // Arrange
        var message = CopilotEvents.Assistant("plain answer");
        var runtime = new FakeCopilotRuntime(_ =>
            [new ScriptedTurn([CopilotEvents.Intent("Answering"), CopilotEvents.StreamingDelta(5), message], message)]);
        var agent = MakeAgent(runtime, tools: []);

        // Act
        var updates = await Collect(agent, "q");

        // Assert
        Assert.Equal(2, updates.SelectMany(update => update.Contents).Count(content => content.GetType() == typeof(AIContent) && content.RawRepresentation is not AssistantMessageEvent));
        Assert.Equal("plain answer", Assert.Single(updates.SelectMany(update => update.Contents).OfType<TextContent>()).Text);
        Assert.Equal(1, Assert.Single(runtime.Channels).DisposeCount);
    }

    /// <summary>
    ///     Proves the root agent's text deltas are streamed as text as they arrive, and the final
    ///     assistant message does not repeat the text the deltas already carried.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_TextDeltas_AreStreamedAsTextContent()
    {
        // Arrange: two deltas, then the complete message they belong to
        var runtime = new FakeCopilotRuntime(_ =>
        [
            new ScriptedTurn(
            [
                CopilotEvents.Delta("Hel", "m1"),
                CopilotEvents.Delta("lo", "m1"),
                CopilotEvents.Assistant("Hello", messageId: "m1"),
            ]),
        ]);
        var agent = MakeAgent(runtime);

        // Act
        var updates = await Collect(agent, "hi");

        // Assert: the text arrives exactly once, as the deltas
        var texts = updates.SelectMany(update => update.Contents).OfType<TextContent>().Select(text => text.Text);
        Assert.Equal(["Hel", "lo"], texts);
        Assert.All(updates, update => Assert.Equal(agent.Id, update.AgentId));
        Assert.Equal("m1", updates[0].MessageId);
    }

    /// <summary>
    ///     Proves a final assistant message whose text never streamed is still delivered as text, so
    ///     a runtime that sent no deltas loses nothing.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_MessageWithoutDeltas_IsDeliveredAsText()
    {
        // Arrange
        var runtime = new FakeCopilotRuntime(_ => [Answered("whole answer")]);
        var agent = MakeAgent(runtime);

        // Act
        var updates = await Collect(agent, "hi");

        // Assert
        var text = Assert.Single(updates.SelectMany(update => update.Contents).OfType<TextContent>());
        Assert.Equal("whole answer", text.Text);
    }

    /// <summary>
    ///     Proves a tool call and its result are streamed under the identifier the runtime gave the
    ///     call, with the call's arguments and the result's content.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_ToolCallAndResult_AreStreamedWithTheRuntimesCallId()
    {
        // Arrange
        var start = CopilotEvents.ToolStart("call-7", "doc_read");
        start.Data.Arguments = JsonDocument.Parse("""{"path":"notes.txt"}""").RootElement.Clone();
        var runtime = new FakeCopilotRuntime(_ =>
            [new ScriptedTurn([start, CopilotEvents.ToolComplete("call-7", "the notes")])]);
        var agent = MakeAgent(runtime);

        // Act
        var updates = await Collect(agent, "read the notes");

        // Assert
        var call = Assert.Single(updates.SelectMany(update => update.Contents).OfType<FunctionCallContent>());
        Assert.Equal("call-7", call.CallId);
        Assert.Equal("doc_read", call.Name);
        Assert.Equal("notes.txt", ((JsonElement)call.Arguments!["path"]!).GetString());

        var resultUpdate = Assert.Single(updates, update => update.Contents.OfType<FunctionResultContent>().Any());
        var result = resultUpdate.Contents.OfType<FunctionResultContent>().Single();
        Assert.Equal(ChatRole.Tool, resultUpdate.Role);
        Assert.Equal("call-7", result.CallId);
        Assert.Equal("the notes", result.Result);
    }

    /// <summary>
    ///     Proves a failed tool call streams the runtime's error as its result, or a fixed message
    ///     when the runtime gave none.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_ToolFailure_StreamsTheErrorAsTheResult()
    {
        // Arrange
        var runtime = new FakeCopilotRuntime(_ =>
        [
            new ScriptedTurn(
            [
                CopilotEvents.ToolStart("call-1", "doc_read"),
                CopilotEvents.ToolFailure("call-1", "Denied: outside every permitted location."),
                CopilotEvents.ToolStart("call-2", "doc_read"),
                CopilotEvents.ToolFailure("call-2", null),
            ]),
        ]);
        var agent = MakeAgent(runtime);

        // Act
        var updates = await Collect(agent, "q");

        // Assert
        var results = updates.SelectMany(update => update.Contents).OfType<FunctionResultContent>().ToList();
        Assert.Equal("Denied: outside every permitted location.", results[0].Result);
        Assert.Equal("Tool execution failed", results[1].Result);
    }

    /// <summary>
    ///     Proves events a sub-agent produced are not streamed: they were never part of this
    ///     conversation.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_NestedAgentEvents_AreNotStreamed()
    {
        // Arrange: a sub-agent's call, result and text around nothing of the root agent's own
        var runtime = new FakeCopilotRuntime(_ =>
        [
            new ScriptedTurn(
            [
                CopilotEvents.ToolStart("nested-1", "doc_read", agentId: "sub-1"),
                CopilotEvents.ToolComplete("nested-1", "nested result", agentId: "sub-1"),
                CopilotEvents.Delta("nested text", "m9", agentId: "sub-1"),
                CopilotEvents.Assistant("nested answer", agentId: "sub-1"),
                WithAgent(CopilotEvents.Error("a sub-agent's own error"), "sub-1"),
            ]),
        ]);
        var agent = MakeAgent(runtime);

        // Act
        var updates = await Collect(agent, "q");

        // Assert: nothing at all, and the sub-agent's error did not fail the run
        Assert.Empty(updates);
    }

    /// <summary>
    ///     Proves the runtime's per-request usage is streamed as usage content.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_AssistantUsage_IsStreamedAsUsageContent()
    {
        // Arrange
        var runtime = new FakeCopilotRuntime(_ => [new ScriptedTurn([CopilotEvents.AssistantUsage(120, 30)])]);
        var agent = MakeAgent(runtime);

        // Act
        var updates = await Collect(agent, "q");

        // Assert
        var usage = Assert.Single(updates.SelectMany(update => update.Contents).OfType<UsageContent>()).Details;
        Assert.Equal(120, usage.InputTokenCount);
        Assert.Equal(30, usage.OutputTokenCount);
        Assert.Equal(150, usage.TotalTokenCount);
        Assert.Equal(7, usage.CachedInputTokenCount);
        Assert.Equal(3, usage.AdditionalCounts!["CacheWriteTokens"]);
    }

    /// <summary>
    ///     Proves a session error the runtime reports for the root agent fails the run, naming the
    ///     error, and still releases the session.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_SessionError_FailsTheRunNamingTheError()
    {
        // Arrange
        var runtime = new FakeCopilotRuntime(_ => [new ScriptedTurn([CopilotEvents.Error("model overloaded")])]);
        var agent = MakeAgent(runtime);

        // Act
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => Collect(agent, "q"));

        // Assert
        Assert.Contains("model overloaded", failure.Message, StringComparison.Ordinal);
        Assert.Equal(1, Assert.Single(runtime.Channels).DisposeCount);
    }

    /// <summary>
    ///     Proves a session error that quotes a token the runtime's sign-in knows, or one shaped like a
    ///     GitHub token, fails the run with both redacted and no cause attached.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_SessionErrorQuotingAToken_IsRedacted()
    {
        // Arrange: a sign-in that knows a token of no GitHub shape, and an error quoting it and a gho_ token
        const string secret = "s3cr3t-agent-xyz";
        const string shaped = "gho_AgentSecret123";
        var secrets = new CopilotSignInSecrets();
        secrets.Add(secret);
        var plan = new CopilotSignInPlan { Secrets = secrets };
        var runtime = new FakeCopilotRuntime(_ =>
            [new ScriptedTurn([CopilotEvents.Error($"refused {secret} and {shaped}")])]);
        var agent = CopilotAgentFactory.CreateAgent(
            [AIFunctionFactory.Create(() => "ok", "doc_read")],
            instructions: null,
            onPermissionRequest: null,
            "test-agent",
            model: null,
            workingDirectory: null,
            runtime.Opener,
            runtime.Resumer,
            signIn: plan);

        // Act
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => Collect(agent, "q"));

        // Assert
        Assert.Equal("Session error: refused <redacted> and gho_<redacted>", failure.Message);
        Assert.DoesNotContain(secret, failure.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(shaped, failure.ToString(), StringComparison.Ordinal);
        Assert.Null(failure.InnerException);
    }

    /// <summary>
    ///     Proves a turn the runtime or the SDK fails — with no session error event before it, so the
    ///     failure reaches the run only through the send — is relayed redacted: a new
    ///     <see cref="InvalidOperationException"/> whose message is redacted, whose cause is the
    ///     redacted copy, and whose chain carries no secret.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_RunStreaming_TurnFailureQuotingAToken_IsRelayedRedacted()
    {
        // Arrange: the SDK's session-error shape, over a cause that quotes the secret too
        const string secret = "s3cr3t-turn-xyz";
        const string shaped = "gho_AgentTurnSecret123";
        var cause = new InvalidOperationException(
            $"Session error: refused {secret} {shaped}",
            new IOException($"pipe {secret}"));
        var runtime = new FakeCopilotRuntime(_ => [new ScriptedTurn([], Failure: cause)]);
        var agent = MakeAgent(runtime, signIn: CopilotSignInTests.PlanKnowing(secret));

        // Act
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => Collect(agent, "q"));

        // Assert
        Assert.NotSame(cause, failure);
        Assert.Equal("Session error: refused <redacted> gho_<redacted>", failure.Message);
        Assert.IsType<CopilotRedactedException>(failure.InnerException);
        SecretAssert.NoSecret(failure, secret, shaped);
        Assert.Equal(1, Assert.Single(runtime.Channels).DisposeCount);
    }

    /// <summary>
    ///     Proves a failure creating or resuming a run's runtime session — a lost connection quoting
    ///     the runtime's standard error, or an RPC error of a type outside the base class library — is
    ///     relayed redacted: a new exception of the same kind, or an
    ///     <see cref="InvalidOperationException"/> for the RPC error, whose chain carries no secret.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_OpenFailureQuotingAToken_IsRelayedRedacted()
    {
        // Arrange: an opener and a resumer that fail as the SDK does, quoting both values
        const string secret = "s3cr3t-open-xyz";
        const string shaped = "gho_AgentOpenSecret123";
        var lost = new IOException($"CLI process exited unexpectedly.\nstderr: {secret} {shaped}");
        var refused = new CopilotSignInTests.RpcErrorException($"resume refused for {secret}", new { token = secret });
        var agent = CopilotAgentFactory.CreateAgent(
            [AIFunctionFactory.Create(() => "ok", "doc_read")],
            instructions: null,
            onPermissionRequest: null,
            "test-agent",
            model: null,
            workingDirectory: null,
            (_, _) => Task.FromException<ICopilotTurnChannel>(lost),
            (_, _, _) => Task.FromException<ICopilotTurnChannel>(refused),
            signIn: CopilotSignInTests.PlanKnowing(secret));
        var created = await agent.CreateSessionAsync(TestContext.Current.CancellationToken);
        var resumed = (CopilotAgentSession)await agent.CreateSessionAsync(TestContext.Current.CancellationToken);
        resumed.SessionId = "session-9";

        // Act
        var createFailure = await Assert.ThrowsAsync<IOException>(
            () => agent.RunAsync("q", created, cancellationToken: TestContext.Current.CancellationToken));
        var resumeFailure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => agent.RunAsync("q", resumed, cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.NotSame(lost, createFailure);
        Assert.Equal("CLI process exited unexpectedly.\nstderr: <redacted> gho_<redacted>", createFailure.Message);
        SecretAssert.NoSecret(createFailure, secret, shaped);
        var copy = Assert.IsType<CopilotRedactedException>(resumeFailure.InnerException);
        Assert.Equal(typeof(CopilotSignInTests.RpcErrorException).FullName, copy.OriginalTypeName);
        Assert.Equal("resume refused for <redacted>", resumeFailure.Message);
        SecretAssert.NoSecret(resumeFailure, secret, shaped);
    }

    /// <summary>
    ///     Proves the non-streaming run returns exactly what the stream carried, gathered into one
    ///     response.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_ReturnsTheStreamedContentAsOneResponse()
    {
        // Arrange
        var runtime = new FakeCopilotRuntime(_ =>
        [
            new ScriptedTurn(
            [
                CopilotEvents.ToolStart("call-1", "doc_read"),
                CopilotEvents.ToolComplete("call-1", "contents"),
                CopilotEvents.Delta("The notes ", "m1"),
                CopilotEvents.Delta("say hello.", "m1"),
                CopilotEvents.Assistant("The notes say hello.", messageId: "m1"),
            ]),
        ]);
        var agent = MakeAgent(runtime);

        // Act
        var response = await agent.RunAsync("q", cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("The notes say hello.", response.Text);
        Assert.Contains(response.Messages.SelectMany(message => message.Contents), content => content is FunctionCallContent);
    }

    /// <summary>
    ///     Proves inline data in the input is sent as an in-memory blob attachment carrying the data,
    ///     its media type and a name, beside the text prompt.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_DataContent_IsSentAsABlobAttachment()
    {
        // Arrange: a message carrying text and an unnamed image
        var runtime = new FakeCopilotRuntime(_ => [Answered("a square")]);
        var agent = MakeAgent(runtime);
        byte[] image = [0x89, 0x50, 0x4E, 0x47];
        var input = new ChatMessage(ChatRole.User, [new TextContent("describe this"), new DataContent(image, "image/png")]);

        // Act
        await agent.RunAsync(input, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var sent = Assert.Single(runtime.Channels[0].Messages);
        Assert.Equal("describe this", sent.Prompt);
        var blob = Assert.IsType<AttachmentBlob>(Assert.Single(sent.Attachments!));
        Assert.Equal(Convert.ToBase64String(image), blob.Data);
        Assert.Equal("image/png", blob.MimeType);
        Assert.Equal("attachment-1.png", blob.DisplayName);
    }

    /// <summary>
    ///     Proves the prompt is the text of every input message joined with a newline, and that a run
    ///     with no inline data sends no attachments.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_PromptJoinsTheInputMessagesText()
    {
        // Arrange
        var runtime = new FakeCopilotRuntime(_ => [Answered("ok")]);
        var agent = MakeAgent(runtime);
        ChatMessage[] input = [new(ChatRole.User, "first line"), new(ChatRole.User, "second line")];

        // Act
        await agent.RunAsync(input, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var sent = Assert.Single(runtime.Channels[0].Messages);
        Assert.Equal("first line\nsecond line", sent.Prompt);
        Assert.Null(sent.Attachments);
    }

    /// <summary>
    ///     Proves runs on one conversation are serialized: a second run waits for the first instead of
    ///     opening a second runtime session alongside it, and then resumes the first run's session.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_ConcurrentRunsOnOneSession_AreSerialized()
    {
        // Arrange: a first turn held open until the test releases it
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new FakeCopilotRuntime(index => index == 0
            ? [new ScriptedTurn([], During: async _ => { started.SetResult(); await release.Task; })]
            : [Answered("second")]);
        var agent = MakeAgent(runtime);
        var session = await agent.CreateSessionAsync(TestContext.Current.CancellationToken);

        // Act: start a second run while the first is still in its turn
        var first = agent.RunAsync("first", session, cancellationToken: TestContext.Current.CancellationToken);
        await started.Task;
        var second = agent.RunAsync("second", session, cancellationToken: TestContext.Current.CancellationToken);
        var channelsWhileFirstRan = runtime.Channels.Count;
        release.SetResult();
        await Task.WhenAll(first, second);

        // Assert: the second run opened nothing while the first held the conversation, then
        // resumed the session the first created
        Assert.Equal(1, channelsWhileFirstRan);
        Assert.Single(runtime.Configs);
        Assert.Equal("session-1", Assert.Single(runtime.Resumes).SessionId);
    }

    /// <summary>
    ///     Proves a serialized conversation round-trips its runtime session identity and its state
    ///     bag, and that an agent given it resumes the same runtime session.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_SerializeSession_RoundTripsTheSessionIdAndStateBag()
    {
        // Arrange: a conversation that has run once and carries state of its own
        var runtime = new FakeCopilotRuntime(_ => [Answered("ok")]);
        var agent = MakeAgent(runtime);
        var session = await agent.CreateSessionAsync(TestContext.Current.CancellationToken);
        await agent.RunAsync("first", session, cancellationToken: TestContext.Current.CancellationToken);
        session.StateBag.SetValue("note", "kept");

        // Act: serialize, then restore on a second agent over the same runtime
        var serialized = await agent.SerializeSessionAsync(session, cancellationToken: TestContext.Current.CancellationToken);
        var other = MakeAgent(runtime);
        var restored = await other.DeserializeSessionAsync(serialized, cancellationToken: TestContext.Current.CancellationToken);
        await other.RunAsync("second", restored, cancellationToken: TestContext.Current.CancellationToken);

        // Assert: the shape, the restored identity and state, and a resumption of the same session
        Assert.Equal("session-1", serialized.GetProperty("sessionId").GetString());
        Assert.Equal(JsonValueKind.Object, serialized.GetProperty("stateBag").ValueKind);
        Assert.Equal("session-1", Assert.IsType<CopilotAgentSession>(restored).SessionId);
        Assert.Equal("kept", restored.StateBag.GetValue<string>("note"));
        Assert.Equal("session-1", Assert.Single(runtime.Resumes).SessionId);
    }

    /// <summary>
    ///     Proves a serialized form that is not a JSON object is refused.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_DeserializeSession_NonObject_Throws()
    {
        // Arrange
        var agent = MakeAgent(new FakeCopilotRuntime());
        var array = JsonDocument.Parse("[]").RootElement.Clone();

        // Act / Assert
        await Assert.ThrowsAsync<ArgumentException>(
            async () => await agent.DeserializeSessionAsync(array, cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>
    ///     Proves a serialized form whose state bag is present but not an object is refused, rather
    ///     than restored with its state silently discarded, while a <c>null</c> state bag is still
    ///     accepted as an empty one.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_DeserializeSession_NonObjectStateBag_Throws()
    {
        // Arrange
        var agent = MakeAgent(new FakeCopilotRuntime());
        var corrupted = JsonDocument.Parse("""{ "sessionId": "session-1", "stateBag": "invalid" }""").RootElement.Clone();
        var nullBag = JsonDocument.Parse("""{ "sessionId": "session-1", "stateBag": null }""").RootElement.Clone();

        // Act / Assert: the malformed bag is refused, the null bag is restored
        await Assert.ThrowsAsync<ArgumentException>(
            async () => await agent.DeserializeSessionAsync(corrupted, cancellationToken: TestContext.Current.CancellationToken));
        var restored = await agent.DeserializeSessionAsync(nullBag, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("session-1", Assert.IsType<CopilotAgentSession>(restored).SessionId);
    }

    /// <summary>
    ///     Proves serializing a conversation does not wait for a run in progress on it, and carries
    ///     the identifier the run recorded when it opened its runtime session.
    /// </summary>
    /// <remarks>
    ///     The run holds the conversation's gate for its whole streamed enumeration, so a
    ///     serialization that waited on it would deadlock a host serializing from inside its own
    ///     streaming loop.
    /// </remarks>
    [Fact]
    public async Task CopilotAgent_SerializeSession_DuringARun_ReturnsWithoutWaitingForTheRun()
    {
        // Arrange: a first turn held open until the test releases it
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runtime = new FakeCopilotRuntime(_ =>
            [new ScriptedTurn([], During: async _ => { started.SetResult(); await release.Task; })]);
        var agent = MakeAgent(runtime);
        var session = await agent.CreateSessionAsync(TestContext.Current.CancellationToken);
        var run = agent.RunAsync("first", session, cancellationToken: TestContext.Current.CancellationToken);
        await started.Task;

        // Act: serialize while the run still holds the conversation
        var serializing = agent
            .SerializeSessionAsync(session, cancellationToken: TestContext.Current.CancellationToken)
            .AsTask();
        var completedWhileRunning = serializing.IsCompleted;
        release.SetResult();
        await run;

        // Assert: it did not wait, and it carries the identifier recorded when the session was opened
        Assert.True(completedWhileRunning);
        Assert.Equal("session-1", (await serializing).GetProperty("sessionId").GetString());
    }

    /// <summary>
    ///     Proves a session another kind of agent created cannot be serialized by this one.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_SerializeSession_ForeignSession_Throws()
    {
        // Arrange
        var agent = MakeAgent(new FakeCopilotRuntime());

        // Act / Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await agent.SerializeSessionAsync(new ForeignSession(), cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>
    ///     Proves a run on a session another kind of agent created is refused before the runtime is
    ///     touched.
    /// </summary>
    [Fact]
    public async Task CopilotAgent_Run_ForeignSession_Throws()
    {
        // Arrange
        var runtime = new FakeCopilotRuntime();
        var agent = MakeAgent(runtime);

        // Act / Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => agent.RunAsync("q", new ForeignSession(), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(runtime.Configs);
    }

    /// <summary>
    ///     Proves an agent the host names nothing reports the default name and description, and one
    ///     the host names reports that name.
    /// </summary>
    [Fact]
    public void CopilotAgent_Name_DefaultsWhenNoneSupplied()
    {
        // Arrange / Act
        var unnamed = MakeAgent(new FakeCopilotRuntime(), name: null);
        var named = MakeAgent(new FakeCopilotRuntime(), name: "document-assistant");

        // Assert
        Assert.Equal("GitHub Copilot Agent", unnamed.Name);
        Assert.Equal("An AI agent powered by GitHub Copilot", unnamed.Description);
        Assert.Equal("document-assistant", named.Name);
    }

    /// <summary>
    ///     Builds an agent over a scripted runtime, confined to one tool by default.
    /// </summary>
    /// <param name="runtime">The scripted runtime.</param>
    /// <param name="name">The agent's name.</param>
    /// <param name="signIn">The runtime's sign-in, whose tokens a failure is redacted of, or <see langword="null"/>.</param>
    /// <param name="tools">The tools the agent may call, or <see langword="null"/> for one.</param>
    /// <param name="abortTimeout">The abort bound, or <see langword="null"/> for the default.</param>
    /// <param name="logger">Where a failed abort is logged, or <see langword="null"/>.</param>
    /// <returns>The agent.</returns>
    private static CopilotAgent MakeAgent(
        FakeCopilotRuntime runtime,
        string? name = "test-agent",
        CopilotSignInPlan? signIn = null,
        IList<AIFunction>? tools = null,
        TimeSpan? abortTimeout = null,
        ILogger? logger = null) =>
        CopilotAgentFactory.CreateAgent(
            tools ?? [AIFunctionFactory.Create(() => "ok", "doc_read")],
            instructions: null,
            onPermissionRequest: null,
            name,
            model: null,
            workingDirectory: null,
            runtime.Opener,
            runtime.Resumer,
            signIn: signIn,
            logger: logger,
            abortTimeout: abortTimeout);

    /// <summary>
    ///     Builds a scripted turn that signals when it is running and then runs until it is canceled.
    /// </summary>
    /// <param name="started">Completed once the turn is running.</param>
    /// <param name="events">The events dispatched before it waits.</param>
    /// <returns>The scripted turn.</returns>
    private static ScriptedTurn RunningUntilCanceled(TaskCompletionSource started, params SessionEvent[] events) =>
        RunningUntilCanceled(started, onAbort: null, events);

    /// <summary>
    ///     Builds a scripted turn that signals when it is running and then runs until it is canceled.
    /// </summary>
    /// <param name="started">Completed once the turn is running.</param>
    /// <param name="onAbort">What the runtime does when asked to abort the turn, or <see langword="null"/> for the usual idle.</param>
    /// <param name="events">The events dispatched before it waits.</param>
    /// <returns>The scripted turn.</returns>
    private static ScriptedTurn RunningUntilCanceled(
        TaskCompletionSource started,
        Func<CancellationToken, Task>? onAbort,
        params SessionEvent[] events) =>
        new(
            events,
            During: async token =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            },
            OnAbort: onAbort);

    /// <summary>
    ///     Builds a scripted turn whose only event is a complete assistant message.
    /// </summary>
    /// <param name="text">The answer.</param>
    /// <returns>The scripted turn.</returns>
    private static ScriptedTurn Answered(string text)
    {
        var message = CopilotEvents.Assistant(text);
        return new ScriptedTurn([message], message);
    }

    /// <summary>
    ///     Runs the agent streaming and collects every update.
    /// </summary>
    /// <param name="agent">The agent.</param>
    /// <param name="prompt">The prompt.</param>
    /// <returns>The updates, in order.</returns>
    private static async Task<List<AgentResponseUpdate>> Collect(AIAgent agent, string prompt)
    {
        var updates = new List<AgentResponseUpdate>();
        await foreach (var update in agent.RunStreamingAsync(prompt, cancellationToken: TestContext.Current.CancellationToken))
        {
            updates.Add(update);
        }

        return updates;
    }

    /// <summary>
    ///     Attributes an event to a sub-agent.
    /// </summary>
    /// <param name="sessionEvent">The event.</param>
    /// <param name="agentId">The sub-agent instance.</param>
    /// <returns>The same event, attributed.</returns>
    private static SessionEvent WithAgent(SessionEvent sessionEvent, string agentId)
    {
        sessionEvent.AgentId = agentId;
        return sessionEvent;
    }

    /// <summary>
    ///     A session some other kind of agent would have created.
    /// </summary>
    private sealed class ForeignSession : AgentSession
    {
    }
}
