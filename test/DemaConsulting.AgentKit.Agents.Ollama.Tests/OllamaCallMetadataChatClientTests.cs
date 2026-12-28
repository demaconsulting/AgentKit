using System.Net;
using System.Text;
using DemaConsulting.AgentKit.Core;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace DemaConsulting.AgentKit.Agents.Ollama.Tests;

/// <summary>
///     Unit tests for <see cref="OllamaCallMetadataChatClient"/>: the catalog observation it stamps on a
///     response, how it caches and fails, the seed it refuses, and <see cref="OllamaCallCapabilities"/>.
/// </summary>
/// <remarks>
///     The real OllamaSharp client runs over a stub HTTP handler that serves the installed-model
///     listing, so the digest is read from the payload shape Ollama actually sends. The wrapped chat
///     client is a stub answering with a chosen model name.
/// </remarks>
public sealed class OllamaCallMetadataChatClientTests
{
    /// <summary>
    ///     Proves a catalog observation of the answering model is stamped under its own key, and the
    ///     model version key is never used for a catalog digest.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task OllamaCallMetadataChatClient_GetResponse_StampsACatalogObservation_NeverAModelVersion()
    {
        // Arrange: a server listing two models, and an inner client answering as qwen3:8b
        using var http = Server(out var handler, ("qwen3:8b", "sha256:aaa"), ("other:1b", "sha256:bbb"));
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero));
        var inner = new StubChatClient("qwen3:8b");
        using var client = new OllamaCallMetadataChatClient(inner, new OllamaApiClient(http, "qwen3:8b"), timeProvider: clock);

        // Act
        var response = await client.GetResponseAsync("hi", cancellationToken: TestContext.Current.CancellationToken);

        // Assert: a fresh observation with the catalog's name and digest, and no version
        var observation = Assert.IsType<ProviderCatalogObservation>(response.AdditionalProperties![ProviderCallMetadata.CatalogObservationKey]);
        Assert.Equal("qwen3:8b", observation.ModelId);
        Assert.Equal("sha256:aaa", observation.Digest);
        Assert.Equal(clock.GetUtcNow(), observation.ObservedAt);
        Assert.False(observation.FromCache);
        Assert.False(response.AdditionalProperties.ContainsKey(ProviderCallMetadata.ModelVersionKey));
        Assert.Equal(1, handler.ListCalls);
    }

    /// <summary>
    ///     Proves a cached observation keeps its original observation time and is marked as cached, and
    ///     the catalog is read again after the lifetime expires.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task OllamaCallMetadataChatClient_GetResponse_CachedObservation_KeepsTheOriginalObservationTimeAndFromCacheTrue()
    {
        // Arrange: a one-minute lifetime and a clock we control
        using var http = Server(out var handler, ("qwen3:8b", "sha256:aaa"));
        var observedAt = new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero);
        var clock = new ManualTimeProvider(observedAt);
        using var client = new OllamaCallMetadataChatClient(
            new StubChatClient("qwen3:8b"),
            new OllamaApiClient(http, "qwen3:8b"),
            TimeSpan.FromMinutes(1),
            clock);

        // Act: a fresh call, a call inside the lifetime, then one after it
        var fresh = await client.GetResponseAsync("a", cancellationToken: TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromSeconds(30));
        var cached = await client.GetResponseAsync("b", cancellationToken: TestContext.Current.CancellationToken);
        var listingsWhileCached = handler.ListCalls;
        clock.Advance(TimeSpan.FromMinutes(2));
        var refreshed = await client.GetResponseAsync("c", cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(Observation(fresh).FromCache);
        var reused = Observation(cached);
        Assert.True(reused.FromCache);
        Assert.Equal(observedAt, reused.ObservedAt);
        Assert.Equal(1, listingsWhileCached);
        Assert.False(Observation(refreshed).FromCache);
        Assert.Equal(clock.GetUtcNow(), Observation(refreshed).ObservedAt);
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
        Assert.Equal("sha256:ccc", Observation(response).Digest);
    }

    /// <summary>
    ///     Proves a response that reports no model gets no lookup and no observation: a requested or
    ///     client-default model name is never used to attribute the answer.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task OllamaCallMetadataChatClient_GetResponse_NoReportedModelId_MakesNoLookup()
    {
        // Arrange: the answer names no model, though the request and the default name an installed one
        using var http = Server(out var handler, ("qwen3:8b", "sha256:aaa"));
        using var client = new OllamaCallMetadataChatClient(new StubChatClient(null), new OllamaApiClient(http, "qwen3:8b"));

        // Act
        var response = await client.GetResponseAsync(
            "hi",
            new ChatOptions { ModelId = "qwen3:8b" },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, handler.ListCalls);
        Assert.True(response.AdditionalProperties is null || !response.AdditionalProperties.ContainsKey(ProviderCallMetadata.CatalogObservationKey));
    }

    /// <summary>
    ///     Proves call N's response carries only an observation made for call N, including when call N
    ///     names no model: an observation cached from an earlier call is never stamped on a response that
    ///     reported no model, and is used again only for a response that names the model.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task OllamaCallMetadataChatClient_GetResponse_CallNCarriesOnlyCallNsObservation_IncludingWhenCallNNamesNoModel()
    {
        // Arrange: one decorator over an inner client that names the model, then names none, then names it again
        using var http = Server(out var handler, ("qwen3:8b", "sha256:aaa"));
        var inner = new StubChatClient("qwen3:8b");
        using var client = new OllamaCallMetadataChatClient(inner, new OllamaApiClient(http, "qwen3:8b"));

        // Act
        var named = await client.GetResponseAsync("a", cancellationToken: TestContext.Current.CancellationToken);
        inner.ModelId = null;
        var unnamed = await client.GetResponseAsync("b", cancellationToken: TestContext.Current.CancellationToken);
        inner.ModelId = "qwen3:8b";
        var namedAgain = await client.GetResponseAsync("c", cancellationToken: TestContext.Current.CancellationToken);

        // Assert: the call that named nothing carries nothing, and no lookup was made for it; the cache
        // serves only the call that named the model
        Assert.False(Observation(named).FromCache);
        Assert.True(unnamed.AdditionalProperties is null || !unnamed.AdditionalProperties.ContainsKey(ProviderCallMetadata.CatalogObservationKey));
        Assert.True(Observation(namedAgain).FromCache);
        Assert.Equal(1, handler.ListCalls);
    }

    /// <summary>
    ///     Proves a failed lookup leaves the observation not reported, never fails the call, and is not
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

        // Assert: the call succeeded without an observation, then the digest was found
        Assert.Equal("ok", failed.Text);
        Assert.True(failed.AdditionalProperties is null || !failed.AdditionalProperties.ContainsKey(ProviderCallMetadata.CatalogObservationKey));
        Assert.Equal("sha256:aaa", Observation(recovered).Digest);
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
        Assert.True(response.AdditionalProperties is null || !response.AdditionalProperties.ContainsKey(ProviderCallMetadata.CatalogObservationKey));
    }

    /// <summary>
    ///     Proves a caller's cancellation during the optional catalog lookup, after the model call has
    ///     completed, returns the completed response without an observation instead of throwing, and
    ///     stamps and caches nothing, so a session never sees an exception for a turn that already ran.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task OllamaCallMetadataChatClient_GetResponse_CancelledDuringTheLookup_ReturnsTheResponseWithoutAnObservation()
    {
        // Arrange: the caller cancels while the catalog listing is being fetched
        using var http = Server(out var handler, ("qwen3:8b", "sha256:aaa"));
        using var cancellation = new CancellationTokenSource();
        handler.OnListing = cancellation.Cancel;
        using var client = new OllamaCallMetadataChatClient(new StubChatClient("qwen3:8b"), new OllamaApiClient(http, "qwen3:8b"));

        // Act
        var response = await client.GetResponseAsync("hi", cancellationToken: cancellation.Token);

        // Assert: the completed response comes back, unstamped
        Assert.Equal("ok", response.Text);
        Assert.Equal(1, handler.ListCalls);
        Assert.True(response.AdditionalProperties is null || !response.AdditionalProperties.ContainsKey(ProviderCallMetadata.CatalogObservationKey));
        Assert.True(response.AdditionalProperties is null || !response.AdditionalProperties.ContainsKey(ProviderCallMetadata.ModelVersionKey));

        // Assert: nothing was cached from the cancelled lookup, so the next call reads the catalog
        handler.OnListing = null;
        var next = await client.GetResponseAsync("again", cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(Observation(next).FromCache);
        Assert.Equal(2, handler.ListCalls);
    }

    /// <summary>
    ///     Proves a cancellation before, or during, the model call itself still propagates: only the
    ///     optional lookup's cancellation is absorbed, and no lookup is made for a call that did not complete.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task OllamaCallMetadataChatClient_GetResponse_CancelledBeforeOrDuringTheModelCall_Propagates()
    {
        // Arrange
        using var http = Server(out var handler, ("qwen3:8b", "sha256:aaa"));
        using var before = new CancellationTokenSource();
        await before.CancelAsync();
        using var during = new CancellationTokenSource();
        var inner = new StubChatClient("qwen3:8b") { OnRequest = during.Cancel };
        using var client = new OllamaCallMetadataChatClient(inner, new OllamaApiClient(http, "qwen3:8b"));

        // Act and assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetResponseAsync("hi", cancellationToken: before.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetResponseAsync("hi", cancellationToken: during.Token));
        Assert.Equal(0, handler.ListCalls);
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
            Assert.Equal("Seed", refused.ParamName);
            Assert.Equal(seed, refused.ActualValue);
            Assert.Empty(inner.Requests);

            // The streaming path refuses it too, before anything is forwarded
            Assert.Throws<ArgumentOutOfRangeException>(
                () => client.GetStreamingResponseAsync("hi", options, TestContext.Current.CancellationToken));
            Assert.Empty(inner.Requests);
        }
    }

    /// <summary>
    ///     Proves a raw Ollama composition (a profile from the helper) and the decorated one refuse an
    ///     out-of-range seed identically: the same exception type, parameter, value and message.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task OllamaCallMetadataChatClient_RawAndDecoratedCompositions_RejectOutOfRangeSeedsIdentically()
    {
        // Arrange: the profile a host declares for a raw client, and the decorator over a stub
        var profile = OllamaCallCapabilities.Create([ProviderCallOption.Seed]);
        using var http = Server(out _);
        using var client = new OllamaCallMetadataChatClient(new StubChatClient("m"), new OllamaApiClient(http, "m"));
        const long Seed = int.MaxValue + 1L;

        // Act
        var fromProfile = Assert.Throws<ArgumentOutOfRangeException>(
            () => profile.Prepare(new ProviderCallOptions { Seed = Seed }));
        var fromDecorator = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => client.GetResponseAsync("hi", new ChatOptions { Seed = Seed }, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(fromProfile.ParamName, fromDecorator.ParamName);
        Assert.Equal(fromProfile.ActualValue, fromDecorator.ActualValue);
        Assert.Equal(fromProfile.Message, fromDecorator.Message);
    }

    /// <summary>
    ///     Proves the Ollama profile helper declares exactly the options given with the 32-bit seed range
    ///     and the given limits, and rejects invalid limits.
    /// </summary>
    [Fact]
    public void OllamaCallCapabilities_Create_DeclaresTheGivenOptionsWithTheThirtyTwoBitSeedRange()
    {
        // Act
        var profile = OllamaCallCapabilities.Create(
            [ProviderCallOption.Seed, ProviderCallOption.Temperature],
            maxOutputTokens: 512,
            maxTemperature: 2f);

        // Assert
        Assert.Equal("ollama", profile.Provider);
        Assert.Equal(2, profile.Supported.Count);
        Assert.True(profile.Supports(ProviderCallOption.Seed));
        Assert.Equal(int.MinValue, profile.Limits.MinSeed);
        Assert.Equal(int.MaxValue, profile.Limits.MaxSeed);
        Assert.Equal(512, profile.Limits.MaxOutputTokens);
        Assert.Equal(2f, profile.Limits.MaxTemperature);
        Assert.Throws<ArgumentNullException>(() => OllamaCallCapabilities.Create(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => OllamaCallCapabilities.Create([], maxOutputTokens: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => OllamaCallCapabilities.Create([], maxTemperature: -1f));
    }

    /// <summary>
    ///     Reads the catalog observation stamped on a response.
    /// </summary>
    /// <param name="response">The response.</param>
    /// <returns>The observation.</returns>
    private static ProviderCatalogObservation Observation(ChatResponse response) =>
        Assert.IsType<ProviderCatalogObservation>(response.AdditionalProperties![ProviderCallMetadata.CatalogObservationKey]);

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

        /// <summary>
        ///     Gets or sets an action run when a listing is requested, before it is answered.
        /// </summary>
        public Action? OnListing { get; set; }

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ListCalls++;
            OnListing?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();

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
    private sealed class StubChatClient(string? modelId) : IChatClient
    {
        /// <summary>
        ///     Gets or sets the model the next answers name, or <see langword="null"/> for none.
        /// </summary>
        public string? ModelId { get; set; } = modelId;

        /// <summary>
        ///     Gets the options of every request received.
        /// </summary>
        public List<ChatOptions> Requests { get; } = [];

        /// <summary>
        ///     Gets or sets an action run when a non-streaming request arrives, before it is answered.
        /// </summary>
        public Action? OnRequest { get; set; }

        /// <inheritdoc/>
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(options ?? new ChatOptions());
            OnRequest?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")) { ModelId = ModelId });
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
