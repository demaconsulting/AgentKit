using System.Collections.Concurrent;
using DemaConsulting.AgentKit.Core;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace DemaConsulting.AgentKit.Agents.Ollama;

/// <summary>
///     Reports the digest of the Ollama model that answered each request, and refuses a seed Ollama
///     cannot carry, so a call recorded for audit names the exact model and runs with the seed asked
///     for.
/// </summary>
/// <remarks>
///     <para>
///     <b>The digest is what makes "which model answered" checkable.</b> A tag such as
///     <c>qwen3:8b</c> is a moving name: the same tag can point at different weights after a pull.
///     Ollama's local-model listing carries a content digest for each installed model, so this
///     decorator looks the answering model up there and stamps the digest on the response under
///     <see cref="ProviderCallMetadata.ModelVersionKey"/>, where the chat-client adapter reads it
///     into <see cref="ProviderCallMetadata.ModelVersion"/>. The model's own description endpoint
///     carries no digest, which is why the listing is used.
///     </para>
///     <para>
///     <b>A missing digest is "not reported", never a failed call.</b> If the lookup fails, or the
///     listing does not carry the model, nothing is stamped and the call goes on; the audit record
///     then says the version was not reported. A failed lookup is not cached, so the next call tries
///     again; a found digest is cached per model name for a limited time (five minutes by default),
///     so a busy host does not list the installed models on every call. A bare name and its
///     <c>latest</c> tag are the same model.
///     </para>
///     <para>
///     <b>A seed outside the 32-bit range is refused.</b> The Ollama client this library uses
///     narrows the provider-neutral 64-bit seed to a 32-bit integer without a range check, which
///     would silently run the call with a different seed. A seed that does not fit is refused with
///     <see cref="ArgumentOutOfRangeException"/> before anything is sent, honoring the rule that an option
///     is honored or refused, never changed. This is <b>defense in depth</b>: the
///     <c>ChatClientProviderSessionFactory</c> in <c>DemaConsulting.AgentKit.Agents.ChatClient</c> already
///     declares the same 32-bit range for a client that reports the provider <c>ollama</c> and refuses
///     such a seed before any session exists, with or without this decorator. The two ranges are
///     intentionally duplicated because the packages do not reference each other; this guard protects a
///     host that wraps a raw client and calls it without that factory.
///     </para>
///     <para>
///     Only non-streaming responses are stamped; streamed updates pass through unchanged.
///     </para>
///     <para>
///     Disposing this decorator disposes the client it wraps, as every delegating client does; the
///     Ollama API client used for the lookup is the caller's and is never disposed here. The class is
///     safe for concurrent use.
///     </para>
/// </remarks>
/// <example>
///     <code>
///     var ollama = new OllamaApiClient(new Uri("http://localhost:11434"), "qwen3:8b");
///     IChatClient client = new OllamaCallMetadataChatClient(ollama, ollama);
///
///     // The digest of the installed qwen3:8b rides on the response. The chat-client adapter reads
///     // it into ProviderCallMetadata.ModelVersion; read it directly here.
///     ChatResponse response = await client.GetResponseAsync("What is 2 + 2?");
///     Console.WriteLine(response.AdditionalProperties?[ProviderCallMetadata.ModelVersionKey]);
///     </code>
/// </example>
public sealed class OllamaCallMetadataChatClient : DelegatingChatClient
{
    /// <summary>
    ///     How long a found digest is remembered when the caller does not say.
    /// </summary>
    private static readonly TimeSpan DefaultDigestLifetime = TimeSpan.FromMinutes(5);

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
    ///     Digests found so far, keyed by the tagged model name, with when each was read.
    /// </summary>
    private readonly ConcurrentDictionary<string, (string Digest, DateTimeOffset ReadAt)> _digests =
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
    ///     Forwards a request and stamps the answering model's digest on the response.
    /// </summary>
    /// <param name="messages">The conversation, forwarded unchanged.</param>
    /// <param name="options">The caller's options, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The wrapped client's response, with the digest stamped when it was found.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The seed does not fit Ollama's 32-bit seed.</exception>
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        RefuseUnrepresentableSeed(options);

        var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);

        var model = response.ModelId ?? options?.ModelId ?? this.GetService<ChatClientMetadata>()?.DefaultModelId;
        if (!string.IsNullOrWhiteSpace(model)
            && await FindDigestAsync(model, cancellationToken).ConfigureAwait(false) is { } digest)
        {
            response.AdditionalProperties ??= [];
            response.AdditionalProperties[ProviderCallMetadata.ModelVersionKey] = digest;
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
        if (options?.Seed is { } seed && (seed < int.MinValue || seed > int.MaxValue))
        {
            // The same exception, parameter and wording the session factory's declared range raises
            // (ProviderOptionLimits), so a host sees one contract whichever layer refuses first.
            throw new ArgumentOutOfRangeException(
                nameof(options),
                seed,
                $"The provider 'ollama' accepts a Seed from {int.MinValue} to {int.MaxValue}. "
                + "Nothing was sent; the seed is refused, never narrowed.");
        }
    }

    /// <summary>
    ///     Finds the digest of an installed model, from the cache or the server's listing.
    /// </summary>
    /// <remarks>
    ///     Any failure other than cancellation yields <see langword="null"/>: the digest is audit
    ///     detail, and a failure to read it must not fail the call it describes.
    /// </remarks>
    /// <param name="model">The model name, tagged or bare.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The digest, or <see langword="null"/> when it could not be found.</returns>
    private async Task<string?> FindDigestAsync(string model, CancellationToken cancellationToken)
    {
        var key = OllamaContextWindow.Tagged(model);
        var now = _timeProvider.GetUtcNow();

        if (_digests.TryGetValue(key, out var cached) && now - cached.ReadAt < _lifetime)
        {
            return cached.Digest;
        }

        try
        {
            var listed = await _api.ListLocalModelsAsync(cancellationToken).ConfigureAwait(false);

            var found = listed?.FirstOrDefault(
                candidate => !string.IsNullOrWhiteSpace(candidate?.Name)
                    && string.Equals(OllamaContextWindow.Tagged(candidate.Name), key, StringComparison.OrdinalIgnoreCase));

            if (found is { Digest: { Length: > 0 } digest })
            {
                _digests[key] = (digest, now);
                return digest;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Not reported rather than failed; see the remarks.
        }

        return null;
    }
}
