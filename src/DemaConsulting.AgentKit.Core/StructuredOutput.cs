using System.Text.Json;

namespace DemaConsulting.AgentKit.Core;

/// <summary>
///     How structured output is enforced for a call.
/// </summary>
public enum StructuredOutputPreference
{
    /// <summary>
    ///     Ask the provider to enforce the schema natively when the adapter supports it, and state
    ///     the schema in the instructions otherwise. Either way the reply is validated here.
    /// </summary>
    Auto,

    /// <summary>
    ///     Require native enforcement; fail before sending when the adapter cannot do it.
    /// </summary>
    Native,

    /// <summary>
    ///     Always state the schema in the instructions and validate the reply here, even when the
    ///     provider could enforce it natively.
    /// </summary>
    Prompt,
}

/// <summary>
///     The kind of problem found in a structured reply.
/// </summary>
public enum StructuredOutputErrorKind
{
    /// <summary>
    ///     The reply is empty or is not valid JSON.
    /// </summary>
    InvalidJson,

    /// <summary>
    ///     A property the schema requires is absent.
    /// </summary>
    MissingProperty,

    /// <summary>
    ///     The reply carries a property the schema does not declare.
    /// </summary>
    UnexpectedProperty,

    /// <summary>
    ///     A value has the wrong JSON type, or cannot be read as the expected type.
    /// </summary>
    WrongType,

    /// <summary>
    ///     A value is not one of the allowed (enumerated) values.
    /// </summary>
    NotAllowedValue,

    /// <summary>
    ///     A value is null where the schema does not allow null.
    /// </summary>
    NullNotAllowed,

    /// <summary>
    ///     The caller's own validator rejected the value.
    /// </summary>
    BusinessRule,
}

/// <summary>
///     One problem found in a structured reply, located and described without quoting the reply.
/// </summary>
/// <remarks>
///     <para>
///     <b>The message never contains text from the reply or the input.</b> It is a fixed template
///     filled with names taken from the schema (property names, allowed enumerated values, type
///     names) so it can be shown back to the model without relaying anything an attacker wrote.
///     The one exception is <see cref="StructuredOutputErrorKind.BusinessRule"/>, whose message
///     comes from the caller's own validator and is the caller's responsibility.
///     </para>
/// </remarks>
/// <param name="Kind">The kind of problem.</param>
/// <param name="Path">
///     Where the problem is, as a JSON path such as <c>$.items[2].name</c>. <c>$</c> is the root.
/// </param>
/// <param name="Line">The one-based line of the problem in the reply, or <see langword="null"/> when it has none.</param>
/// <param name="Position">The one-based position within the line, or <see langword="null"/> when it has none.</param>
/// <param name="Message">What is wrong and what was expected.</param>
public sealed record StructuredOutputError(
    StructuredOutputErrorKind Kind,
    string Path,
    int? Line,
    int? Position,
    string Message)
{
    /// <summary>
    ///     Formats the error as the short, single-line text used in a correction message.
    /// </summary>
    /// <returns>The path, the location when there is one, and the message.</returns>
    public string ToDisplayString() =>
        Line is { } line && Position is { } position
            ? $"{Path} (line {line}, position {position}): {Message}"
            : $"{Path}: {Message}";
}

