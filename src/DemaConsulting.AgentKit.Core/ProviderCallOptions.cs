using System.Collections.Frozen;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Core;

/// <summary>
///     A per-call option an adapter may or may not be able to honor.
/// </summary>
/// <remarks>
///     An adapter declares the options it honors through <see cref="ProviderCapabilities"/>; asking
///     for another is refused <em>before anything is sent</em> with a
///     <see cref="ProviderOptionNotSupportedException"/>, never silently ignored. The members may
///     grow in a later 0.x release.
/// </remarks>
public enum ProviderCallOption
{
    /// <summary>
    ///     A ceiling on the tokens the model may generate for the call.
    /// </summary>
    MaxOutputTokens,

    /// <summary>
    ///     The sampling temperature.
    /// </summary>
    Temperature,

    /// <summary>
    ///     A sampling seed, for a provider that can make a call repeatable.
    /// </summary>
    Seed,

    /// <summary>
    ///     A reply constrained to be a JSON value, with no schema.
    /// </summary>
    JsonResponse,

    /// <summary>
    ///     A reply constrained to a JSON schema by the provider itself (native enforcement).
    /// </summary>
    JsonSchemaResponse,

    /// <summary>
    ///     A ceiling on the tool-calling rounds the runtime may make for the call.
    /// </summary>
    MaxToolTurns,
}

/// <summary>
///     The options one call to a provider may carry.
/// </summary>
/// <remarks>
///     A whitelist request, not an unrestricted <see cref="ChatOptions"/>: tools and other settings stay
///     out of reach. Every member is optional; the default asks for nothing and needs no capability.
///     Because this is a record, <c>with</c> expressions bypass validation, so the one place options are
///     checked, <see cref="ProviderCapabilities.Prepare"/>, validates everything on every call and returns
///     a defensive snapshot.
/// </remarks>
public sealed record ProviderCallOptions
{
    /// <summary>
    ///     Gets the instance that asks for nothing.
    /// </summary>
    public static ProviderCallOptions Default { get; } = new();

    /// <summary>
    ///     Gets the ceiling on generated tokens, or <see langword="null"/> for the provider's own.
    /// </summary>
    public int? MaxOutputTokens { get; init; }

    /// <summary>
    ///     Gets the sampling temperature, or <see langword="null"/> for the provider's own.
    /// </summary>
    public float? Temperature { get; init; }

    /// <summary>
    ///     Gets the sampling seed, or <see langword="null"/> for none.
    /// </summary>
    public long? Seed { get; init; }

    /// <summary>
    ///     Gets the shape of the reply asked for. Free text by default.
    /// </summary>
    public ChatResponseFormat ResponseFormat { get; init; } = ChatResponseFormat.Text;

    /// <summary>
    ///     Gets the ceiling on tool-calling rounds, or <see langword="null"/> for the runtime's own.
    /// </summary>
    public int? MaxToolTurns { get; init; }
}

/// <summary>
///     The value limits a provider composition honors for the options it supports.
/// </summary>
/// <remarks>
///     A known fact about a configured backend, checked with the supported set before any session is
///     created. A value outside a limit is refused, never narrowed. Instances are immutable.
/// </remarks>
public sealed record ProviderOptionLimits
{
    /// <summary>
    ///     Gets the lowest seed accepted. The default is the lowest 64-bit value.
    /// </summary>
    public long MinSeed { get; init; } = long.MinValue;

    /// <summary>
    ///     Gets the highest seed accepted. The default is the highest 64-bit value.
    /// </summary>
    public long MaxSeed { get; init; } = long.MaxValue;

    /// <summary>
    ///     Gets the highest output-token ceiling accepted, or <see langword="null"/> for none known.
    /// </summary>
    public int? MaxOutputTokens { get; init; }

    /// <summary>
    ///     Gets the highest temperature accepted, or <see langword="null"/> for none known.
    /// </summary>
    public float? MaxTemperature { get; init; }
}

/// <summary>
///     The immutable capability profile of a configured provider composition: the per-call options it
///     honors and the limits on their values.
/// </summary>
/// <remarks>
///     A declaration about the configured backend and model, supplied by the host (or a provider-specific
///     helper) and enforced by <see cref="Prepare"/> <em>before any session is created</em>. Nothing is
///     inferred from a provider's name or a client's type. Instances are immutable and thread-safe.
/// </remarks>
public sealed class ProviderCapabilities
{
    /// <summary>
    ///     The schema name used when a JSON-schema format carries none.
    /// </summary>
    internal const string DefaultSchemaName = "response";

