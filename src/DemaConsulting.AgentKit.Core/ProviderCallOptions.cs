using System.Collections.Frozen;
using System.Text.Json;

namespace DemaConsulting.AgentKit.Core;

/// <summary>
///     A per-call option an adapter may or may not be able to honor.
/// </summary>
/// <remarks>
///     <para>
///     Each member names one thing a caller can ask of a single call. An adapter declares the ones
///     it honors through <see cref="ProviderCapabilities"/>; asking for one it did not declare is
///     refused <em>before anything is sent</em> with a <see cref="ProviderOptionNotSupportedException"/>.
///     An option is never silently ignored, because a caller who asked for a seed, a token ceiling or
///     a response shape and was not told it was dropped would be auditing a call that did not happen
///     the way it was recorded.
///     </para>
///     <para>
///     The library's API is 0.x. The members of this enumeration may grow or change in a later 0.x
///     release; nothing here is a stable 1.0 contract.
///     </para>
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

    /// <summary>
    ///     A ceiling on the AI credits the call may consume.
    /// </summary>
    MaxAiCredits,
}

/// <summary>
///     The kind of reply a call asks the model to produce.
/// </summary>
public enum ProviderResponseFormatKind
{
    /// <summary>
    ///     Free text; the provider's default and not an option an adapter must declare.
    /// </summary>
    Text,

    /// <summary>
    ///     A JSON value with no schema.
    /// </summary>
    Json,

    /// <summary>
    ///     A JSON value matching a schema.
    /// </summary>
    JsonSchema,
}

/// <summary>
///     The shape of the reply a call asks for: free text, JSON, or JSON matching a schema.
/// </summary>
/// <remarks>
///     Obtain an instance from <see cref="Text"/>, <see cref="Json"/> or
///     <see cref="JsonSchema(string, JsonElement, string?, bool)"/>. Only the schema form carries
///     data, through <see cref="JsonSchemaFormat"/>.
/// </remarks>
public abstract record ProviderResponseFormat
{
    /// <summary>
    ///     The single shared free-text format.
    /// </summary>
    private static readonly ProviderResponseFormat TextFormat = new PlainFormat(ProviderResponseFormatKind.Text);

    /// <summary>
    ///     The single shared plain-JSON format.
    /// </summary>
    private static readonly ProviderResponseFormat JsonFormat = new PlainFormat(ProviderResponseFormatKind.Json);

    /// <summary>
    ///     The longest schema name providers accept, in characters.
    /// </summary>
    internal const int MaxSchemaNameLength = 64;

    /// <summary>
    ///     The rule a schema name must satisfy, stated for the exception that refuses one.
    /// </summary>
    internal const string SchemaNameRule =
        "A JSON schema format needs a name of 1 to 64 characters from letters, digits, underscores and hyphens ([A-Za-z0-9_-]).";

    /// <summary>
    ///     Initializes a new instance of the <see cref="ProviderResponseFormat"/> class.
    /// </summary>
    /// <remarks>
    ///     Not public: the set of formats is closed so an adapter can handle every one of them.
    /// </remarks>
    private protected ProviderResponseFormat()
    {
    }

    /// <summary>
    ///     Gets the kind of reply asked for.
    /// </summary>
    public abstract ProviderResponseFormatKind Kind { get; }

    /// <summary>
    ///     Gets the free-text format, the default.
    /// </summary>
    public static ProviderResponseFormat Text => TextFormat;

    /// <summary>
    ///     Gets the plain-JSON format, which asks the provider for a JSON value and nothing more.
    /// </summary>
    public static ProviderResponseFormat Json => JsonFormat;

