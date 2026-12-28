using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DemaConsulting.AgentKit.Core;

/// <summary>
///     Checks a model's reply against a strict schema and describes every problem without quoting the
///     reply.
/// </summary>
/// <remarks>
///     <para>
///     <b>Two gates, one authority.</b> <c>System.Text.Json</c>'s strict deserialization is the
///     authoritative gate for what the reply means: unmapped members, required members, nullable
///     annotations and types are all enforced by it. A schema-guided walk over the parsed reply runs
///     first, because deserialization stops at its first failure and a model correcting its reply is
///     better served by every problem at once; the walk also enforces the one rule the serializer
///     does not, that every property in the schema is present.
///     </para>
///     <para>
///     <b>Nothing from the reply is ever echoed.</b> Messages are fixed templates filled with names
///     taken from the schema. An unexpected property is reported by the location of its name and the
///     properties that are allowed, never by its own name; an invalid value by its expected type,
///     never by its content; a syntax error by line and position, never by the offending text. That
///     is what makes the result safe to send back to the model as a correction: nothing an attacker
///     wrote in the input and induced the model to repeat can travel round the loop.
///     </para>
///     <para>
///     Reports and work are bounded: validation stops traversing arrays and objects once
///     <see cref="MaxErrors"/> errors are recorded (so a reply of a million unexpected properties costs no
///     more than twenty), a reply longer than <see cref="MaxReplyLength"/> characters is refused before
///     it is parsed, each caller-supplied rule message is capped at <see cref="MaxRuleMessageLength"/>
///     characters, and a correction message carries at most <see cref="MaxCorrectionDetailLength"/>
///     characters of description.
///     </para>
/// </remarks>
internal static class StructuredOutputValidation
{
    /// <summary>
    ///     The most errors one reply is reported with.
    /// </summary>
    internal const int MaxErrors = 20;

    /// <summary>
    ///     The longest a caller-supplied rule message may be before it is cut.
    /// </summary>
    internal const int MaxRuleMessageLength = 200;

    /// <summary>
    ///     The most characters of error description a correction message carries.
    /// </summary>
    /// <remarks>
    ///     The description is cut only between errors, and the cut is stated, so a correction sent back
    ///     to the model stays small however many errors or however long a schema-derived list of
    ///     allowed names an error carries.
    /// </remarks>
    internal const int MaxCorrectionDetailLength = 4_000;

    /// <summary>
    ///     The longest reply, in characters, that is parsed and walked.
    /// </summary>
    /// <remarks>
    ///     Far above any realistic typed reply. A longer one is refused up front as a single error
    ///     that states the limit, so validation work is bounded whatever the provider returns.
    /// </remarks>
    internal const int MaxReplyLength = 1_048_576;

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
    ///     Reads and validates a reply.
    /// </summary>
    /// <typeparam name="T">The type the reply is read as.</typeparam>
    /// <param name="reply">The model's raw reply.</param>
    /// <param name="schema">The strict schema, as a node tree.</param>
    /// <param name="strictOptions">The strict serializer options.</param>
    /// <param name="rules">The caller's business-rule check, or <see langword="null"/>.</param>
    /// <param name="value">The value, when the reply is valid; otherwise the default.</param>
    /// <returns>The problems found; empty when the reply is valid.</returns>
    internal static IReadOnlyList<StructuredOutputError> Validate<T>(
        string reply,
        JsonObject schema,
        JsonSerializerOptions strictOptions,
        Func<T, IEnumerable<string>>? rules,
        out T? value)
    {
        value = default;

        if (string.IsNullOrWhiteSpace(reply))
        {
            return [new StructuredOutputError(StructuredOutputErrorKind.InvalidJson, Root, null, null, "The reply is empty")];
        }

        // Refused before it is parsed, indexed or walked: each of those costs time and memory in
        // proportion to the reply, and the provider's output is bounded only if the caller set a
        // token ceiling. The message states the limit and quotes nothing.
        if (reply.Length > MaxReplyLength)
        {
            return
            [
                new StructuredOutputError(
                    StructuredOutputErrorKind.InvalidJson,
                    Root,
                    null,
                    null,
                    $"The reply is longer than {MaxReplyLength.ToString("N0", CultureInfo.InvariantCulture)} characters"),
            ];
        }

        var bytes = Encoding.UTF8.GetBytes(reply);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(
                bytes,
                new JsonDocumentOptions
                {
                    AllowTrailingCommas = false,
                    CommentHandling = JsonCommentHandling.Disallow,
                    AllowDuplicateProperties = false,
                });
        }
        catch (JsonException exception)
        {
            // Only where it went wrong, never what was there: the exception's own text can quote
            // the offending character.
            return [Syntax(exception, bytes)];
        }