    /// <summary>
    ///     The longest schema name providers accept, in characters.
    /// </summary>
    internal const int MaxSchemaNameLength = 64;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ProviderCapabilities"/> class.
    /// </summary>
    /// <param name="provider">The provider's name, for messages and audit records. Must not be blank.</param>
    /// <param name="supported">The options the composition honors. Must not be <see langword="null"/>.</param>
    /// <param name="limits">The limits on their values, or <see langword="null"/> for none.</param>
    /// <exception cref="ArgumentException"><paramref name="provider"/> is blank.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="supported"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="limits"/> has a minimum seed above its maximum, a non-positive output-token
    ///     limit, or a temperature limit that is negative or not finite.
    /// </exception>
    public ProviderCapabilities(
        string provider,
        IEnumerable<ProviderCallOption> supported,
        ProviderOptionLimits? limits = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentNullException.ThrowIfNull(supported);

        limits ??= new ProviderOptionLimits();
        if (limits.MinSeed > limits.MaxSeed)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), limits.MinSeed, "MinSeed must not exceed MaxSeed.");
        }

        if (limits.MaxOutputTokens is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), limits.MaxOutputTokens, "MaxOutputTokens must be positive.");
        }

        if (limits.MaxTemperature is { } temperature && (!float.IsFinite(temperature) || temperature < 0f))
        {
            throw new ArgumentOutOfRangeException(nameof(limits), temperature, "MaxTemperature must be finite and not negative.");
        }

        Provider = provider;
        Supported = supported.ToFrozenSet();
        Limits = limits;
    }

    /// <summary>
    ///     Gets the provider's name.
    /// </summary>
    public string Provider { get; }

    /// <summary>
    ///     Gets the options the composition honors. The set is frozen.
    /// </summary>
    public IReadOnlySet<ProviderCallOption> Supported { get; }

    /// <summary>
    ///     Gets the limits on the values of the options it honors.
    /// </summary>
    public ProviderOptionLimits Limits { get; }

    /// <summary>
    ///     Creates the profile of a composition that honors no option; it still serves a plain call.
    /// </summary>
    /// <param name="provider">The provider's name. Must not be blank.</param>
    /// <returns>A profile with an empty supported set.</returns>
    /// <exception cref="ArgumentException"><paramref name="provider"/> is blank.</exception>
    public static ProviderCapabilities None(string provider) => new(provider, []);

    /// <summary>
    ///     Determines whether an option is honored.
    /// </summary>
    /// <param name="option">The option.</param>
    /// <returns><see langword="true"/> when the composition honors it.</returns>
    public bool Supports(ProviderCallOption option) => Supported.Contains(option);

    /// <summary>
    ///     Validates a call's options against this profile and returns the normalized snapshot to send.
    /// </summary>
    /// <remarks>
    ///     The single preparation boundary, with no I/O and no session. In order it validates each value;
    ///     validates the response format and clones its schema (so the source document may be disposed
    ///     afterwards), defaulting an unnamed schema to <c>response</c>; refuses an undeclared option; and
    ///     refuses a value beyond the declared limits (refused, never narrowed).
    /// </remarks>
    /// <param name="options">The call's options. Must not be <see langword="null"/>.</param>
    /// <returns>An independent, validated copy of <paramref name="options"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     A value is invalid or outside the declared limits: a non-positive token ceiling, a negative
    ///     or non-finite temperature, fewer than one tool turn, a null response format, a response format
    ///     that is neither <see cref="ChatResponseFormatText"/> nor <see cref="ChatResponseFormatJson"/>,
    ///     a schema that is
    ///     not a JSON object, a schema name outside <c>[A-Za-z0-9_-]{1,64}</c> (including a blank one),
    ///     or a seed, token ceiling or temperature beyond <see cref="Limits"/>.
    /// </exception>
    /// <exception cref="ProviderOptionNotSupportedException">
    ///     At least one requested option is not declared. Nothing was sent.
    /// </exception>
    public ProviderCallOptions Prepare(ProviderCallOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.MaxOutputTokens is <= 0)
        {
            throw OutOfRange(nameof(options.MaxOutputTokens), options.MaxOutputTokens, "Must be positive.");
        }

        if (options.Temperature is { } temperature && (!float.IsFinite(temperature) || temperature < 0f))
        {
            throw OutOfRange(nameof(options.Temperature), temperature, "Must be finite and not negative.");
        }

        if (options.MaxToolTurns is < 1)
        {
            throw OutOfRange(nameof(options.MaxToolTurns), options.MaxToolTurns, "Must be at least 1.");
        }

        var (format, formatOption) = CloneFormat(options.ResponseFormat);
        ProviderCallOption?[] asked =
        [
            options.MaxOutputTokens is null ? null : ProviderCallOption.MaxOutputTokens,
            options.Temperature is null ? null : ProviderCallOption.Temperature,
            options.Seed is null ? null : ProviderCallOption.Seed,
            formatOption,
            options.MaxToolTurns is null ? null : ProviderCallOption.MaxToolTurns,
        ];
        var unsupported = asked.OfType<ProviderCallOption>().Where(option => !Supported.Contains(option)).ToArray();
        if (unsupported.Length > 0)
        {
            throw new ProviderOptionNotSupportedException(Provider, unsupported);
        }

        if (options.Seed is { } seed && (seed < Limits.MinSeed || seed > Limits.MaxSeed))
        {
            throw OutOfRange(
                nameof(options.Seed),
                seed,
                $"Provider '{Provider}' accepts a seed from {Limits.MinSeed} to {Limits.MaxSeed}; it is refused, never narrowed.");
        }

        if (options.MaxOutputTokens > Limits.MaxOutputTokens)
        {
            throw OutOfRange(
                nameof(options.MaxOutputTokens),
                options.MaxOutputTokens,
                $"Provider '{Provider}' accepts at most {Limits.MaxOutputTokens} output tokens.");
        }

        if (options.Temperature > Limits.MaxTemperature)
        {
            throw OutOfRange(
                nameof(options.Temperature),
                options.Temperature,
                $"Provider '{Provider}' accepts a temperature of at most {Limits.MaxTemperature}.");
        }

        return options with { ResponseFormat = format };
    }

    /// <summary>
    ///     Reports whether a schema name is one providers accept: 1 to 64 ASCII letters, digits,
    ///     underscores or hyphens.
    /// </summary>
    /// <param name="name">The name, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the name is acceptable.</returns>
    internal static bool IsValidSchemaName(string? name) =>
        name is { Length: > 0 and <= MaxSchemaNameLength }
        && name.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-');

    /// <summary>
    ///     Validates a response format and returns an independent copy of it.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <returns>The copy and the option it needs, or <see langword="null"/> for free text.</returns>
    private static (ChatResponseFormat Format, ProviderCallOption? Option) CloneFormat(ChatResponseFormat? format)
    {
        switch (format)
        {
            case null:
                throw OutOfRange(nameof(ProviderCallOptions.ResponseFormat), "null", "Must not be null.");

            case ChatResponseFormatJson { Schema: null } json:
                return (json, ProviderCallOption.JsonResponse);

            case ChatResponseFormatJson { Schema: { } schema } json:
                var name = json.SchemaName ?? DefaultSchemaName;
                if (!IsValidSchemaName(name))
                {
                    throw OutOfRange(
                        nameof(ProviderCallOptions.ResponseFormat),
                        name,
                        "A JSON schema needs a name of 1 to 64 characters from letters, digits, underscores and hyphens.");
                }

                if (schema.ValueKind != JsonValueKind.Object)
                {
                    throw OutOfRange(nameof(ProviderCallOptions.ResponseFormat), schema.ValueKind, "A JSON schema must be a JSON object.");
                }

                return (ChatResponseFormat.ForJsonSchema(schema.Clone(), name, json.SchemaDescription), ProviderCallOption.JsonSchemaResponse);

            case ChatResponseFormatText:
                return (format, null);

            default:
                throw OutOfRange(
                    nameof(ProviderCallOptions.ResponseFormat),
                    format.GetType().Name,
                    "Only text and JSON response formats are supported.");
        }
    }

    /// <summary>
    ///     Builds the exception for an option outside its range, naming the option.
    /// </summary>
    /// <param name="option">The option's name.</param>
    /// <param name="value">The offending value.</param>
    /// <param name="message">What the option must satisfy.</param>
    /// <returns>The exception to throw.</returns>
    private static ArgumentOutOfRangeException OutOfRange(string option, object? value, string message) =>
        new(option, value, message);
}

