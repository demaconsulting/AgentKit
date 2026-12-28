using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DemaConsulting.AgentKit.Core;

/// <summary>
///     Reads a model's reply through the strict contract and describes any problem without quoting
///     the reply.
/// </summary>
/// <remarks>
///     <para>
///     <b>One gate.</b> <c>System.Text.Json</c>'s strict deserialization of the <em>whole</em> reply is
///     the authority on what the reply means: syntax, trailing content, unknown and duplicate members,
///     missing required members, nullable annotations and types are all enforced by it, and a failure
///     is reported as one located error. The caller's optional rules run only on a value that
///     deserialized. Deserialization stops at its first failure, so a failed reply yields one error;
///     the correction loop converges anyway, and no second type system is needed to report more.
///     </para>
///     <para>
///     <b>Nothing from the reply is echoed.</b> The framework exception's message is never copied
///     (it can quote names and values). Its path is shown only when every segment is a name the
///     contract declares or an array index; otherwise the path is <c>$</c>. Its line and byte column
///     are kept as they are. A caller's own rule message is the deliberate exception and is bounded.
///     </para>
///     <para>
///     Work and reports are bounded: a reply longer than <see cref="MaxReplyLength"/> characters is
///     refused before it is deserialized, blank rule messages are dropped and at most
///     <see cref="MaxErrors"/> of the others are taken, each is cut at <see cref="MaxRuleMessageLength"/>
///     characters first, and a correction message carries at most
///     <see cref="MaxCorrectionDetailLength"/> characters of description.
///     </para>
///     <para>
///     A rule list is read through at most <see cref="MaxInspectedRuleMessages"/> raw entries, blank
///     or not. A list that has not ended by then is not trusted: the reply is refused with one fixed
///     error rather than accepted on the strength of the entries that were never read.
///     </para>
/// </remarks>
internal static class StructuredOutputValidation
{
    /// <summary>
    ///     The most non-blank caller-rule messages taken for one reply.
    /// </summary>
    internal const int MaxErrors = 20;

    /// <summary>
    ///     The most raw entries, blank or not, read from the caller's rule list for one reply.
    /// </summary>
    internal const int MaxInspectedRuleMessages = 1_000;

    /// <summary>
    ///     The longest a caller-supplied rule message may be before it is cut.
    /// </summary>
    internal const int MaxRuleMessageLength = 200;

    /// <summary>
    ///     The most characters of error description a correction message carries.
    /// </summary>
    internal const int MaxCorrectionDetailLength = 4_000;

    /// <summary>
    ///     The longest reply, in characters, that is deserialized.
    /// </summary>
    internal const int MaxReplyLength = 1_048_576;

    /// <summary>
    ///     The longest error path that is shown.
    /// </summary>
    private const int MaxPathLength = 200;

    /// <summary>
    ///     What a correction message says when it describes fewer problems than were found.
    /// </summary>
    private const string OmittedNotice = "further problems omitted";

    /// <summary>
    ///     What separates one described error from the next.
    /// </summary>
    private const string ErrorSeparator = "; ";

    /// <summary>
    ///     The root path.
    /// </summary>
    private const string Root = "$";

    /// <summary>
    ///     The fixed message for a reply that could not be read as the required type.
    /// </summary>
    private const string UnreadableMessage = "The reply could not be deserialized as the required output type.";

    /// <summary>
    ///     The fixed message for a rule list that did not end within <see cref="MaxInspectedRuleMessages"/> entries.
    /// </summary>
    private static readonly string RuleListTooLongMessage =
        $"The validator reported more than {MaxInspectedRuleMessages.ToString("N0", CultureInfo.InvariantCulture)} entries, which is more than are inspected.";

