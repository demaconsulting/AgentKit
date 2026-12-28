namespace DemaConsulting.AgentKit.Core;

/// <summary>
///     The tokens one call consumed, with each figure explicitly reported or not.
/// </summary>
/// <remarks>
///     <para>
///     A provider may report neither, one or both figures. A missing figure is <see langword="null"/>
///     rather than zero, because "the provider did not say" and "none were used" are different
///     facts and an audit record must not conflate them.
///     </para>
///     <para>
///     For a call that makes several requests - a tool-using turn - the figures are the turn's total
///     across all of them.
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
///     Why a call's reply ended.
/// </summary>
public enum ProviderFinishReason
{
    /// <summary>
    ///     The provider reported no finish reason.
    /// </summary>
    NotReported,

    /// <summary>
    ///     The model finished naturally.
    /// </summary>
    Stop,

    /// <summary>
    ///     The reply was cut off by a length limit; it may be incomplete.
    /// </summary>
    Length,

    /// <summary>
    ///     The provider's content filter stopped the reply.
    /// </summary>
    ContentFilter,

    /// <summary>
    ///     The model stopped to call tools.
    /// </summary>
    ToolCalls,

    /// <summary>
    ///     The provider reported an error.
    /// </summary>
    Error,

    /// <summary>
    ///     A reason this enumeration has no member for; see
    ///     <see cref="ProviderCallMetadata.RawFinishReason"/>.
    /// </summary>
    Other,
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
    ///     The provider was asked to enforce the schema itself (a JSON-schema response format), and
    ///     the reply was validated by this library as well.
    /// </summary>
    Native,
}

/// <summary>
///     What one call to a provider did, recorded so it can be audited.
/// </summary>
/// <remarks>
///     <para>
///     Every adapter fills in what its provider reveals and leaves the rest as an explicit
///     <em>not reported</em>: a <see langword="null"/> identifier, <see cref="ProviderTokenUsage.NotReported"/>
///     or <see cref="ProviderFinishReason.NotReported"/>. Nothing is estimated or defaulted to look
///     plausible, so an auditor can tell what the provider said from what it did not.
///     </para>
///     <para>
///     The record deliberately carries no message text, no input and no reply: it describes the
///     call, not its content, so it can be logged without carrying untrusted text with it.
///     </para>
///     <para>
///     The API is 0.x; members may be added in a later 0.x release.
///     </para>
/// </remarks>
public sealed record ProviderCallMetadata
{
    /// <summary>
    ///     The key under which a chat-client decorator stamps the model version (for example an
    ///     image digest) on <c>ChatResponse.AdditionalProperties</c>, for an adapter to report.
    /// </summary>
    public const string ModelVersionKey = "agentkit.model_version";

    /// <summary>
    ///     Gets the provider that served the call, such as <c>ollama</c> or <c>github-copilot</c>.
    /// </summary>
    public required string Provider { get; init; }

    /// <summary>
    ///     Gets the model that actually served the call, or <see langword="null"/> when the provider
    ///     did not say.
    /// </summary>
    public string? ModelId { get; init; }

    /// <summary>
    ///     Gets the model's version or digest where the provider reveals one, or
    ///     <see langword="null"/> when it does not.
    /// </summary>
    public string? ModelVersion { get; init; }

    /// <summary>
    ///     Gets the version of the runtime that served the call (the Copilot runtime), or
    ///     <see langword="null"/> when there is none or it is unknown.
    /// </summary>
    public string? RuntimeVersion { get; init; }

    /// <summary>
    ///     Gets the tokens the call consumed; explicitly not reported when the provider said nothing.
    /// </summary>
    public ProviderTokenUsage Usage { get; init; } = ProviderTokenUsage.NotReported;

    /// <summary>
    ///     Gets why the reply ended.
    /// </summary>
    public ProviderFinishReason FinishReason { get; init; } = ProviderFinishReason.NotReported;

    /// <summary>
    ///     Gets the provider's own finish-reason string when <see cref="FinishReason"/> is
    ///     <see cref="ProviderFinishReason.Other"/>, or <see langword="null"/>.
    /// </summary>
    public string? RawFinishReason { get; init; }

    /// <summary>
    ///     Gets when the call started.
    /// </summary>
    public DateTimeOffset StartedAt { get; init; }

    /// <summary>
    ///     Gets how long the call took.
    /// </summary>
    public TimeSpan Duration { get; init; }

    /// <summary>
    ///     Gets the options the call actually ran with, after any default the adapter applied.
    /// </summary>
    public ProviderCallOptions EffectiveOptions { get; init; } = ProviderCallOptions.Default;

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