    /// <summary>
    ///     Creates a format asking the provider to constrain the reply to a JSON schema.
    /// </summary>
    /// <param name="name">
    ///     The schema name. Must not be blank, and must be 1 to 64
    ///     characters of letters, digits, underscores and hyphens (<c>[A-Za-z0-9_-]</c>), the alphabet
    ///     and length providers accept.
    /// </param>
    /// <param name="schema">The JSON schema. Must be a JSON object.</param>
    /// <param name="description">What the schema describes, or <see langword="null"/>.</param>
    /// <param name="strict">Whether the provider should enforce the schema strictly.</param>
    /// <returns>The format.</returns>
    /// <exception cref="ArgumentException">
    ///     <paramref name="name"/> is blank, contains a character outside <c>[A-Za-z0-9_-]</c> or is
    ///     longer than 64 characters, or <paramref name="schema"/> is not a
    ///     JSON object.
    /// </exception>
    public static ProviderResponseFormat JsonSchema(
        string name,
        JsonElement schema,
        string? description = null,
        bool strict = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (!IsValidSchemaName(name))
        {
            throw new ArgumentException(SchemaNameRule, nameof(name));
        }

        if (schema.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("The schema must be a JSON object.", nameof(schema));
        }

        return new JsonSchemaFormat(name, schema.Clone(), description, strict);
    }