/// <summary>
///     One reply from the model during a structured call, with how it was judged.
/// </summary>
/// <remarks>
///     Every attempt is recorded, valid or not, so an auditor can see what the model said, what was
///     wrong with it and what the call cost. The text is the model's raw reply and may contain
///     anything the input made it say: treat it as untrusted.
/// </remarks>
/// <param name="Index">The zero-based attempt number; zero is the first reply.</param>
/// <param name="Text">The model's raw reply.</param>
/// <param name="Metadata">What the call for this attempt did.</param>
/// <param name="Errors">What was wrong with the reply; empty when it was valid.</param>
public sealed record StructuredAttempt(
    int Index,
    string Text,
    ProviderCallMetadata Metadata,
    IReadOnlyList<StructuredOutputError> Errors)
{
    /// <summary>
    ///     Gets a value indicating whether the reply was valid.
    /// </summary>
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
///     What a structured completion produced.
/// </summary>
/// <typeparam name="T">The type the reply was read as.</typeparam>
/// <param name="Value">The validated value.</param>
/// <param name="Text">The reply the value was read from.</param>
/// <param name="Metadata">The metadata of the call that produced the valid reply.</param>
/// <param name="Attempts">
///     Every attempt, in order, ending with the valid one. One entry means the first reply was valid.
/// </param>
public sealed record CompletionResult<T>(
    T Value,
    string Text,
    ProviderCallMetadata Metadata,
    IReadOnlyList<StructuredAttempt> Attempts);

/// <summary>
///     Options for a structured completion.
/// </summary>
/// <typeparam name="T">The type the reply is read as.</typeparam>
public sealed class StructuredOutputOptions<T>
{
    /// <summary>
    ///     The most corrections a call may ask for.
    /// </summary>
    public const int MaxCorrectionsLimit = 10;

    /// <summary>
    ///     The correction count, kept private so the setter can validate it.
    /// </summary>
    private readonly int _maxCorrections = 2;

    /// <summary>
    ///     Gets the number of times the model may be asked to correct an invalid reply, in the same
    ///     session. Zero means the first reply must be valid. Defaults to 2; at most
    ///     <see cref="MaxCorrectionsLimit"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0 to <see cref="MaxCorrectionsLimit"/>.</exception>
    public int MaxCorrections
    {
        get => _maxCorrections;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxCorrectionsLimit);
            _maxCorrections = value;
        }
    }

    /// <summary>
    ///     Gets how the schema is enforced. <see cref="StructuredOutputPreference.Auto"/> by default.
    /// </summary>
    public StructuredOutputPreference Preference { get; init; } = StructuredOutputPreference.Auto;

    /// <summary>
    ///     Gets an optional business-rule check, run on a reply that is already structurally valid.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Return one string per problem, or nothing when the value is acceptable. Each string is
    ///     shown to the model in the correction message (capped in length and count), so it is
    ///     <b>your responsibility</b> that it contains no text taken from the reply or the input:
    ///     describe the rule, not the offending value.
    ///     </para>
    /// </remarks>
    public Func<T, IEnumerable<string>>? Validate { get; init; }

    /// <summary>
    ///     Gets the serializer options used to read the reply and to derive the schema, or
    ///     <see langword="null"/> for the defaults. They are copied: strict settings (unmapped
    ///     members are errors, required properties and nullable annotations are enforced, names are
    ///     case-sensitive, enumerations are strings) are applied to the copy and the original is
    ///     never changed.
    /// </summary>
    public JsonSerializerOptions? SerializerOptions { get; init; }

    /// <summary>
    ///     Gets the schema name sent to the provider, or <see langword="null"/> to use the type's
    ///     name. Letters, digits, underscores and hyphens only; anything else is replaced.
    /// </summary>
    public string? SchemaName { get; init; }
}

/// <summary>
///     Thrown when the model did not produce a valid structured reply within the allowed attempts.
/// </summary>
/// <remarks>
///     <para>
///     <b>The message is fixed text with counts only</b>: it never contains the reply or the input,
///     so it is safe to log and to show. The replies themselves, and what was wrong with each, are in
///     <see cref="Attempts"/> for audit; treat those texts as untrusted.
///     </para>
///     <para>
///     The API is 0.x; members may be added in a later 0.x release.
///     </para>
/// </remarks>
public sealed class StructuredOutputException : InvalidOperationException
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="StructuredOutputException"/> class.
    /// </summary>
    /// <param name="attempts">Every attempt made, in order. Must not be empty.</param>
    internal StructuredOutputException(IReadOnlyList<StructuredAttempt> attempts)
        : base(BuildMessage(attempts))
    {
        Attempts = Array.AsReadOnly([.. attempts]);
        FinalErrors = attempts[^1].Errors;
    }

    /// <summary>
    ///     Gets every attempt made, in order, each with its raw reply, metadata and errors. The
    ///     texts are untrusted.
    /// </summary>
    public IReadOnlyList<StructuredAttempt> Attempts { get; }

    /// <summary>
    ///     Gets the errors of the last attempt.
    /// </summary>
    public IReadOnlyList<StructuredOutputError> FinalErrors { get; }

    /// <summary>
    ///     Composes the fixed message.
    /// </summary>
    /// <param name="attempts">Every attempt made.</param>
    /// <returns>The message, containing counts only.</returns>
    private static string BuildMessage(IReadOnlyList<StructuredAttempt> attempts)
    {
        ArgumentNullException.ThrowIfNull(attempts);

        if (attempts.Count == 0)
        {
            throw new ArgumentException("At least one attempt is required.", nameof(attempts));
        }

        return $"The model did not produce a valid structured reply after {attempts.Count} attempt(s); "
            + $"the last attempt had {attempts[^1].Errors.Count} error(s). See Attempts for details.";
    }
}