    /// <summary>
    ///     UTF-8 that refuses, rather than replaces, an unpaired surrogate.
    /// </summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    ///     Reads and validates a reply.
    /// </summary>
    /// <typeparam name="T">The type the reply is read as.</typeparam>
    /// <param name="reply">The model's raw reply.</param>
    /// <param name="contract">The frozen strict contract.</param>
    /// <param name="validator">The caller's business-rule check, or <see langword="null"/>.</param>
    /// <param name="value">The value, when the reply is valid; otherwise the default.</param>
    /// <returns>A read-only list of the problems found; empty when the reply is valid.</returns>
    internal static IReadOnlyList<StructuredOutputError> Validate<T>(
        string reply,
        StructuredOutputContract<T> contract,
        Func<T, IEnumerable<string>>? validator,
        out T? value)
    {
        value = default;

        if (reply.Length > MaxReplyLength)
        {
            return Invalid(
                $"The reply is longer than {MaxReplyLength.ToString("N0", CultureInfo.InvariantCulture)} characters.",
                Root,
                null,
                null);
        }

        T? parsed;
        try
        {
            // Strict UTF-8 first: an unpaired surrogate cannot be text, and the serializer would throw
            // ArgumentException for it rather than JsonException. Reading the bytes also makes the
            // reported byte column the column of the bytes read.
            parsed = JsonSerializer.Deserialize(StrictUtf8.GetBytes(reply), contract.TypeInfo);
        }
        catch (EncoderFallbackException)
        {
            return Invalid(UnreadableMessage, Root, null, null);
        }
        catch (JsonException exception)
        {
            var path = IsSafePath(exception.Path, contract.SafePropertyNames) ? exception.Path! : Root;
            return Invalid(
                UnreadableMessage,
                path,
                exception.LineNumber is { } line ? (int)Math.Min(line + 1, int.MaxValue) : null,
                exception.BytePositionInLine is { } column ? (int)Math.Min(column + 1, int.MaxValue) : null);
        }

        if (parsed is null)
        {
            return Invalid("The reply is null; a JSON object is required.", Root, null, null);
        }

        var errors = new List<StructuredOutputError>();
        var inspected = 0;

        foreach (var message in validator?.Invoke(parsed) ?? [])
        {
            // Fail closed: a list still going after the inspection bound has an unread tail that may
            // hold a failure, so the reply is refused rather than accepted on what was read.
            if (++inspected > MaxInspectedRuleMessages)
            {
                errors.Add(new StructuredOutputError(
                    StructuredOutputErrorKind.BusinessRule, Root, null, null, RuleListTooLongMessage));
                break;
            }

            // Blank messages say nothing and are dropped before MaxErrors applies, so they can neither
            // hide a real failure behind them nor count against that limit.
            if (string.IsNullOrWhiteSpace(message))
            {
                continue;
            }

            // Cut before flattening, so a huge message costs no more than the limit.
            var bounded = message.Length > MaxRuleMessageLength ? message[..MaxRuleMessageLength] : message;
            var text = new string([.. bounded.Select(c => char.IsControl(c) ? ' ' : c)]).Trim();
            errors.Add(new StructuredOutputError(StructuredOutputErrorKind.BusinessRule, Root, null, null, text));

            if (errors.Count == MaxErrors)
            {
                break;
            }
        }

        if (errors.Count == 0)
        {
            value = parsed;
        }

        return errors.AsReadOnly();
    }

    /// <summary>
    ///     Formats the correction message sent to the model.
    /// </summary>
    /// <remarks>
    ///     Exactly <c>Your reply was not valid: &lt;errors&gt;. Reply with only JSON matching the
    ///     schema.</c> and nothing else, so no text from the input or the reply can reach the model
    ///     through it. The errors are those of <see cref="Validate{T}"/>.
    /// </remarks>
    /// <param name="errors">The errors of the last reply. Must not be empty.</param>
    /// <returns>The correction message.</returns>
    internal static string CorrectionMessage(IReadOnlyList<StructuredOutputError> errors)
    {
        // Bounded however many errors are handed in: at most MaxErrors of them, and never more than
        // MaxCorrectionDetailLength characters of description, cut only between errors.
        var described = new StringBuilder();
        var omitted = errors.Count > MaxErrors;

        foreach (var text in errors.Take(MaxErrors).Select(error => error.ToDisplayString()))
        {
            var separator = described.Length == 0 ? 0 : ErrorSeparator.Length;

            if (described.Length + separator + text.Length > MaxCorrectionDetailLength)
            {
                if (described.Length == 0)
                {
                    // A single error longer than the whole budget is the only case cut mid-text.
                    described.Append(text, 0, MaxCorrectionDetailLength);
                }

                omitted = true;
                break;
            }

            if (separator > 0)
            {
                described.Append(ErrorSeparator);
            }

            described.Append(text);
        }

        if (omitted)
        {
            described.Append(described.Length == 0 ? string.Empty : ErrorSeparator).Append(OmittedNotice);
        }

        return $"Your reply was not valid: {described}. Reply with only JSON matching the schema.";
    }

    /// <summary>
    ///     Builds the single error for a reply that could not be read.
    /// </summary>
    /// <param name="message">The fixed message.</param>
    /// <param name="path">The sanitized path.</param>
    /// <param name="line">The one-based line, or <see langword="null"/>.</param>
    /// <param name="byteColumn">The one-based UTF-8 byte column, or <see langword="null"/>.</param>
    /// <returns>A one-element read-only list.</returns>
    private static IReadOnlyList<StructuredOutputError> Invalid(string message, string path, int? line, int? byteColumn) =>
        [new StructuredOutputError(StructuredOutputErrorKind.InvalidReply, path, line, byteColumn, message)];

    /// <summary>
    ///     Determines whether a serializer path is the root followed only by declared names and array
    ///     indexes, so it cannot carry text from the reply.
    /// </summary>
    /// <param name="path">The path, such as <c>$.items[0].name</c>.</param>
    /// <param name="names">The names the contract declares.</param>
    /// <returns><see langword="true"/> when it is safe to show.</returns>
    private static bool IsSafePath(string? path, IReadOnlySet<string> names)
    {
        if (path is not { Length: > 0 and <= MaxPathLength } || !path.StartsWith(Root, StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var segment in path[Root.Length..].Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bracket = segment.IndexOf('[', StringComparison.Ordinal);
            var name = bracket < 0 ? segment : segment[..bracket];

            if ((name.Length > 0 && !names.Contains(name)) || (bracket >= 0 && !IsIndexRun(segment.AsSpan(bracket))))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Determines whether text is a non-empty run of array indexes such as <c>[0][12]</c>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> when it is only indexes.</returns>
    private static bool IsIndexRun(ReadOnlySpan<char> text)
    {
        while (!text.IsEmpty)
        {
            var close = text.IndexOf(']');
            if (text[0] != '[' || close < 2 || !int.TryParse(text[1..close], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                return false;
            }

            text = text[(close + 1)..];
        }

        return true;
    }
}
