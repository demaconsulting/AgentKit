using System.Collections.Concurrent;
using DemaConsulting.AgentKit.Core;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace DemaConsulting.AgentKit.Agents.Ollama;

/// <summary>
///     Builds the capability profile of an Ollama composition, with Ollama's known wire limits.
/// </summary>
/// <remarks>
///     Ollama carries its seed as a 32-bit integer, so every profile built here declares the seed range
///     <see cref="int.MinValue"/> to <see cref="int.MaxValue"/>; a seed outside it is refused before
///     anything is sent. The supported set remains the host's declaration of what its configured backend
///     and model honor. Pass the profile to <c>ChatClientProviderSessionFactory</c>, for a raw client or
///     one wrapped in <see cref="OllamaCallMetadataChatClient"/>.
/// </remarks>
public static class OllamaCallCapabilities
{
    /// <summary>
    ///     The provider name an Ollama profile reports.
    /// </summary>
    internal const string ProviderName = "ollama";

    /// <summary>
    ///     Creates the capability profile of an Ollama composition.
    /// </summary>
    /// <param name="supported">The options the configured backend and model honor.</param>
    /// <param name="maxOutputTokens">The output-token ceiling the model accepts, or <see langword="null"/>.</param>
    /// <param name="maxTemperature">The highest temperature the model accepts, or <see langword="null"/>.</param>
    /// <returns>The immutable profile, with the 32-bit seed range.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="supported"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A limit is not positive, or a temperature limit is negative or not finite.</exception>
    public static ProviderCapabilities Create(
        IEnumerable<ProviderCallOption> supported,
        int? maxOutputTokens = null,
        float? maxTemperature = null) =>
        new(
            ProviderName,
            supported,
            new ProviderOptionLimits
            {
                MinSeed = int.MinValue,
                MaxSeed = int.MaxValue,
                MaxOutputTokens = maxOutputTokens,
                MaxTemperature = maxTemperature,
            });
}

/// <summary>
///     Reports what the Ollama model catalog said about the model that answered each request, and
///     refuses a seed Ollama cannot carry.
/// </summary>
/// <remarks>
///     <para>
///     <b>A catalog observation, not a version.</b> When the response reports its model, this decorator
///     looks that model up in Ollama's local-model listing and stamps a
///     <see cref="ProviderCatalogObservation"/> under <see cref="ProviderCallMetadata.CatalogObservationKey"/>,
///     which the chat-client adapter reads into <see cref="ProviderCallMetadata.CatalogObservation"/>. A
///     listing says only that, at observation time, this installed name had this digest; it does not prove
///     the call ran those weights, and a cached observation (<see cref="ProviderCatalogObservation.FromCache"/>,
///     with its original time) is weaker still. It is never stamped as
///     <see cref="ProviderCallMetadata.ModelVersion"/>, and a requested or default model name is never used
///     to attribute the answer.
///     </para>
///     <para>
///     A missing observation is "not reported", never a failed call: a failed lookup is not cached, and a
///     found digest is cached per model name (five minutes by default). A bare name and its <c>latest</c>
///     tag are the same model. Only non-streaming responses are stamped. A caller's cancellation during
///     the model call propagates, but cancellation during the optional lookup, after the model call
///     completed, returns the completed response without an observation.
///     </para>
///     <para>
///     <b>A seed outside the 32-bit range is refused</b> before anything is sent, with the same exception
///     a <see cref="OllamaCallCapabilities"/> profile raises: the Ollama client would otherwise narrow it
///     silently. This is the raw-client defense in depth. Disposing this decorator disposes the client it
///     wraps; the lookup client is the caller's. The class is safe for concurrent use.
///     </para>
/// </remarks>
public sealed class OllamaCallMetadataChatClient : DelegatingChatClient
{
    /// <summary>
    ///     How long a found digest is remembered when the caller does not say.
    /// </summary>
    private static readonly TimeSpan DefaultDigestLifetime = TimeSpan.FromMinutes(5);

    /// <summary>
    ///     A profile that declares only the seed and its Ollama range, used to refuse a seed the way
    ///     every other layer does.
    /// </summary>
    private static readonly ProviderCapabilities SeedGuard = OllamaCallCapabilities.Create([ProviderCallOption.Seed]);

    /// <summary>
    ///     The client used to list the installed models.
    /// </summary>
    private readonly IOllamaApiClient _api;

    /// <summary>
    ///     How long a found digest is remembered.
    /// </summary>
    private readonly TimeSpan _lifetime;

