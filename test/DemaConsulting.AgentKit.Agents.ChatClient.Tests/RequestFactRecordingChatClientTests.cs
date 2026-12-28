using DemaConsulting.AgentKit.Core;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Agents.ChatClient.Tests;

/// <summary>
///     Unit tests for <see cref="RequestFactRecordingChatClient"/> and the <see cref="TurnCapture"/> it
///     fills: what it records for each request, how the capture finds its way to it through the
///     tool-invoking layer, and that nothing it records can outlive the call it describes.
/// </summary>
/// <remarks>
///     The classes are internal, and are reached here because the package makes its internals visible to
///     this test project. The recorder is nonetheless exercised as its callers use it - as a chat client,
///     through <see cref="IChatClient"/>, beneath the real <see cref="FunctionInvokingChatClient"/> where
///     the tool path matters.
/// </remarks>
public class RequestFactRecordingChatClientTests
{
    /// <summary>
    ///     The catalog observation the fully reported answers carry.
    /// </summary>
    private static readonly ProviderCatalogObservation Observation =
        new("m:latest", "sha256:abc123", DateTimeOffset.UnixEpoch, FromCache: false);

    /// <summary>
    ///     Proves one request yields one record holding exactly what its response reported - usage,
    ///     model, finish reason and both stamped facts - and that the response passes through unchanged.
    /// </summary>
    [Fact]
    public async Task RequestFactRecordingChatClient_GetResponse_RecordsExactlyWhatTheResponseReported()
    {
        // Arrange: a response reporting every fact, and a capture in the request's options
        var provider = new RecordingChatClient().Queue(FullyReported("answer"));
        using var recorder = new RequestFactRecordingChatClient(provider);
        var capture = new TurnCapture();

        // Act
        var response = await recorder.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "go")], OptionsCarrying(capture), TestContext.Current.CancellationToken);

        // Assert: one record with each fact as reported, and the answer untouched
        Assert.Equal("answer", response.Text);
        Assert.Equal(
            new RequestFacts(100, 30, "served", ChatFinishReason.Stop, "rev-1", Observation),
            Assert.Single(capture.Requests));
    }

    /// <summary>
    ///     Proves a request whose options carry no capture records nothing and is forwarded with the very
    ///     options it arrived with.
    /// </summary>
    [Fact]
    public async Task RequestFactRecordingChatClient_GetResponse_WithoutACapture_RecordsNothingAndPassesThrough()
    {
        // Arrange: options with no capture, then no options at all
        var provider = new RecordingChatClient().Queue(FullyReported("one")).Queue(FullyReported("two"));
        using var recorder = new RequestFactRecordingChatClient(provider);
        var options = new ChatOptions
        {
            Temperature = 0.5f,
            AdditionalProperties = new AdditionalPropertiesDictionary { ["other"] = 1 },
        };

        // Act
        await recorder.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "go")], options, TestContext.Current.CancellationToken);
        await recorder.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "go")], cancellationToken: TestContext.Current.CancellationToken);

        // Assert: the provider was handed the same options instance, then none
        Assert.Same(options, provider.Requests[0].Options);
        Assert.Null(provider.Requests[1].Options);
    }

    /// <summary>
    ///     Proves the capture never travels beneath the recorder: the options the provider receives lack its
    ///     key and keep everything else, while the caller's own options still carry it.
    /// </summary>
    [Fact]
    public async Task RequestFactRecordingChatClient_GetResponse_WithACapture_ForwardsTheOptionsWithoutItsKey()
    {
        // Arrange: options carrying the capture next to a setting and another additional property
        var provider = new RecordingChatClient().Queue(FullyReported("one")).Queue(FullyReported("two"));
        using var recorder = new RequestFactRecordingChatClient(provider);
        var capture = new TurnCapture();
        var shared = new ChatOptions
        {
            Temperature = 0.25f,
            AdditionalProperties = new AdditionalPropertiesDictionary { [TurnCapture.Key] = capture, ["strict"] = true },
        };
        var captureOnly = OptionsCarrying(capture);

        // Act
        await recorder.GetResponseAsync([new ChatMessage(ChatRole.User, "go")], shared, TestContext.Current.CancellationToken);
        await recorder.GetResponseAsync([new ChatMessage(ChatRole.User, "go")], captureOnly, TestContext.Current.CancellationToken);

        // Assert: the key is gone beneath, the rest is forwarded, and an otherwise empty property set is
        // forwarded as none
        var forwarded = provider.Requests[0].Options!;
        Assert.Equal(0.25f, forwarded.Temperature);
        Assert.Equal(["strict"], forwarded.AdditionalProperties!.Keys);
        Assert.Null(provider.Requests[1].Options!.AdditionalProperties);

        // Assert: the caller's options are untouched, so a layer above that reuses them still carries it
        Assert.Same(capture, shared.AdditionalProperties[TurnCapture.Key]);
        Assert.Same(capture, captureOnly.AdditionalProperties![TurnCapture.Key]);
        Assert.Equal(2, capture.Requests.Count);
    }

    /// <summary>
    ///     Proves the capture survives the real function-invoking layer: each request of a tool-using turn
    ///     reaches the recorder carrying it, whatever copying that layer does to the options, so the capture
    ///     holds one record per request in order, while the response that layer returns reports their sum.
    /// </summary>
    [Fact]
    public async Task RequestFactRecordingChatClient_BeneathToolInvocation_CaptureSurvivesOptionCloning()
    {
        // Arrange: a provider that calls a tool and then answers, the recorder beneath the real
        // tool-invoking layer, and a capture in the options the layer is given
        var provider = new RecordingChatClient()
            .Queue(
                RecordingChatClient.Answer(
                    [new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", "probe", null)])],
                    inputTokens: 100))
            .Queue("done", inputTokens: 150);
        using var recorder = new RequestFactRecordingChatClient(provider);
        using var pipeline = new FunctionInvokingChatClient(recorder);
        var capture = new TurnCapture();
        var options = OptionsCarrying(capture);
        options.Tools = [AIFunctionFactory.Create(() => "42", "probe")];

        // Act: one turn, which the tool call makes into two requests
        var response = await pipeline.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "look it up")], options, TestContext.Current.CancellationToken);

        // Assert: both requests were recorded, in order, each with its own prompt; the response the layer
        // returns reports the sum, which is more than the conversation ever occupied
        Assert.Equal(2, provider.Requests.Count);
        Assert.Equal([100L, 150L], capture.Requests.Select(request => request.InputTokens));
        Assert.Equal(150, capture.LastRequest!.InputTokens);
        Assert.Equal(250, response.Usage?.InputTokenCount);

        // Assert: the key reached the provider on neither request, and the tool was still offered
        Assert.All(provider.Requests, request =>
        {
            Assert.Null(request.Options!.AdditionalProperties);
            Assert.NotNull(request.Options.Tools);
        });
    }

    /// <summary>
    ///     Proves a turn's usage is a total only when every request reported it: a counter any request
    ///     omitted is not reported, one every request reported is summed, and no request means none.
    /// </summary>
    [Fact]
    public async Task RequestFactRecordingChatClient_TurnUsage_IsReportedOnlyWhenEveryRequestReportedIt()
    {
        // Arrange: two requests, both reporting input tokens and only the first reporting output tokens
        var first = RecordingChatClient.Answer("one", 5);
        first.Usage!.OutputTokenCount = 2;
        var provider = new RecordingChatClient().Queue(first).Queue(RecordingChatClient.Answer("two", 9));
        using var recorder = new RequestFactRecordingChatClient(provider);
        var capture = new TurnCapture();

        // Assert: nothing is reported before a request has been made
        Assert.Equal(new ProviderTokenUsage(null, null), capture.Usage);

        // Act
        await recorder.GetResponseAsync([new ChatMessage(ChatRole.User, "a")], OptionsCarrying(capture), TestContext.Current.CancellationToken);
        await recorder.GetResponseAsync([new ChatMessage(ChatRole.User, "b")], OptionsCarrying(capture), TestContext.Current.CancellationToken);

        // Assert: input summed, output not reported rather than a subtotal
        Assert.Equal(new ProviderTokenUsage(14, null), capture.Usage);
    }

    /// <summary>
    ///     Proves a streamed request is recorded from its own stream: its usage, model and finish reason,
    ///     with every update passed through unchanged and in order.
    /// </summary>
    [Fact]
    public async Task RequestFactRecordingChatClient_GetStreamingResponse_RecordsTheStreamsOwnFactsAndPassesUpdatesThrough()
    {
        // Arrange: a streamed answer naming its model, finishing, and reporting usage in a last update
        var response = FullyReported("streamed");
        var provider = new RecordingChatClient().Queue(response);
        using var recorder = new RequestFactRecordingChatClient(provider);
        var capture = new TurnCapture();

        // Act
        var updates = await Collect(
            recorder.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "go")], OptionsCarrying(capture), TestContext.Current.CancellationToken));

        // Assert: every update came through, and the record holds what the stream reported - no stamped
        // revision or observation, which a stream does not carry
        Assert.Equal(2, updates.Count);
        Assert.Equal("streamed", updates[0].Text);
        Assert.Equal(
            new RequestFacts(100, 30, "served", ChatFinishReason.Stop, null, null),
            Assert.Single(capture.Requests));
        Assert.Null(Assert.Single(provider.Requests).Options!.AdditionalProperties);
    }

    /// <summary>
    ///     Proves a stream's usage is the sum of its usage contents, as the library's own aggregation of
    ///     updates counts it, and its model and finish reason are the last it named.
    /// </summary>
    [Fact]
    public async Task RequestFactRecordingChatClient_GetStreamingResponse_UsageContentsAreSummedAndLastNamesWin()
    {
        // Arrange: input tokens reported at the start, output tokens at the end, and two model names
        var provider = new StreamingClient(
        [
            new ChatResponseUpdate(ChatRole.Assistant, (IList<AIContent>)[new UsageContent(new UsageDetails { InputTokenCount = 40 })]) { ModelId = "first" },
            new ChatResponseUpdate(ChatRole.Assistant, "text") { ModelId = "second" },
            new ChatResponseUpdate(ChatRole.Assistant, (IList<AIContent>)[new UsageContent(new UsageDetails { OutputTokenCount = 7 })]) { FinishReason = ChatFinishReason.Length },
        ]);
        using var recorder = new RequestFactRecordingChatClient(provider);
        var capture = new TurnCapture();

        // Act
        await Collect(recorder.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "go")], OptionsCarrying(capture), TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            new RequestFacts(40, 7, "second", ChatFinishReason.Length, null, null),
            Assert.Single(capture.Requests));
    }

    /// <summary>
    ///     Proves a stream the consumer stops reading is still recorded, with what it had reported, so an
    ///     earlier request's record is never left standing as the last request.
    /// </summary>
    [Fact]
    public async Task RequestFactRecordingChatClient_GetStreamingResponse_AbandonedStream_IsStillRecorded()
    {
        // Arrange: a stream that reports usage first and then more text
        var provider = new StreamingClient(
        [
            new ChatResponseUpdate(ChatRole.Assistant, (IList<AIContent>)[new UsageContent(new UsageDetails { InputTokenCount = 40 })]),
            new ChatResponseUpdate(ChatRole.Assistant, "never read"),
        ]);
        using var recorder = new RequestFactRecordingChatClient(provider);
        var capture = new TurnCapture();

        // Act: read one update and stop, which disposes the stream
        await using (var enumerator = recorder
            .GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "go")], OptionsCarrying(capture), TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken))
        {
            Assert.True(await enumerator.MoveNextAsync());
        }

        // Assert
        Assert.Equal(40, Assert.Single(capture.Requests).InputTokens);
    }

    /// <summary>
    ///     Proves call N's facts contain only facts from call N, including when call N reports nothing:
    ///     through one recorder, a request that reports nothing, whether it follows a fully reported
    ///     response or a fully reported stream, records nothing for any fact, and so does a stream that
    ///     reports nothing; and on the tool path a final request that reports nothing is the last request
    ///     whatever an earlier one reported.
    /// </summary>
    [Fact]
    public async Task RequestFactRecordingChatClient_Record_CallNFactsAreOnlyCallNFacts_IncludingWhenCallNReportsNothing()
    {
        // Arrange: one recorder over a provider scripted full, nothing, full, nothing, full, nothing -
        // each rendered as a response or as a stream, with a capture of its own for each call
        var nothing = new RequestFacts(null, null, null, null, null, null);
        var full = new RequestFacts(100, 30, "served", ChatFinishReason.Stop, "rev-1", Observation);
        var fullStreamed = full with { ModelVersion = null, CatalogObservation = null };
        var provider = new RecordingChatClient()
            .Queue(FullyReported("1"))
            .Queue(RecordingChatClient.AnswerWithoutUsage("2"))
            .Queue(FullyReported("3"))
            .Queue(RecordingChatClient.AnswerWithoutUsage("4"))
            .Queue(FullyReported("5"))
            .Queue(RecordingChatClient.AnswerWithoutUsage("6"));
        using var recorder = new RequestFactRecordingChatClient(provider);
        var messages = new[] { new ChatMessage(ChatRole.User, "go") };

        async Task<RequestFacts> CallAsync(bool streamed)
        {
            var capture = new TurnCapture();
            if (streamed)
            {
                await Collect(recorder.GetStreamingResponseAsync(messages, OptionsCarrying(capture), TestContext.Current.CancellationToken));
            }
            else
            {
                await recorder.GetResponseAsync(messages, OptionsCarrying(capture), TestContext.Current.CancellationToken);
            }

            return Assert.Single(capture.Requests);
        }

        // Act and assert, call by call: response, response, stream, stream, response, stream
        Assert.Equal(full, await CallAsync(streamed: false));
        Assert.Equal(nothing, await CallAsync(streamed: false));
        Assert.Equal(fullStreamed, await CallAsync(streamed: true));
        Assert.Equal(nothing, await CallAsync(streamed: true));
        Assert.Equal(full, await CallAsync(streamed: false));
        Assert.Equal(nothing, await CallAsync(streamed: true));

        // Arrange: the tool path through the real tool-invoking layer, the first request reporting every
        // fact and the final one nothing
        var toolCall = FullyReported(
            [new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", "probe", null)])]);
        var toolProvider = new RecordingChatClient()
            .Queue(toolCall)
            .Queue(RecordingChatClient.AnswerWithoutUsage("done"));
        using var toolRecorder = new RequestFactRecordingChatClient(toolProvider);
        using var pipeline = new FunctionInvokingChatClient(toolRecorder);
        var toolCapture = new TurnCapture();
        var toolOptions = OptionsCarrying(toolCapture);
        toolOptions.Tools = [AIFunctionFactory.Create(() => "42", "probe")];

        // Act
        await pipeline.GetResponseAsync(messages, toolOptions, TestContext.Current.CancellationToken);

        // Assert: two records, each its own request's; the last is the one that reported nothing, and the
        // turn's usage is not a subtotal of the request that did
        Assert.Equal(2, toolProvider.Requests.Count);
        Assert.Equal([full, nothing], toolCapture.Requests);
        Assert.Equal(nothing, toolCapture.LastRequest);
        Assert.Equal(new ProviderTokenUsage(null, null), toolCapture.Usage);
    }

    /// <summary>
    ///     Builds a response reporting every fact the recorder reads.
    /// </summary>
    /// <param name="text">The answer text.</param>
    /// <returns>The response.</returns>
    private static ChatResponse FullyReported(string text) =>
        FullyReported([new ChatMessage(ChatRole.Assistant, text)]);

    /// <summary>
    ///     Builds a response carrying the given messages and reporting every fact the recorder reads.
    /// </summary>
    /// <param name="messages">The messages the provider produced.</param>
    /// <returns>The response.</returns>
    private static ChatResponse FullyReported(IList<ChatMessage> messages) =>
        new(messages)
        {
            ModelId = "served",
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 30 },
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                [ProviderCallMetadata.ModelVersionKey] = "rev-1",
                [ProviderCallMetadata.CatalogObservationKey] = Observation,
            },
        };

    /// <summary>
    ///     Builds options carrying a capture and nothing else.
    /// </summary>
    /// <param name="capture">The capture the request records into.</param>
    /// <returns>The options.</returns>
    private static ChatOptions OptionsCarrying(TurnCapture capture) =>
        new() { AdditionalProperties = new AdditionalPropertiesDictionary { [TurnCapture.Key] = capture } };

    /// <summary>
    ///     Reads a stream to its end.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <returns>Every update, in order.</returns>
    private static async Task<List<ChatResponseUpdate>> Collect(IAsyncEnumerable<ChatResponseUpdate> stream)
    {
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in stream)
        {
            updates.Add(update);
        }

        return updates;
    }

    /// <summary>
    ///     A client that streams exactly the updates it was given.
    /// </summary>
    /// <param name="updates">The updates to stream, in order.</param>
    private sealed class StreamingClient(IReadOnlyList<ChatResponseUpdate> updates) : IChatClient
    {
        /// <inheritdoc/>
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("This client only streams.");

        /// <inheritdoc/>
        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var update in updates)
            {
                await Task.Yield();
                yield return update;
            }
        }

        /// <inheritdoc/>
        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        /// <inheritdoc/>
        public void Dispose()
        {
            // Holds nothing to release.
        }
    }
}