    /// <summary>
    ///     Reports whether a schema name is one providers accept: 1 to 64 characters, each an ASCII letter,
    ///     digit, underscore or hyphen, the same alphabet and length <c>StructuredOutputSchema</c> sanitizes to.
    /// </summary>
    /// <param name="name">The name, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the name is acceptable.</returns>
    internal static bool IsValidSchemaName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxSchemaNameLength)
        {
            return false;
        }

        foreach (var c in name)
        {
            if (!(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     A format that carries no data.
    /// </summary>
    private sealed record PlainFormat : ProviderResponseFormat
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="PlainFormat"/> record.
        /// </summary>
        /// <param name="kind">The kind, either text or plain JSON.</param>
        public PlainFormat(ProviderResponseFormatKind kind) => Kind = kind;

        /// <inheritdoc/>
        public override ProviderResponseFormatKind Kind { get; }
    }

    /// <summary>
    ///     A reply constrained to a JSON schema.
    /// </summary>
    /// <param name="Name">The schema name.</param>
    /// <param name="Schema">The JSON schema.</param>
    /// <param name="Description">What the schema describes, or <see langword="null"/>.</param>
    /// <param name="Strict">Whether the provider should enforce the schema strictly.</param>
    public sealed record JsonSchemaFormat(string Name, JsonElement Schema, string? Description, bool Strict)
        : ProviderResponseFormat
    {
        /// <inheritdoc/>
        public override ProviderResponseFormatKind Kind => ProviderResponseFormatKind.JsonSchema;
    }
}

/// <summary>
///     The options one call to a provider may carry.
/// </summary>
/// <remarks>
///     <para>
///     Every member is optional; the default instance asks for nothing and so needs no capability
///     from any adapter. An adapter refuses an option it did not declare
///     (<see cref="ProviderCapabilities.ThrowIfUnsupported"/>) before sending, and reports the
///     options it actually applied on the turn (<see cref="ProviderCallMetadata.EffectiveOptions"/>).
///     </para>
///     <para>
///     Because this is a record, <c>with</c> expressions bypass property validation; an adapter
///     therefore calls <see cref="Validate"/> on every call.
///     </para>
///     <para>
///     Instances are immutable and safe for concurrent use.
///     </para>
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
    public ProviderResponseFormat ResponseFormat { get; init; } = ProviderResponseFormat.Text;

    /// <summary>
    ///     Gets the ceiling on tool-calling rounds, or <see langword="null"/> for the runtime's own.
    /// </summary>
    public int? MaxToolTurns { get; init; }

    /// <summary>
    ///     Gets the ceiling on AI credits for the call, or <see langword="null"/> for none.
    /// </summary>
    /// <remarks>
    ///     Honored only by a provider whose request carries a ceiling. A provider whose ceiling belongs to
    ///     the session rather than the request (Copilot) does not declare it, so setting it there is refused
    ///     with <see cref="ProviderOptionNotSupportedException"/> before any session is created or anything
    ///     is sent; that provider takes the ceiling once, when its session is created, and reports it in the
    ///     <see cref="ProviderCallMetadata.EffectiveOptions"/> of every call.
    /// </remarks>
    public double? MaxAiCredits { get; init; }

    /// <summary>
    ///     Gets the options this instance sets, in declaration order.
    /// </summary>
    /// <remarks>
    ///     Free text is the default shape and is not an option; asking for it needs no capability.
    /// </remarks>
    public IReadOnlyList<ProviderCallOption> Requested
    {
        get
        {
            var requested = new List<ProviderCallOption>(capacity: 4);

            if (MaxOutputTokens is not null)
            {
                requested.Add(ProviderCallOption.MaxOutputTokens);
            }

            if (Temperature is not null)
            {
                requested.Add(ProviderCallOption.Temperature);
            }

            if (Seed is not null)
            {
                requested.Add(ProviderCallOption.Seed);
            }

            switch (ResponseFormat?.Kind)
            {
                case ProviderResponseFormatKind.Json:
                    requested.Add(ProviderCallOption.JsonResponse);
                    break;
                case ProviderResponseFormatKind.JsonSchema:
                    requested.Add(ProviderCallOption.JsonSchemaResponse);
                    break;
                default:
                    break;
            }

            if (MaxToolTurns is not null)
            {
                requested.Add(ProviderCallOption.MaxToolTurns);
            }

            if (MaxAiCredits is not null)
            {
                requested.Add(ProviderCallOption.MaxAiCredits);
            }

            return requested;
        }
    }

    /// <summary>
    ///     Checks every set option is within the range it is defined for.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     A numeric option is outside its range: <see cref="MaxOutputTokens"/> not positive,
    ///     <see cref="Temperature"/> negative or not finite, <see cref="MaxToolTurns"/> below one, or
    ///     <see cref="MaxAiCredits"/> not positive or not finite, <see cref="ResponseFormat"/> is null, or
    ///     a JSON-schema <see cref="ResponseFormat"/> has a blank name, a name outside the provider alphabet
    ///     <c>[A-Za-z0-9_-]</c> or longer than 64 characters, or a schema that is not a JSON
    ///     object (reachable by constructing <see cref="ProviderResponseFormat.JsonSchemaFormat"/>
    ///     directly or with a <c>with</c> expression, bypassing <see cref="ProviderResponseFormat.JsonSchema"/>).
    /// </exception>
    public void Validate()
    {
        if (ResponseFormat is null)
        {
            throw OutOfRange(nameof(ResponseFormat), "null", "Must not be null.");
        }

        // The factory method enforces these, but the concrete record is public and a with expression
        // bypasses any constructor, so the same invariants are checked here, before any session exists.
        if (ResponseFormat is ProviderResponseFormat.JsonSchemaFormat schema)
        {
            if (string.IsNullOrWhiteSpace(schema.Name))
            {
                throw OutOfRange(nameof(ResponseFormat), schema.Name ?? "null", "A JSON schema format needs a name that is not blank.");
            }

            if (!ProviderResponseFormat.IsValidSchemaName(schema.Name))
            {
                throw OutOfRange(nameof(ResponseFormat), schema.Name ?? "null", string.IsNullOrWhiteSpace(schema.Name)
                    ? "A JSON schema format needs a name that is not blank."
                    : ProviderResponseFormat.SchemaNameRule);
            }

            if (schema.Schema.ValueKind != JsonValueKind.Object)
            {
                throw OutOfRange(nameof(ResponseFormat), schema.Schema.ValueKind, "A JSON schema format needs a schema that is a JSON object.");
            }
        }

        if (MaxOutputTokens is { } tokens && tokens <= 0)
        {
            throw OutOfRange(nameof(MaxOutputTokens), tokens, "Must be positive.");
        }

        if (Temperature is { } temperature && (!float.IsFinite(temperature) || temperature < 0f))
        {
            throw OutOfRange(nameof(Temperature), temperature, "Must be finite and not negative.");
        }

        if (MaxToolTurns is { } turns && turns < 1)
        {
            throw OutOfRange(nameof(MaxToolTurns), turns, "Must be at least 1.");
        }

        if (MaxAiCredits is { } credits && (!double.IsFinite(credits) || credits <= 0d))
        {
            throw OutOfRange(nameof(MaxAiCredits), credits, "Must be finite and positive.");
        }
    }
    /// <summary>
    ///     Builds the exception for an option outside its range, naming the option.
    /// </summary>
    /// <param name="option">The option's name.</param>
    /// <param name="value">The offending value.</param>
    /// <param name="message">What the option must satisfy.</param>
    /// <returns>The exception to throw.</returns>
    private static ArgumentOutOfRangeException OutOfRange(string option, object value, string message) =>
        new(option, value, message);
}