    /// <summary>
    ///     The clock that ages the cache.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Observations made so far, keyed by the tagged model name.
    /// </summary>
    private readonly ConcurrentDictionary<string, ProviderCatalogObservation> _observations =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     Initializes a new instance of the <see cref="OllamaCallMetadataChatClient"/> class.
    /// </summary>
    /// <param name="innerClient">
    ///     The client requests are forwarded to. Must not be <see langword="null"/>.
    /// </param>
    /// <param name="api">
    ///     The Ollama client used to list the installed models. Must not be <see langword="null"/>.
    ///     Typically the same client <paramref name="innerClient"/> wraps.
    /// </param>
    /// <param name="digestLifetime">
    ///     How long a found digest is remembered, or <see langword="null"/> for five minutes. Must be
    ///     positive when given.
    /// </param>
    /// <param name="timeProvider">
    ///     The clock that ages the cache, or <see langword="null"/> for the system clock.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="innerClient"/> or <paramref name="api"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="digestLifetime"/> is not positive.</exception>
    public OllamaCallMetadataChatClient(
        IChatClient innerClient,
        IOllamaApiClient api,
        TimeSpan? digestLifetime = null,
        TimeProvider? timeProvider = null)
        : base(innerClient)
    {
        ArgumentNullException.ThrowIfNull(api);

        if (digestLifetime is { } lifetime && lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(digestLifetime), lifetime, "Must be positive.");
        }

        _api = api;
        _lifetime = digestLifetime ?? DefaultDigestLifetime;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    ///     Forwards a request and stamps a catalog observation of the reported model on the response.
    /// </summary>
    /// <param name="messages">The conversation, forwarded unchanged.</param>
    /// <param name="options">The caller's options, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The wrapped client's response, with the observation stamped when it was found.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The seed does not fit Ollama's 32-bit seed.</exception>
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        RefuseUnrepresentableSeed(options);

        var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(response.ModelId))
        {
            return response;
        }

        ProviderCatalogObservation? observation;
        try
        {
            observation = await ObserveAsync(response.ModelId, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The model call already completed. Canceling only the optional lookup must not discard
            // that response - the caller would see an exception for a turn that already ran and might
            // repeat it - so the response is returned without an observation.
            return response;
        }

        if (observation is not null)
        {
            response.AdditionalProperties ??= [];
            response.AdditionalProperties[ProviderCallMetadata.CatalogObservationKey] = observation;
        }

        return response;
    }

    /// <summary>
    ///     Forwards a streaming request, refusing a seed Ollama cannot carry.
    /// </summary>
    /// <param name="messages">The conversation, forwarded unchanged.</param>
    /// <param name="options">The caller's options, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The wrapped client's updates, unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The seed does not fit Ollama's 32-bit seed.</exception>
    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        RefuseUnrepresentableSeed(options);

        return base.GetStreamingResponseAsync(messages, options, cancellationToken);
    }

    /// <summary>
    ///     Refuses a seed that would be silently changed on its way to Ollama.
    /// </summary>
    /// <param name="options">The request options, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The seed is outside the 32-bit integer range.</exception>
    private static void RefuseUnrepresentableSeed(ChatOptions? options)
    {
        if (options?.Seed is { } seed)
        {
            SeedGuard.Prepare(new ProviderCallOptions { Seed = seed });
        }
    }

    /// <summary>
    ///     Observes an installed model in the catalog, from the cache or the server's listing.
    /// </summary>
    /// <remarks>
    ///     Any failure other than cancellation yields <see langword="null"/>: the observation is audit
    ///     detail, and a failure to read it must not fail the call it describes. Cancellation propagates
    ///     from here; the caller treats it as "no observation" because the model call already completed.
    /// </remarks>
    /// <param name="model">The model name the response reported, tagged or bare.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The observation, or <see langword="null"/> when the catalog did not provide one.</returns>
    private async Task<ProviderCatalogObservation?> ObserveAsync(string model, CancellationToken cancellationToken)
    {
        var key = OllamaContextWindow.Tagged(model);
        var now = _timeProvider.GetUtcNow();

        if (_observations.TryGetValue(key, out var cached) && now - cached.ObservedAt < _lifetime)
        {
            return cached with { FromCache = true };
        }

        try
        {
            var listed = await _api.ListLocalModelsAsync(cancellationToken).ConfigureAwait(false);

            var found = listed?.FirstOrDefault(
                candidate => !string.IsNullOrWhiteSpace(candidate?.Name)
                    && string.Equals(OllamaContextWindow.Tagged(candidate.Name), key, StringComparison.OrdinalIgnoreCase));

            if (found is { Digest: { Length: > 0 } digest })
            {
                var observation = new ProviderCatalogObservation(found.Name, digest, now, FromCache: false);
                _observations[key] = observation;
                return observation;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Not reported rather than failed; see the remarks.
        }

        return null;
    }
}
