using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Core;

/// <summary>
///     The tokens one call consumed, with each figure explicitly reported or not.
/// </summary>
/// <remarks>
///     <para>
///     A provider may report neither, one or both figures. A missing figure is <see langword="null"/>
///     rather than zero, because "the provider did not say" and "none were used" are different
///     facts and an audit record must not conflate them. Nothing is estimated, and output is never
///     inferred as a total minus the input.
///     </para>
///     <para>
///     For a call that makes several requests - a tool-using turn - a figure is the turn's total across
///     all of them, and is <see langword="null"/> when any one of those requests did not report it: a
///     partial subtotal must not look like a complete total.
///     </para>
/// </remarks>
/// <param name="InputTokens">The prompt tokens, or <see langword="null"/> when not reported.</param>
/// <param name="OutputTokens">The generated tokens, or <see langword="null"/> when not reported.</param>
public readonly record struct ProviderTokenUsage(long? InputTokens, long? OutputTokens)
{
    /// <summary>
    ///     Gets the value used when the provider reported no usage at all.
    /// </summary>
    public static ProviderTokenUsage NotReported => default;

    /// <summary>
    ///     Gets a value indicating whether the provider reported at least one of the figures.
    /// </summary>
    public bool IsReported => InputTokens is not null || OutputTokens is not null;
}

/// <summary>
///     How a call's structured output was enforced.
/// </summary>
public enum StructuredOutputMode
{
    /// <summary>
    ///     The call asked for no structured output.
    /// </summary>
    None,

    /// <summary>
    ///     The schema was stated in the instructions and the reply validated by this library;
    ///     the provider did not enforce it.
    /// </summary>
    Prompt,

    /// <summary>
    ///     A native JSON-schema request was sent, and the reply was validated by this library as well.
    ///     The mode records what was requested; it is not an attestation that the backend enforced it.
    /// </summary>
    Native,
}

/// <summary>
///     What a model catalog said about a model at one moment.
/// </summary>
/// <remarks>
///     A listing says only that, at observation time, this installed model name had this digest. It does
///     not prove that a call used exactly those weights, and a cached observation is weaker still.
/// </remarks>
/// <param name="ModelId">The catalog's name for the model.</param>
/// <param name="Digest">The digest the catalog listed.</param>
/// <param name="ObservedAt">When the catalog was read; the original reading time for a cached observation.</param>
/// <param name="FromCache">Whether the observation was served from a cache rather than a fresh lookup.</param>
public sealed record ProviderCatalogObservation(string ModelId, string Digest, DateTimeOffset ObservedAt, bool FromCache);

/// <summary>
///     What one call to a provider did, recorded so it can be audited.
/// </summary>
/// <remarks>
///     <para>
///     Every adapter fills in what its provider reveals and leaves the rest <see langword="null"/> or
///     <see cref="ProviderTokenUsage.NotReported"/>; nothing is estimated. Facts are kept in separate fields
///     by provenance and never substituted for one another: <see cref="ModelId"/> is what call-level
///     evidence said answered, whatever the host <see cref="RequestedModelId">requested</see>, the session
///     <see cref="SessionSelectedModelId">selected</see> or a <see cref="CatalogObservation">catalog</see>
///     listed.
///     </para>
///     <para>
///     The record carries no message text, input or reply, so it can be logged without carrying untrusted
///     text with it. The API is 0.x; members may be added in a later 0.x release.
///     </para>
/// </remarks>
public sealed record ProviderCallMetadata
{
    /// <summary>
    ///     The key under which a chat-client decorator stamps a revision the provider genuinely
    ///     reported for the answering model call, on <c>ChatResponse.AdditionalProperties</c>.
    /// </summary>
    public const string ModelVersionKey = "agentkit.model_version";

    /// <summary>
    ///     The key under which a chat-client decorator stamps a <see cref="ProviderCatalogObservation"/>
    ///     on <c>ChatResponse.AdditionalProperties</c>.
    /// </summary>
    public const string CatalogObservationKey = "agentkit.catalog_observation";

    /// <summary>
    ///     Gets the provider integration through which the call was made, such as <c>ollama</c>.
    /// </summary>
    public required string Provider { get; init; }

    /// <summary>
    ///     Gets the model the host explicitly selected, or <see langword="null"/> when it selected none.
    /// </summary>
    public string? RequestedModelId { get; init; }

    /// <summary>
    ///     Gets the model that call-level provider or runtime evidence identified as answering, or
    ///     <see langword="null"/> when none did. Never filled from the request, a configured default, the
    ///     session selection, an earlier call or a catalog.
    /// </summary>
    public string? ModelId { get; init; }

    /// <summary>
    ///     Gets the revision or digest explicitly reported for the answering model call, or
    ///     <see langword="null"/>. A different or dated <see cref="ModelId"/> is not a version.
    /// </summary>
    public string? ModelVersion { get; init; }

    /// <summary>
    ///     Gets the model the runtime reported as selected for the session, or <see langword="null"/>.
    ///     This is not evidence of which model answered a call.
    /// </summary>
    public string? SessionSelectedModelId { get; init; }

    /// <summary>
    ///     Gets the version of the runtime obtained from its status or events, or <see langword="null"/>.
    /// </summary>
    public string? RuntimeVersion { get; init; }

    /// <summary>
    ///     Gets a separately identified catalog observation about the model, or <see langword="null"/>.
    /// </summary>
    public ProviderCatalogObservation? CatalogObservation { get; init; }

    /// <summary>
    ///     Gets the tokens the call consumed; explicitly not reported when the provider said nothing.
    /// </summary>
    public ProviderTokenUsage Usage { get; init; } = ProviderTokenUsage.NotReported;

    /// <summary>
    ///     Gets why the reply ended, exactly as the provider reported it (an unknown reason is preserved),
    ///     or <see langword="null"/> when none was reported.
    /// </summary>
    public ChatFinishReason? FinishReason { get; init; }

    /// <summary>
    ///     Gets when the call started, or <see langword="null"/> when the timing is unknown.
    /// </summary>
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>
    ///     Gets how long the call took, or <see langword="null"/> when the timing is unknown.
    /// </summary>
    public TimeSpan? Duration { get; init; }

    /// <summary>
    ///     Gets the caller's request snapshot, or <see langword="null"/> when the adapter records none.
    /// </summary>
    public ProviderCallOptions? RequestedOptions { get; init; }

    /// <summary>
    ///     Gets the settings the adapter put on the request, after any default it applied. This is what
    ///     was sent, not an independently reported backend configuration.
    /// </summary>
    public ProviderCallOptions? SentOptions { get; init; }

    /// <summary>
    ///     Gets the AI-credit ceiling configured when the session was created, or <see langword="null"/>
    ///     when AgentKit configured none (which does not mean unlimited). The ceiling is cumulative over
    ///     the session, including correction attempts.
    /// </summary>
    public double? ConfiguredSessionMaxAiCredits { get; init; }

    /// <summary>
    ///     Gets how structured output was enforced for the call.
    /// </summary>
    public StructuredOutputMode StructuredOutput { get; init; } = StructuredOutputMode.None;

    /// <summary>
    ///     Creates the metadata for an adapter that reports nothing about its calls.
    /// </summary>
    /// <param name="provider">The provider's name; <c>unknown</c> by default. Must not be blank.</param>
    /// <returns>A record with every optional fact explicitly not reported.</returns>
    /// <exception cref="ArgumentException"><paramref name="provider"/> is blank.</exception>
    public static ProviderCallMetadata Unreported(string provider = "unknown")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);

        return new ProviderCallMetadata { Provider = provider };
    }
}