/// <summary>
///     The per-call options one adapter honors.
/// </summary>
/// <remarks>
///     <para>
///     A session reports its capabilities through <see cref="IProviderSession.Capabilities"/>. The
///     declaration is what makes "fail before sending" possible: the caller's options are checked
///     against it, and any option outside it is refused, never ignored.
///     </para>
///     <para>
///     Instances are immutable and safe for concurrent use.
///     </para>
/// </remarks>
public sealed class ProviderCapabilities
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ProviderCapabilities"/> class.
    /// </summary>
    /// <param name="provider">The provider's name, for messages and audit records. Must not be blank.</param>
    /// <param name="supported">The options the adapter honors. Must not be <see langword="null"/>.</param>
    /// <param name="limits">
    ///     The value limits of the options it honors, or <see langword="null"/> for none beyond each
    ///     option's own range.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="provider"/> is blank.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="supported"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="limits"/> has a minimum seed above its maximum, or a minimum of AI credits
    ///     that is negative or not finite.
    /// </exception>
    public ProviderCapabilities(
        string provider,
        IEnumerable<ProviderCallOption> supported,
        ProviderOptionLimits? limits = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentNullException.ThrowIfNull(supported);

        limits ??= ProviderOptionLimits.None;
        if (limits.MinSeed > limits.MaxSeed)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), limits.MinSeed, "MinSeed must not exceed MaxSeed.");
        }

        if (!double.IsFinite(limits.MinAiCredits) || limits.MinAiCredits < 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(limits),
                limits.MinAiCredits,
                "MinAiCredits must be finite and not negative.");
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
    ///     Gets the options the adapter honors.
    /// </summary>
    public IReadOnlySet<ProviderCallOption> Supported { get; }

    /// <summary>
    ///     Gets the value limits of the options the adapter honors.
    /// </summary>
    public ProviderOptionLimits Limits { get; }

    /// <summary>
    ///     Creates the declaration of an adapter that honors no option.
    /// </summary>
    /// <param name="provider">The provider's name. Must not be blank.</param>
    /// <returns>A declaration with an empty supported set.</returns>
    /// <exception cref="ArgumentException"><paramref name="provider"/> is blank.</exception>
    public static ProviderCapabilities None(string provider) => new(provider, []);

    /// <summary>
    ///     Determines whether an option is honored.
    /// </summary>
    /// <param name="option">The option.</param>
    /// <returns><see langword="true"/> when the adapter honors it.</returns>
    public bool Supports(ProviderCallOption option) => Supported.Contains(option);

    /// <summary>
    ///     Lists the options a call asks for that this adapter does not honor.
    /// </summary>
    /// <param name="options">The call's options. Must not be <see langword="null"/>.</param>
    /// <returns>The unsupported options, in declaration order; empty when every one is honored.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public IReadOnlyList<ProviderCallOption> Unsupported(ProviderCallOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return [.. options.Requested.Where(option => !Supported.Contains(option))];
    }

    /// <summary>
    ///     Refuses a call asking for an option this adapter does not honor, or for a value outside
    ///     the range it honors.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Undeclared options are refused first. The declared ones are then checked against
    ///     <see cref="Limits"/>; a value is refused, never narrowed to fit.
    ///     </para>
    ///     <para>
    ///     The message names the provider, the options and, for a limit, the bounds. The
    ///     <see cref="ArgumentOutOfRangeException"/> for a limit carries the offending value as its
    ///     actual value, as <see cref="ProviderCallOptions.Validate"/> does.
    ///     </para>
    /// </remarks>
    /// <param name="options">The call's options. Must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ProviderOptionNotSupportedException">
    ///     At least one requested option is not honored.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     A requested value is outside the range the adapter honors: a seed beyond
    ///     <see cref="ProviderOptionLimits.MinSeed"/> and <see cref="ProviderOptionLimits.MaxSeed"/>,
    ///     or an AI-credit ceiling below <see cref="ProviderOptionLimits.MinAiCredits"/>.
    /// </exception>
    public void ThrowIfUnsupported(ProviderCallOptions options)
    {
        var unsupported = Unsupported(options);
        if (unsupported.Count > 0)
        {
            throw new ProviderOptionNotSupportedException(Provider, unsupported);
        }

        if (options.Seed is { } seed && (seed < Limits.MinSeed || seed > Limits.MaxSeed))
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                seed,
                $"The provider '{Provider}' accepts a Seed from {Limits.MinSeed} to {Limits.MaxSeed}. "
                + "Nothing was sent; the seed is refused, never narrowed.");
        }

        if (options.MaxAiCredits is { } credits && credits < Limits.MinAiCredits)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                credits,
                $"The provider '{Provider}' accepts a MaxAiCredits of at least {Limits.MinAiCredits:0.##}. "
                + "Nothing was sent.");
        }
    }
}

