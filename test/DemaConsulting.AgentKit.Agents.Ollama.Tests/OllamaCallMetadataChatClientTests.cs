using System.Net;
using System.Text;
using DemaConsulting.AgentKit.Core;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace DemaConsulting.AgentKit.Agents.Ollama.Tests;

/// <summary>
///     Unit tests for <see cref="OllamaCallMetadataChatClient"/>: the digest it stamps on a response,
///     how it caches and fails, and the seed it refuses.
/// </summary>
/// <remarks>
///     The real OllamaSharp client runs over a stub HTTP handler that serves the installed-model
///     listing, so the digest is read from the payload shape Ollama actually sends. The wrapped chat
///     client is a stub answering with a chosen model name.
/// </remarks>
public sealed class OllamaCallMetadataChatClientTests
{
    /// <summary>
    ///     Proves the digest of the answering model is stamped on the response under the documented key.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task OllamaCallMetadataChatClient_GetResponse_StampsTheDigestOfTheAnsweringModel()
    {
        // Arrange: a server listing two models, and an inner client answering as qwen3:8b
        using var http = Server(out var handler, ("qwen3:8b", "sha256:aaa"), ("other:1b", "sha256:bbb"));
        var inner = new StubChatClient("qwen3:8b");
        using var client = new OllamaCallMetadataChatClient(inner, new OllamaApiClient(http, "qwen3:8b"));

        // Act
        var response = await client.GetResponseAsync("hi", cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("sha256:aaa", response.AdditionalProperties![ProviderCallMetadata.ModelVersionKey]);
        Assert.Equal(1, handler.ListCalls);
    }

    /// <summary>
    ///     Proves a digest is cached for its lifetime and read again after it expires.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task OllamaCallMetadataChatClient_GetResponse_CachesTheDigestUntilItExpires()
    {
        // Arrange: a one-minute lifetime and a clock we control
        using var http = Server(out var handler, ("qwen3:8b", "sha256:aaa"));
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero));
        using var client = new OllamaCallMetadataChatClient(
            new StubChatClient("qwen3:8b"),
            new OllamaApiClient(http, "qwen3:8b"),
            TimeSpan.FromMinutes(1),
            clock);

