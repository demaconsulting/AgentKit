using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Agents.ChatClient.Tests;

/// <summary>
///     Unit tests for <see cref="PromptSizeRecordingChatClient"/>: the prompt size it keeps for each
///     individual request, what it does beneath a tool-calling loop, and what it does with an answer
///     that reports nothing.
/// </summary>
/// <remarks>
///     The class is internal, and is reached here because the package makes its internals visible to
///     this test project. It is nonetheless exercised as its callers use it — as a chat client,
///     through <see cref="IChatClient"/> — rather than by reaching past that interface.
/// </remarks>
public class PromptSizeRecordingChatClientTests
{
    /// <summary>
    ///     Proves each request is recorded separately and the most recent one stands, which is what
    ///     makes the figure the size of one prompt rather than a running total.
    /// </summary>
    [Fact]
    public async Task PromptSizeRecordingChatClient_GetResponse_SeveralRequests_KeepsTheMostRecentPrompt()
    {
        // Arrange: a provider reporting a different prompt size for each of two requests
        var provider = new RecordingChatClient()
            .Queue("first", inputTokens: 100)
            .Queue("second", inputTokens: 150);
        using var recorder = new PromptSizeRecordingChatClient(provider);

        // Act: make both requests, reading the recorded figure after each
        await recorder.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "one")], cancellationToken: TestContext.Current.CancellationToken);
        var afterFirst = recorder.LastPromptTokens;
        await recorder.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "two")], cancellationToken: TestContext.Current.CancellationToken);
        var afterSecond = recorder.LastPromptTokens;

        // Assert: each reading is that request's own prompt, and the second replaced the first
        // rather than being added to it
        Assert.Equal(100, afterFirst);
        Assert.Equal(150, afterSecond);
    }

    /// <summary>
    ///     Proves the fact this class exists for: beneath a tool-calling loop it keeps the last
    ///     request's prompt, while the response the loop hands back reports the sum of every request
    ///     it made.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Both figures are asserted in the one test, because the point is the difference between
    ///     them. The summed figure is not an incidental detail: it is what a session reading
    ///     <see cref="ChatResponse.Usage"/> would take as occupancy, and it is larger than the
    ///     conversation ever was — which is why a tool-using agent reading it concluded its window
    ///     was full on its first turn.
    ///     </para>
    ///     <para>
    ///     The scripted sizes are deliberately unequal and neither is a factor of their sum, so no
    ///     reading can be mistaken for another by coincidence.
    ///     </para>
    /// </remarks>
    [Fact]
    public async Task PromptSizeRecordingChatClient_GetResponse_BeneathToolInvocation_KeepsTheLastPromptWhileTheTurnReportsTheSum()
    {
        // Arrange: a provider that calls a tool and then answers, the recorder beneath the
        // tool-invoking layer, and a tool for that layer to run
        var provider = new RecordingChatClient()
            .Queue(
                RecordingChatClient.Answer(
                    [new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", "probe", null)])],
                    inputTokens: 100))
            .Queue("done", inputTokens: 150);
        using var recorder = new PromptSizeRecordingChatClient(provider);
        using var pipeline = new FunctionInvokingChatClient(recorder);
        var options = new ChatOptions { Tools = [AIFunctionFactory.Create(() => "42", "probe")] };

        // Act: take one turn, which the tool call makes into two requests
        var response = await pipeline.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "look it up")],
            options,
            TestContext.Current.CancellationToken);

        // Assert: two requests really were made; the response reports their sum, which is more than
        // the conversation ever occupied; and the recorded figure is the last request's own prompt
        Assert.Equal(2, provider.Requests.Count);
        Assert.Equal(250, response.Usage?.InputTokenCount);
        Assert.Equal(150, recorder.LastPromptTokens);
    }

    /// <summary>
    ///     Proves nothing is reported before a request has been made, which is what lets a session
    ///     tell "has not spoken yet" from "occupies nothing".
    /// </summary>
    [Fact]
    public void PromptSizeRecordingChatClient_LastPromptTokens_BeforeAnyRequest_IsNull()
    {
        // Arrange: a recorder that has answered nothing
        using var recorder = new PromptSizeRecordingChatClient(new RecordingChatClient());

        // Act / Assert: there is no figure to report, rather than a figure of zero
        Assert.Null(recorder.LastPromptTokens);
    }

    /// <summary>
    ///     Proves a request whose answer reports no usage clears the previous reading: occupancy is the
    ///     last request's prompt, and an earlier request's smaller figure never stands in for it.
    /// </summary>
    [Fact]
    public async Task PromptSizeRecordingChatClient_GetResponse_RequestReportingNoUsage_ClearsThePreviousReading()
    {
        // Arrange: a provider reporting a prompt size once and then reporting none
        var provider = new RecordingChatClient()
            .Queue("first", inputTokens: 100)
            .Queue(RecordingChatClient.AnswerWithoutUsage("second"));
        using var recorder = new PromptSizeRecordingChatClient(provider);

        // Act: make both requests
        await recorder.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "one")], cancellationToken: TestContext.Current.CancellationToken);
        await recorder.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "two")], cancellationToken: TestContext.Current.CancellationToken);

        // Assert: the last request reported nothing, so nothing is recorded; the turn's input usage
        // is incomplete rather than the first request's figure
        Assert.Null(recorder.LastPromptTokens);
        Assert.Null(recorder.TurnUsage.InputTokens);
    }

    /// <summary>
    ///     Proves a streamed request that reports no usage clears the previous request's reading too.
    /// </summary>
    [Fact]
    public async Task PromptSizeRecordingChatClient_GetStreamingResponse_RequestReportingNoUsage_ClearsThePreviousReading()
    {
        // Arrange: one streamed request that reports usage, then one that does not
        var provider = new RecordingChatClient()
            .Queue("first", inputTokens: 100)
            .Queue(RecordingChatClient.AnswerWithoutUsage("second"));
        using var recorder = new PromptSizeRecordingChatClient(provider);

        // Act: consume both streams
        var updates = new List<ChatResponseUpdate>();
        foreach (var text in new[] { "one", "two" })
        {
            await foreach (var update in recorder.GetStreamingResponseAsync(
                [new ChatMessage(ChatRole.User, text)],
                cancellationToken: TestContext.Current.CancellationToken))
            {
                updates.Add(update);
            }
        }

        // Assert: the second request's unknown prompt is not the first's, and both streams arrived
        Assert.Null(recorder.LastPromptTokens);
        Assert.Equal(2, updates.Count(update => update.Text.Length > 0));
    }

    /// <summary>
    ///     Proves a streamed answer is recorded from the usage it carries, and that every update
    ///     still reaches the caller.
    /// </summary>
    /// <remarks>
    ///     A streaming provider reports usage as one more update in the sequence rather than on a
    ///     response, so the figure has to be taken from the stream. Passing the updates through
    ///     unchanged is asserted alongside it, because a decorator that consumed what it read would
    ///     leave the caller with an answer missing its content.
    /// </remarks>
    [Fact]
    public async Task PromptSizeRecordingChatClient_GetStreamingResponse_RecordsTheStreamedUsageAndPassesUpdatesThrough()
    {
        // Arrange: a provider answering as a stream, reporting its prompt size within it
        var provider = new RecordingChatClient().Queue("streamed", inputTokens: 175);
        using var recorder = new PromptSizeRecordingChatClient(provider);

        // Act: consume the whole stream
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in recorder.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "hello")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            updates.Add(update);
        }

        // Assert: the streamed usage was recorded, and the answer reached the caller intact
        Assert.Equal(175, recorder.LastPromptTokens);
        Assert.Contains(updates, update => update.Text == "streamed");
    }

    /// <summary>
    ///     Proves the recorder keeps the model, finish reason and version of the last raw response,
    ///     and forgets them with the prompt size.
    /// </summary>
    [Fact]
    public async Task PromptSizeRecordingChatClient_GetResponse_KeepsTheLastRawResponseFactsAndForgetClearsThem()
    {
        // Arrange: a response naming a model, a finish reason and a stamped version
        var response = RecordingChatClient.Answer("answer", inputTokens: 5);
        response.ModelId = "served-model";
        response.FinishReason = ChatFinishReason.Length;
        response.AdditionalProperties = new AdditionalPropertiesDictionary
        {
            [DemaConsulting.AgentKit.Core.ProviderCallMetadata.ModelVersionKey] = "sha256:feed",
        };
        using var recorder = new PromptSizeRecordingChatClient(new RecordingChatClient().Queue(response));

        // Act
        await recorder.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "one")], cancellationToken: TestContext.Current.CancellationToken);

        // Assert: recorded
        Assert.Equal("served-model", recorder.LastModelId);
        Assert.Equal(ChatFinishReason.Length, recorder.LastFinishReason);
        Assert.Equal("sha256:feed", recorder.LastModelVersion);

        // Forgotten
        recorder.Forget();
        Assert.Null(recorder.LastPromptTokens);
        Assert.Null(recorder.LastModelId);
        Assert.Null(recorder.LastFinishReason);
        Assert.Null(recorder.LastModelVersion);
    }

    /// <summary>
    ///     Proves a later response that names nothing replaces what an earlier one named, so the facts
    ///     describe one request and never a mixture of two.
    /// </summary>
    [Fact]
    public async Task PromptSizeRecordingChatClient_GetResponse_LaterResponseNamingNothing_ReplacesTheEarlierFacts()
    {
        // Arrange: the first response names a model; the second names nothing
        var first = RecordingChatClient.Answer("a", inputTokens: 5);
        first.ModelId = "first-model";
        first.FinishReason = ChatFinishReason.ToolCalls;
        using var recorder = new PromptSizeRecordingChatClient(
            new RecordingChatClient().Queue(first).Queue(RecordingChatClient.Answer("b", inputTokens: 6)));

        // Act
        await recorder.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "one")], cancellationToken: TestContext.Current.CancellationToken);
        await recorder.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "two")], cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(recorder.LastModelId);
        Assert.Null(recorder.LastFinishReason);
    }

    /// <summary>
    ///     Proves the streaming path records occupancy only: model and finish-reason facts are a
    ///     non-streaming concern and are left unrecorded.
    /// </summary>
    [Fact]
    public async Task PromptSizeRecordingChatClient_GetStreamingResponse_RecordsOccupancyOnly()
    {
        // Arrange: a streamed answer whose update names the model and the finish reason
        var inner = new StreamingChatClient(
            new ChatResponseUpdate(ChatRole.Assistant, "hi") { ModelId = "streamed-model", FinishReason = ChatFinishReason.Stop });
        using var recorder = new PromptSizeRecordingChatClient(inner);

        // Act
        await foreach (var unused in recorder.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "one")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            Assert.NotNull(unused);
        }

        // Assert
        Assert.Null(recorder.LastModelId);
        Assert.Null(recorder.LastFinishReason);
    }

    /// <summary>
    ///     Proves a streamed request clears every last-request fact when it starts, so it never reports
    ///     the model, finish reason, revision or catalog observation of an earlier response.
    /// </summary>
    [Fact]
    public async Task PromptSizeRecordingChatClient_GetStreamingResponse_AfterAResponse_ClearsEveryEarlierIdentityFact()
    {
        // Arrange: a response carrying every fact, then a stream that carries none
        var observation = new DemaConsulting.AgentKit.Core.ProviderCatalogObservation("m:latest", "sha256:feed", DateTimeOffset.UnixEpoch, false);
        var response = RecordingChatClient.Answer("a", inputTokens: 5);
        response.ModelId = "earlier-model";
        response.FinishReason = ChatFinishReason.Length;
        response.AdditionalProperties = new AdditionalPropertiesDictionary
        {
            [DemaConsulting.AgentKit.Core.ProviderCallMetadata.ModelVersionKey] = "sha256:beef",
            [DemaConsulting.AgentKit.Core.ProviderCallMetadata.CatalogObservationKey] = observation,
        };
        using var recorder = new PromptSizeRecordingChatClient(new SwitchingChatClient(
            new RecordingChatClient().Queue(response),
            new StreamingChatClient(new ChatResponseUpdate(ChatRole.Assistant, "hi"))));

        await recorder.GetResponseAsync([new ChatMessage(ChatRole.User, "one")], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("earlier-model", recorder.LastModelId);

        // Act
        await foreach (var unused in recorder.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "two")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            Assert.NotNull(unused);
        }

        // Assert
        Assert.Null(recorder.LastPromptTokens);
        Assert.Null(recorder.LastModelId);
        Assert.Null(recorder.LastFinishReason);
        Assert.Null(recorder.LastModelVersion);
        Assert.Null(recorder.LastCatalogObservation);
    }

    /// <summary>
    ///     Proves a catalog observation a decorator stamped is captured from the last response, and a
    ///     later response without one clears it.
    /// </summary>
    [Fact]
    public async Task PromptSizeRecordingChatClient_GetResponse_CapturesTheCatalogObservationOfTheLastResponse()
    {
        // Arrange: the first response carries an observation, the second none
        var observation = new DemaConsulting.AgentKit.Core.ProviderCatalogObservation("m:latest", "sha256:feed", DateTimeOffset.UnixEpoch, false);
        var first = RecordingChatClient.Answer("a", inputTokens: 5);
        first.AdditionalProperties = new AdditionalPropertiesDictionary
        {
            [DemaConsulting.AgentKit.Core.ProviderCallMetadata.CatalogObservationKey] = observation,
        };
        using var recorder = new PromptSizeRecordingChatClient(
            new RecordingChatClient().Queue(first).Queue(RecordingChatClient.Answer("b", inputTokens: 6)));

        // Act and assert
        await recorder.GetResponseAsync([new ChatMessage(ChatRole.User, "one")], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(observation, recorder.LastCatalogObservation);
        await recorder.GetResponseAsync([new ChatMessage(ChatRole.User, "two")], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Null(recorder.LastCatalogObservation);
    }

    /// <summary>
    ///     Proves the turn's usage is summed only over counters every request reported: a request that
    ///     omitted one makes that figure unknown rather than a partial subtotal, and a reset forgets the sums.
    /// </summary>
    [Fact]
    public async Task PromptSizeRecordingChatClient_TurnUsage_IsNullWhenAnyRequestOmittedTheCounter()
    {
        // Arrange: both requests report input tokens, only the first reports output tokens
        var first = RecordingChatClient.Answer("a", inputTokens: 5);
        first.Usage!.OutputTokenCount = 2;
        using var recorder = new PromptSizeRecordingChatClient(
            new RecordingChatClient().Queue(first).Queue(RecordingChatClient.Answer("b", inputTokens: 6)));

        // Act and assert: nothing yet
        Assert.False(recorder.TurnUsage.IsReported);
        await recorder.GetResponseAsync([new ChatMessage(ChatRole.User, "one")], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(new DemaConsulting.AgentKit.Core.ProviderTokenUsage(5, 2), recorder.TurnUsage);
        await recorder.GetResponseAsync([new ChatMessage(ChatRole.User, "two")], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(new DemaConsulting.AgentKit.Core.ProviderTokenUsage(11, null), recorder.TurnUsage);

        // Forgotten with the rest
        recorder.Forget();
        Assert.False(recorder.TurnUsage.IsReported);
    }

    /// <summary>
    ///     A chat client that answers a response request from one client and a streaming request from another.
    /// </summary>
    /// <param name="responder">The client that answers a response request.</param>
    /// <param name="streamer">The client that answers a streaming request.</param>
    private sealed class SwitchingChatClient(IChatClient responder, IChatClient streamer) : IChatClient
    {
        /// <inheritdoc/>
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            responder.GetResponseAsync(messages, options, cancellationToken);

        /// <inheritdoc/>
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            streamer.GetStreamingResponseAsync(messages, options, cancellationToken);

        /// <inheritdoc/>
        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        /// <inheritdoc/>
        public void Dispose()
        {
            responder.Dispose();
            streamer.Dispose();
        }
    }

    /// <summary>
    ///     A chat client that streams the updates it was given.
    /// </summary>
    /// <param name="updates">The updates to stream.</param>
    private sealed class StreamingChatClient(params ChatResponseUpdate[] updates) : IChatClient
    {
        /// <inheritdoc/>
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc/>
        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask.ConfigureAwait(false);
            foreach (var update in updates)
            {
                yield return update;
            }
        }

        /// <inheritdoc/>
        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        /// <inheritdoc/>
        public void Dispose()
        {
            // Nothing is held.
        }
    }
}