/// <summary>
///     The value limits an adapter honors for the options it supports.
/// </summary>
/// <remarks>
///     <para>
///     A limit is a statically known fact about a provider (a seed that is a 32-bit integer, a
///     minimum AI-credit ceiling), so it is checked together with the supported set, before any
///     session is created. A value outside a limit is refused, never narrowed.
///     </para>
///     <para>
///     Instances are immutable and safe for concurrent use.
///     </para>
/// </remarks>
public sealed record ProviderOptionLimits
{
    /// <summary>
    ///     Gets the instance that limits nothing beyond each option's own range.
    /// </summary>
    public static ProviderOptionLimits None { get; } = new();

    /// <summary>
    ///     Gets the lowest seed the provider accepts. The default is the lowest 64-bit value.
    /// </summary>
    public long MinSeed { get; init; } = long.MinValue;

    /// <summary>
    ///     Gets the highest seed the provider accepts. The default is the highest 64-bit value.
    /// </summary>
    public long MaxSeed { get; init; } = long.MaxValue;

    /// <summary>
    ///     Gets the lowest AI-credit ceiling the provider accepts. The default is zero.
    /// </summary>
    public double MinAiCredits { get; init; }
}

/// <summary>
///     Thrown, before anything is sent, when a call asks for an option the provider adapter does not
///     honor.
/// </summary>
/// <remarks>
///     Nothing was sent to the provider when this is thrown, so the call can be retried without the
///     option, or against an adapter that honors it, with no effect to undo.
/// </remarks>
public sealed class ProviderOptionNotSupportedException : NotSupportedException
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ProviderOptionNotSupportedException"/> class.
    /// </summary>
    /// <param name="provider">The provider's name. Must not be blank.</param>
    /// <param name="options">The unsupported options. Must not be <see langword="null"/> or empty.</param>
    /// <exception cref="ArgumentException">
    ///     <paramref name="provider"/> is blank or <paramref name="options"/> is empty.
    /// </exception>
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