/// <summary>
///     Thrown, before anything is sent, when a call asks for an option the provider composition does not
///     honor.
/// </summary>
/// <remarks>
///     Nothing was sent when this is thrown, so the call can be retried without the option, or against a
///     composition that honors it, with no effect to undo.
/// </remarks>
public sealed class ProviderOptionNotSupportedException : NotSupportedException
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ProviderOptionNotSupportedException"/> class.
    /// </summary>
    /// <param name="provider">The provider's name. Must not be blank.</param>
    /// <param name="options">The unsupported options. Must not be <see langword="null"/> or empty.</param>
    /// <exception cref="ArgumentException"><paramref name="provider"/> is blank or <paramref name="options"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public ProviderOptionNotSupportedException(string provider, IReadOnlyList<ProviderCallOption> options)
        : base(BuildMessage(provider, options))
    {
        Provider = provider;
        Options = Array.AsReadOnly([.. options]);
    }

    /// <summary>
    ///     Gets the provider's name.
    /// </summary>
    public string Provider { get; }

    /// <summary>
    ///     Gets the options the provider does not honor.
    /// </summary>
    public IReadOnlyList<ProviderCallOption> Options { get; }

    /// <summary>
    ///     Composes the message from the provider and the option names only.
    /// </summary>
    /// <param name="provider">The provider's name.</param>
    /// <param name="options">The unsupported options.</param>
    /// <returns>The message.</returns>
    private static string BuildMessage(string provider, IReadOnlyList<ProviderCallOption> options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentNullException.ThrowIfNull(options);

        if (options.Count == 0)
        {
            throw new ArgumentException("At least one option is required.", nameof(options));
        }

        return $"The provider '{provider}' does not support the requested option(s): "
            + $"{string.Join(", ", options)}. Nothing was sent; remove the option(s) or use a provider that "
            + "supports them.";
    }
}