        using (document)
        {
            var errors = new List<StructuredOutputError>();
            var locator = new Locator(bytes);
            Walk(document.RootElement, schema, Root, string.Empty, locator, errors);

            // The walk found nothing, so the serializer is asked for the value. A failure here is a
            // residual one the schema cannot express (a number out of range, a custom converter),
            // reported by where it happened and never by its message.
            if (errors.Count == 0)
            {
                try
                {
                    value = JsonSerializer.Deserialize<T>(bytes, strictOptions);
                }
                catch (JsonException exception)
                {
                    errors.Add(Residual(exception, schema, bytes));
                }
            }

            if (errors.Count == 0 && value is not null && rules is not null)
            {
                AddRuleErrors(rules(value), errors);
            }

            if (errors.Count > 0)
            {
                value = default;
            }

            return errors;
        }
    }

    /// <summary>
    ///     Formats the correction message sent to the model.
    /// </summary>
    /// <remarks>
    ///     Exactly <c>Your reply was not valid: &lt;errors&gt;. Reply with only JSON matching the
    ///     schema.</c> and nothing else, so no text from the input or the reply can reach the model
    ///     through it. The errors are those of <see cref="Validate{T}"/>, which quote nothing.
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
    ///     Walks the reply and the schema together, recording every structural problem.
    /// </summary>
    /// <param name="element">The reply value.</param>
    /// <param name="schema">The schema for it.</param>
    /// <param name="path">The display path of the value.</param>
    /// <param name="key">The locator key of the value.</param>
    /// <param name="locator">Maps a key to a line and position.</param>
    /// <param name="errors">Where problems are recorded.</param>
    private static void Walk(
        JsonElement element,
        JsonObject schema,
        string path,
        string key,
        Locator locator,
        List<StructuredOutputError> errors)
    {
        if (errors.Count >= MaxErrors)
        {
            return;
        }

        var types = StructuredOutputSchema.DeclaredTypes(schema) ?? [];
        var (line, position) = locator.Find(key);

        if (element.ValueKind == JsonValueKind.Null)
        {
            if (!types.Contains("null"))
            {
                errors.Add(new StructuredOutputError(
                    StructuredOutputErrorKind.NullNotAllowed,
                    path,
                    line,
                    position,
                    $"Null is not allowed here; expected {Describe(types)}"));
            }

            return;
        }

        if (!Matches(element, types))
        {
            errors.Add(new StructuredOutputError(
                StructuredOutputErrorKind.WrongType,
                path,
                line,
                position,
                $"Expected {Describe(types)} but found {KindName(element)}"));
            return;
        }

        if (schema["enum"] is JsonArray allowed && !IsAllowed(element, allowed))
        {
            errors.Add(new StructuredOutputError(
                StructuredOutputErrorKind.NotAllowedValue,
                path,
                line,
                position,
                $"Value is not one of the allowed values: {string.Join(", ", allowed.Select(Render))}"));
            return;
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                WalkObject(element, schema, path, key, locator, errors);
                break;

            case JsonValueKind.Array when schema["items"] is JsonObject items:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    // Stops at the cap before a path or key is built for an element no error will report.
                    if (errors.Count >= MaxErrors)
                    {
                        break;
                    }

                    Walk(item, items, $"{path}[{index}]", $"{key}/{index}", locator, errors);
                    index++;
                }

                break;

            default:
                break;
        }
    }

    /// <summary>
    ///     Checks an object's properties against its schema.
    /// </summary>
    /// <param name="element">The reply object.</param>
    /// <param name="schema">The object schema.</param>
    /// <param name="path">The display path of the object.</param>
    /// <param name="key">The locator key of the object.</param>
    /// <param name="locator">Maps a key to a line and position.</param>
    /// <param name="errors">Where problems are recorded.</param>
    private static void WalkObject(
        JsonElement element,
        JsonObject schema,
        string path,
        string key,
        Locator locator,
        List<StructuredOutputError> errors)
    {
        var properties = schema["properties"] as JsonObject ?? [];
        var present = new HashSet<string>(StringComparer.Ordinal);

        foreach (var member in element.EnumerateObject())
        {
            // Stops at the cap before a key is built, the locator consulted or an error allocated:
            // an object of a million unexpected properties costs no more than twenty of them.
            if (errors.Count >= MaxErrors)
            {
                break;
            }

            var memberKey = $"{key}/{Locator.Escape(member.Name)}";

            if (properties[member.Name] is not JsonObject memberSchema)
            {
                // Reported by where the name is, never by the name: it is the reply's own text.
                var (line, position) = locator.Find(memberKey);
                errors.Add(new StructuredOutputError(
                    StructuredOutputErrorKind.UnexpectedProperty,
                    path,
                    line,
                    position,
                    $"Unexpected property; the allowed properties are: {string.Join(", ", properties.Select(p => p.Key))}"));
                continue;
            }

            present.Add(member.Name);
            Walk(member.Value, memberSchema, $"{path}.{member.Name}", memberKey, locator, errors);
        }

        var (objectLine, objectPosition) = locator.Find(key);
        foreach (var property in properties.Where(property => !present.Contains(property.Key)))
        {
            if (errors.Count >= MaxErrors)
            {
                return;
            }

            errors.Add(new StructuredOutputError(
                StructuredOutputErrorKind.MissingProperty,
                $"{path}.{property.Key}",
                objectLine,
                objectPosition,
                "Required property is missing"));
        }
    }

    /// <summary>
    ///     Determines whether a value's JSON type is one the schema declares.
    /// </summary>
    /// <param name="element">The value, not null.</param>
    /// <param name="types">The declared types.</param>
    /// <returns><see langword="true"/> when it matches.</returns>
    private static bool Matches(JsonElement element, IReadOnlyList<string> types) =>
        types.Any(type => type switch
        {
            "object" => element.ValueKind == JsonValueKind.Object,
            "array" => element.ValueKind == JsonValueKind.Array,
            "string" => element.ValueKind == JsonValueKind.String,
            "boolean" => element.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "number" => element.ValueKind == JsonValueKind.Number,
            "integer" => element.ValueKind == JsonValueKind.Number
                && (element.TryGetInt64(out _) || element.TryGetUInt64(out _)),
            _ => false,
        });

    /// <summary>
    ///     Determines whether a value is one of an enumeration's allowed values.
    /// </summary>
    /// <param name="element">The value, not null.</param>
    /// <param name="allowed">The allowed values from the schema.</param>
    /// <returns><see langword="true"/> when it is allowed.</returns>
    private static bool IsAllowed(JsonElement element, JsonArray allowed) =>
        element.ValueKind == JsonValueKind.String
        && allowed.Any(item => item is JsonValue value
            && value.TryGetValue<string>(out var text)
            && string.Equals(text, element.GetString(), StringComparison.Ordinal));

    /// <summary>
    ///     Renders an allowed value from the schema for a message.
    /// </summary>
    /// <param name="item">The value.</param>
    /// <returns>A quoted string, or <c>null</c>.</returns>
    private static string Render(JsonNode? item) => item is null ? "null" : item.ToJsonString();

    /// <summary>
    ///     Names the JSON types a schema declares, for a message.
    /// </summary>
    /// <param name="types">The declared types.</param>
    /// <returns>For example <c>string or null</c>.</returns>
    private static string Describe(IReadOnlyList<string> types) =>
        types.Count == 0 ? "a declared type" : string.Join(" or ", types);

    /// <summary>
    ///     Names a value's JSON type, for a message.
    /// </summary>
    /// <param name="element">The value.</param>
    /// <returns>The type name; never the value.</returns>
    private static string KindName(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "object",
        JsonValueKind.Array => "array",
        JsonValueKind.String => "string",
        JsonValueKind.Number => "number",
        JsonValueKind.True or JsonValueKind.False => "boolean",
        _ => "null",
    };

    /// <summary>
    ///     Describes a syntax error by location only.
    /// </summary>
    /// <param name="exception">The parse failure.</param>
    /// <param name="bytes">The reply as UTF-8.</param>
    /// <returns>The error.</returns>
    private static StructuredOutputError Syntax(JsonException exception, byte[] bytes)
    {
        var (line, position) = Where(exception, bytes);

        return new StructuredOutputError(
            StructuredOutputErrorKind.InvalidJson,
            Root,
            line,
            position,
            "The reply is not valid JSON");
    }

    /// <summary>
    ///     Describes a failure the schema walk could not see.
    /// </summary>
    /// <param name="exception">The deserialization failure.</param>
    /// <param name="schema">The schema, whose property names are the only ones a path may carry.</param>
    /// <param name="bytes">The reply as UTF-8.</param>
    /// <returns>The error, located by a path of schema names only.</returns>
    private static StructuredOutputError Residual(JsonException exception, JsonObject schema, byte[] bytes)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        CollectNames(schema, names);

        // A path is shown only when every segment is a name the schema declares, because a path the
        // serializer built from the reply could carry the reply's own text.
        var path = exception.Path is { Length: > 0 } reported && IsSchemaPath(reported, names) ? reported : Root;

        var (line, position) = Where(exception, bytes);

        return new StructuredOutputError(
            StructuredOutputErrorKind.WrongType,
            path,
            line,
            position,
            "The value could not be read as the expected type (for example a number out of range)");
    }

    /// <summary>
    ///     Converts a serializer failure's byte location to a one-based line and character position.
    /// </summary>
    /// <param name="exception">The failure.</param>
    /// <param name="bytes">The reply as UTF-8.</param>
    /// <returns>The line and position, or nulls when the failure carries none.</returns>
    private static (int? Line, int? Position) Where(JsonException exception, byte[] bytes)
    {
        if (exception.LineNumber is not { } lineNumber || exception.BytePositionInLine is not { } bytePosition)
        {
            return (null, null);
        }

        // The start of the failing line, found by counting line feeds.
        var start = 0;
        for (long seen = 0; seen < lineNumber; seen++)
        {
            var next = Array.IndexOf(bytes, (byte)'\n', start);
            if (next < 0)
            {
                return (null, null);
            }

            start = next + 1;
        }

        var count = (int)Math.Min(bytePosition, bytes.Length - start);
        var column = Encoding.UTF8.GetCharCount(bytes, start, count);

        return ((int)Math.Min(lineNumber + 1, int.MaxValue), column + 1);
    }

    /// <summary>
    ///     Collects every property name a schema declares.
    /// </summary>
    /// <param name="node">The schema node.</param>
    /// <param name="names">Where the names are added.</param>
    private static void CollectNames(JsonObject node, HashSet<string> names)
    {
        if (node["properties"] is JsonObject properties)
        {
            foreach (var property in properties)
            {
                names.Add(property.Key);
                if (property.Value is JsonObject child)
                {
                    CollectNames(child, names);
                }
            }
        }

        if (node["items"] is JsonObject items)
        {
            CollectNames(items, names);
        }
    }

    /// <summary>
    ///     Determines whether a serializer path consists only of the root, array indexes and schema names.
    /// </summary>
    /// <param name="path">The path, such as <c>$.items[0].name</c>.</param>
    /// <param name="names">The names the schema declares.</param>
    /// <returns><see langword="true"/> when it is safe to show.</returns>
    private static bool IsSchemaPath(string path, HashSet<string> names)
    {
        if (!path.StartsWith(Root, StringComparison.Ordinal))
        {
            return false;
        }

        var remainder = path[Root.Length..];
        foreach (var segment in remainder.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bracket = segment.IndexOf('[', StringComparison.Ordinal);
            var name = bracket < 0 ? segment : segment[..bracket];
            var indexes = bracket < 0 ? string.Empty : segment[bracket..];

            if ((name.Length > 0 && !names.Contains(name)) || !AreIndexes(indexes))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Determines whether text is a run of array indexes such as <c>[0][12]</c>.
    /// </summary>
    /// <param name="text">The text, possibly empty.</param>
    /// <returns><see langword="true"/> when it is only indexes.</returns>
    private static bool AreIndexes(string text)
    {
        var rest = text.AsSpan();
        while (!rest.IsEmpty)
        {
            if (rest[0] != '[')
            {
                return false;
            }

            var close = rest.IndexOf(']');
            if (close < 2 || !int.TryParse(rest[1..close], out _))
            {
                return false;
            }

            rest = rest[(close + 1)..];
        }

        return true;
    }

    /// <summary>
    ///     Adds the caller's rule messages as errors, bounded and flattened to single lines.
    /// </summary>
    /// <param name="messages">What the caller's rule returned.</param>
    /// <param name="errors">Where errors are recorded.</param>
    private static void AddRuleErrors(IEnumerable<string>? messages, List<StructuredOutputError> errors)
    {
        var flattened = (messages ?? [])
            .Where(message => !string.IsNullOrWhiteSpace(message))
            .Take(MaxErrors)
            .Select(message => new string([.. message.Trim().Select(c => char.IsControl(c) ? ' ' : c)]).Trim())
            .Select(flat => flat.Length > MaxRuleMessageLength ? flat[..MaxRuleMessageLength] : flat);

        foreach (var text in flattened)
        {
            errors.Add(new StructuredOutputError(StructuredOutputErrorKind.BusinessRule, Root, null, null, text));
        }
    }

    /// <summary>
    ///     Maps a position in the reply's bytes to a line and a position.
    /// </summary>
    private sealed class Locator
    {
        /// <summary>
        ///     The reply as UTF-8.
        /// </summary>
        private readonly byte[] _bytes;

        /// <summary>
        ///     The byte offset at which each line starts.
        /// </summary>
        private readonly List<int> _lineStarts = [0];

        /// <summary>
        ///     The byte offset of each value or member, by key.
        /// </summary>
        private readonly Dictionary<string, int> _offsets = new(StringComparer.Ordinal);

        /// <summary>
        ///     Initializes a new instance of the <see cref="Locator"/> class and indexes the reply.
        /// </summary>
        /// <param name="bytes">The reply as UTF-8; already known to be valid JSON.</param>
        public Locator(byte[] bytes)
        {
            _bytes = bytes;

            for (var i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] == (byte)'\n')
                {
                    _lineStarts.Add(i + 1);
                }
            }

            Index();
        }

        /// <summary>
        ///     Escapes a property name for use inside a key.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The name with <c>~</c> and <c>/</c> escaped.</returns>
        internal static string Escape(string name) => name.Replace("~", "~0", StringComparison.Ordinal)
            .Replace("/", "~1", StringComparison.Ordinal);

        /// <summary>
        ///     Finds the line and position of a value or member.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <returns>The one-based line and position, or nulls when the key is unknown.</returns>
        internal (int? Line, int? Position) Find(string key)
        {
            if (!_offsets.TryGetValue(key, out var offset))
            {
                return (null, null);
            }

            var line = _lineStarts.BinarySearch(offset);
            if (line < 0)
            {
                line = ~line - 1;
            }

            var column = Encoding.UTF8.GetCharCount(_bytes, _lineStarts[line], offset - _lineStarts[line]);
            return (line + 1, column + 1);
        }

        /// <summary>
        ///     Records where every value and member starts, in one pass.
        /// </summary>
        private void Index()
        {
            var reader = new Utf8JsonReader(_bytes, new JsonReaderOptions { AllowTrailingCommas = false });
            var containers = new Stack<Container>();
            string? pendingKey = null;
            var pendingOffset = 0;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    pendingKey = $"{containers.Peek().Key}/{Escape(reader.GetString()!)}";
                    pendingOffset = (int)reader.TokenStartIndex;
                    continue;
                }

                if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray)
                {
                    containers.Pop();
                    continue;
                }

                // A value: its key is the pending member's, the next array index, or the root's.
                string key;
                int offset;
                if (containers.Count == 0)
                {
                    key = string.Empty;
                    offset = (int)reader.TokenStartIndex;
                }
                else if (containers.Peek().IsArray)
                {
                    var parent = containers.Peek();
                    key = $"{parent.Key}/{parent.NextIndex++}";
                    offset = (int)reader.TokenStartIndex;
                }
                else
                {
                    key = pendingKey!;
                    offset = pendingOffset;
                }

                _offsets.TryAdd(key, offset);

                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                {
                    containers.Push(new Container(key, reader.TokenType == JsonTokenType.StartArray));
                }
            }
        }

        /// <summary>
        ///     An object or array being read.
        /// </summary>
        private sealed class Container
        {
            /// <summary>
            ///     Initializes a new instance of the <see cref="Container"/> class.
            /// </summary>
            /// <param name="key">The container's key.</param>
            /// <param name="isArray">Whether it is an array.</param>
            public Container(string key, bool isArray)
            {
                Key = key;
                IsArray = isArray;
            }

            /// <summary>
            ///     Gets the container's key.
            /// </summary>
            public string Key { get; }

            /// <summary>
            ///     Gets a value indicating whether it is an array.
            /// </summary>
            public bool IsArray { get; }

            /// <summary>
            ///     Gets or sets the index the next element will take.
            /// </summary>
            public int NextIndex { get; set; }
        }
    }
}