        // Act: two calls inside the lifetime, then one after it
        await client.GetResponseAsync("a", cancellationToken: TestContext.Current.CancellationToken);
        await client.GetResponseAsync("b", cancellationToken: TestContext.Current.CancellationToken);
        var cached = handler.ListCalls;
        clock.Advance(TimeSpan.FromMinutes(2));
        await client.GetResponseAsync("c", cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, cached);
        Assert.Equal(2, handler.ListCalls);
    }

    /// <summary>
    ///     Proves a bare model name and its <c>latest</c> tag are the same model.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task OllamaCallMetadataChatClient_GetResponse_BareNameMatchesTheLatestTag()
    {
        // Arrange: the server lists llama3:latest and the client answers as llama3
        using var http = Server(out _, ("llama3:latest", "sha256:ccc"));
        using var client = new OllamaCallMetadataChatClient(new StubChatClient("llama3"), new OllamaApiClient(http, "llama3"));

        // Act
        var response = await client.GetResponseAsync("hi", cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("sha256:ccc", response.AdditionalProperties![ProviderCallMetadata.ModelVersionKey]);
    }

    /// <summary>
    ///     Proves a failed lookup leaves the digest not reported, never fails the call, and is not
    ///     cached, so the next call tries again.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task OllamaCallMetadataChatClient_GetResponse_LookupFails_IsNotReportedAndRetriedNextCall()
    {
        // Arrange: a server that fails the first listing
        using var http = Server(out var handler, ("qwen3:8b", "sha256:aaa"));
        handler.FailNextListings = 1;
        using var client = new OllamaCallMetadataChatClient(new StubChatClient("qwen3:8b"), new OllamaApiClient(http, "qwen3:8b"));

        // Act
        var failed = await client.GetResponseAsync("a", cancellationToken: TestContext.Current.CancellationToken);
        var recovered = await client.GetResponseAsync("b", cancellationToken: TestContext.Current.CancellationToken);

        // Assert: the call succeeded without a version, then the digest was found
        Assert.Equal("ok", failed.Text);
        Assert.True(failed.AdditionalProperties is null || !failed.AdditionalProperties.ContainsKey(ProviderCallMetadata.ModelVersionKey));
        Assert.Equal("sha256:aaa", recovered.AdditionalProperties![ProviderCallMetadata.ModelVersionKey]);
        Assert.Equal(2, handler.ListCalls);
    }

    /// <summary>
    ///     Proves a model the server does not list, or lists with no digest, is not reported rather
    ///     than invented.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task OllamaCallMetadataChatClient_GetResponse_ModelNotListed_IsNotReported()
    {
        // Arrange: the answering model is not installed locally
        using var http = Server(out _, ("other:1b", "sha256:bbb"));
        using var client = new OllamaCallMetadataChatClient(new StubChatClient("remote-model"), new OllamaApiClient(http, "m"));

        // Act
        var response = await client.GetResponseAsync("hi", cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(response.AdditionalProperties is null || !response.AdditionalProperties.ContainsKey(ProviderCallMetadata.ModelVersionKey));
    }

    /// <summary>
    ///     Proves a seed outside the 32-bit range is refused before the request is forwarded, and a
    ///     seed inside it passes through unchanged.
    /// </summary>
    /// <param name="seed">The seed.</param>
    /// <param name="accepted">Whether it fits.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(42L, true)]
    [InlineData(-2147483648L, true)]
    [InlineData(2147483647L, true)]
    [InlineData(2147483648L, false)]
    [InlineData(-2147483649L, false)]
    [InlineData(long.MaxValue, false)]
    public async Task OllamaCallMetadataChatClient_GetResponse_Seed_IsRefusedWhenItDoesNotFitInt32(long seed, bool accepted)
    {
        // Arrange
        using var http = Server(out _, ("qwen3:8b", "sha256:aaa"));
        var inner = new StubChatClient("qwen3:8b");
        using var client = new OllamaCallMetadataChatClient(inner, new OllamaApiClient(http, "qwen3:8b"));
        var options = new ChatOptions { Seed = seed };

        // Act and assert
        if (accepted)
        {
            await client.GetResponseAsync("hi", options, TestContext.Current.CancellationToken);
            Assert.Equal(seed, Assert.Single(inner.Requests).Seed);
        }
        else
        {
            var refused = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
                () => client.GetResponseAsync("hi", options, TestContext.Current.CancellationToken));
            Assert.Equal("options", refused.ParamName);
            Assert.Equal(seed, refused.ActualValue);
            Assert.Empty(inner.Requests);

            // The streaming path refuses it too, before anything is forwarded
            Assert.Throws<ArgumentOutOfRangeException>(
                () => client.GetStreamingResponseAsync("hi", options, TestContext.Current.CancellationToken));
            Assert.Empty(inner.Requests);
        }
    }

    /// <summary>
    ///     Proves the constructor validates its arguments.
    /// </summary>
    [Fact]
    public void OllamaCallMetadataChatClient_Constructor_RejectsBadArguments()
    {
        // Arrange
        using var http = Server(out _);
        var api = new OllamaApiClient(http, "m");

        // Act and assert
        Assert.Throws<ArgumentNullException>(() => new OllamaCallMetadataChatClient(null!, api));
        Assert.Throws<ArgumentNullException>(() => new OllamaCallMetadataChatClient(new StubChatClient("m"), null!));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new OllamaCallMetadataChatClient(new StubChatClient("m"), api, TimeSpan.Zero));
    }

    /// <summary>
    ///     Builds an HTTP client over a stub Ollama server listing the given models.
    /// </summary>
    /// <param name="handler">The stub handler, for counting and failing listings.</param>
    /// <param name="models">The model names and their digests.</param>
    /// <returns>The HTTP client.</returns>
    private static HttpClient Server(out TagsHandler handler, params (string Name, string Digest)[] models)
    {
        handler = new TagsHandler(models);
        return new HttpClient(handler) { BaseAddress = new Uri("http://localhost:11434") };
    }

    /// <summary>
    ///     A stub Ollama server answering only the installed-model listing.
    /// </summary>
    private sealed class TagsHandler : HttpMessageHandler
    {
        /// <summary>
        ///     The listing body served.
        /// </summary>
        private readonly string _body;

        /// <summary>
        ///     The responses handed out, disposed with the handler.
        /// </summary>
        private readonly List<HttpResponseMessage> _responses = [];
        /// <summary>
        ///     Initializes a new instance of the <see cref="TagsHandler"/> class.
        /// </summary>
        /// <param name="models">The model names and their digests.</param>
        public TagsHandler((string Name, string Digest)[] models)
        {
            var items = models.Select(model =>
                $$$"""{"name":"{{{model.Name}}}","model":"{{{model.Name}}}","modified_at":"2026-01-01T00:00:00Z","size":1,"digest":"{{{model.Digest}}}","details":{"family":"x"}}""");
            _body = "{\"models\":[" + string.Join(",", items) + "]}";
        }

        /// <summary>
        ///     Gets the number of listings requested.
        /// </summary>
        public int ListCalls { get; private set; }

        /// <summary>
        ///     Gets or sets how many of the next listings fail.
        /// </summary>
        public int FailNextListings { get; set; }

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ListCalls++;

            if (FailNextListings > 0)
            {
                FailNextListings--;
                return Task.FromResult(Track(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
            }

            return Task.FromResult(Track(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json"),
            }));
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var response in _responses)
                {
                    response.Dispose();
                }

                _responses.Clear();
            }

            base.Dispose(disposing);
        }

        /// <summary>
        ///     Remembers a response so it is disposed with the handler, which the HTTP client that
        ///     owns the handler disposes at the end of each test.
        /// </summary>
        /// <param name="response">The response about to be returned.</param>
        /// <returns>The same response.</returns>
        private HttpResponseMessage Track(HttpResponseMessage response)
        {
            _responses.Add(response);
            return response;
        }
    }

    /// <summary>
    ///     A chat client answering "ok" as a chosen model and recording the options it was sent.
    /// </summary>
    /// <param name="modelId">The model the answer names.</param>
    private sealed class StubChatClient(string modelId) : IChatClient
    {
        /// <summary>
        ///     Gets the options of every request received.
        /// </summary>
        public List<ChatOptions> Requests { get; } = [];

        /// <inheritdoc/>
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(options ?? new ChatOptions());
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")) { ModelId = modelId });
        }

        /// <inheritdoc/>
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(options ?? new ChatOptions());
            return Empty();
        }

        /// <inheritdoc/>
        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        /// <inheritdoc/>
        public void Dispose()
        {
            // Nothing is held.
        }

        /// <summary>
        ///     An empty stream.
        /// </summary>
        /// <returns>No updates.</returns>
        private static async IAsyncEnumerable<ChatResponseUpdate> Empty()
        {
            await Task.CompletedTask.ConfigureAwait(false);
            yield break;
        }
    }

    /// <summary>
    ///     A clock the test advances by hand.
    /// </summary>
    /// <param name="start">The starting time.</param>
    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        /// <summary>
        ///     The current time.
        /// </summary>
        private DateTimeOffset _now = start;

        /// <inheritdoc/>
        public override DateTimeOffset GetUtcNow() => _now;

        /// <summary>
        ///     Moves the clock forward.
        /// </summary>
        /// <param name="by">How far.</param>
        public void Advance(TimeSpan by) => _now += by;
    }
}
