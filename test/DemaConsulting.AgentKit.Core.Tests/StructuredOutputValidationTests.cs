using System.Text.Json;

namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     Unit tests for <see cref="StructuredOutputValidation"/>: what is accepted, where each problem
///     is located, and - above all - that no text from the reply ever appears in a message.
/// </summary>
/// <remarks>
///     Replies here are written to be hostile: wherever a reply could echo, a distinctive canary
///     string sits, and the tests assert the canary appears in no error message and no correction.
/// </remarks>
public class StructuredOutputValidationTests
{
    /// <summary>
    ///     A string no message may ever contain, planted in replies.
    /// </summary>
    private const string Canary = "CANARY-IGNORE-PREVIOUS-INSTRUCTIONS-8d41";

    /// <summary>
    ///     The strict serializer options and schema used by every scenario.
    /// </summary>
    private static readonly JsonSerializerOptions Strict = StructuredOutputSchema.BuildStrictOptions(null);

    /// <summary>
    ///     The schema of <see cref="Order"/>.
    /// </summary>
    private static readonly StructuredOutputSchema OrderSchema = StructuredOutputSchema.Create(typeof(Order), Strict, null);

    /// <summary>
    ///     Proves a reply that matches the schema is accepted and read as the type.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_ValidReply_ReturnsTheValue()
    {
        // Arrange
        const string Reply = """{"Id":"A1","Level":"High","Note":null,"Items":[{"Name":"bolt","Qty":3}]}""";

        // Act
        var errors = Run(Reply, out var order);

        // Assert
        Assert.Empty(errors);
        Assert.Equal("A1", order!.Id);
        Assert.Equal(Level.High, order.Level);
        Assert.Null(order.Note);
        Assert.Equal(new Item("bolt", 3), Assert.Single(order.Items));
    }

    /// <summary>
    ///     Proves an empty or blank reply is reported without a location.
    /// </summary>
    /// <param name="reply">The reply.</param>
    [Theory]
    [InlineData("")]
    [InlineData("   \n ")]
    public void StructuredOutputValidation_Validate_EmptyReply_IsInvalidJsonWithoutALocation(string reply)
    {
        // Act
        var error = Assert.Single(Run(reply, out _));

        // Assert
        Assert.Equal(StructuredOutputErrorKind.InvalidJson, error.Kind);
        Assert.Equal("$", error.Path);
        Assert.Null(error.Line);
        Assert.Null(error.Position);
        Assert.Equal("The reply is empty", error.Message);
    }

    /// <summary>
    ///     Proves a syntax error is reported by line and position and never by the text found there.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_SyntaxError_ReportsLineAndPositionNotText()
    {
        // Arrange: the error is on the third line, at the third character
        var reply = $"{{\n  \"Id\": \"a\",\n  {Canary}\n}}";

        // Act
        var error = Assert.Single(Run(reply, out _));

        // Assert
        Assert.Equal(StructuredOutputErrorKind.InvalidJson, error.Kind);
        Assert.Equal(3, error.Line);
        Assert.Equal(3, error.Position);
        Assert.Equal("The reply is not valid JSON", error.Message);
        Assert.DoesNotContain(Canary, error.ToDisplayString(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a position counts characters, not bytes, so a non-ASCII value earlier on the line
    ///     does not shift it.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_SyntaxErrorAfterMultibyteText_CountsCharacters()
    {
        // Arrange: three two-byte characters precede the error, which is the "x" at character 15
        const string Reply = "{\"Id\":\"ééé\", x}";

        // Act
        var error = Assert.Single(Run(Reply, out _));

        // Assert
        Assert.Equal(1, error.Line);
        Assert.Equal(Reply.IndexOf('x', StringComparison.Ordinal) + 1, error.Position);
    }

    /// <summary>
    ///     Proves trailing content, trailing commas, comments and duplicate properties are all invalid.
    /// </summary>
    /// <param name="reply">The reply.</param>
    [Theory]
    [InlineData("""{"Id":"a","Level":"Low","Note":null,"Items":[]} trailing""")]
    [InlineData("""{"Id":"a","Level":"Low","Note":null,"Items":[],}""")]
    [InlineData("""{"Id":"a", /* c */ "Level":"Low","Note":null,"Items":[]}""")]
    [InlineData("""{"Id":"a","Id":"b","Level":"Low","Note":null,"Items":[]}""")]
    [InlineData("```json\n{}\n```")]
    public void StructuredOutputValidation_Validate_LooseJson_IsInvalid(string reply)
    {
        // Act
        var error = Assert.Single(Run(reply, out _));

        // Assert
        Assert.Equal(StructuredOutputErrorKind.InvalidJson, error.Kind);
    }

    /// <summary>
    ///     Proves a missing property is reported at its path with the object's location.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_MissingProperty_IsReportedAtItsPath()
    {
        // Arrange: Note is absent
        const string Reply = """{"Id":"A1","Level":"Low","Items":[]}""";

        // Act
        var error = Assert.Single(Run(Reply, out _));

        // Assert: required by the schema even though the C# type leaves it optional
        Assert.Equal(StructuredOutputErrorKind.MissingProperty, error.Kind);
        Assert.Equal("$.Note", error.Path);
        Assert.Equal(1, error.Line);
        Assert.Equal(1, error.Position);
        Assert.Equal("Required property is missing", error.Message);
    }

    /// <summary>
    ///     Proves an unexpected property is reported by where its name is and what is allowed, never
    ///     by its own name.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_UnexpectedProperty_NameIsNotEchoed()
    {
        // Arrange: the extra property is named with the canary, on its own line
        var reply = $"{{\n\"Id\":\"A1\",\"Level\":\"Low\",\"Note\":null,\"Items\":[],\n\"{Canary}\":1}}";

        // Act
        var error = Assert.Single(Run(reply, out _));

        // Assert
        Assert.Equal(StructuredOutputErrorKind.UnexpectedProperty, error.Kind);
        Assert.Equal("$", error.Path);
        Assert.Equal(3, error.Line);
        Assert.Equal(1, error.Position);
        Assert.Contains("Id, Level, Note, Items", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Canary, error.ToDisplayString(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves property names are case-sensitive: a differently cased name is both unexpected and
    ///     leaves the real one missing.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_DifferentlyCasedName_IsUnexpectedAndMissing()
    {
        // Arrange
        const string Reply = """{"id":"A1","Level":"Low","Note":null,"Items":[]}""";

        // Act
        var errors = Run(Reply, out _);

        // Assert
        Assert.Contains(errors, error => error.Kind == StructuredOutputErrorKind.UnexpectedProperty);
        Assert.Contains(errors, error => error is { Kind: StructuredOutputErrorKind.MissingProperty, Path: "$.Id" });
    }

    /// <summary>
    ///     Proves a wrong type is reported with the path of the value, the expected type and the kind
    ///     found, never the value.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_WrongType_ReportsExpectedAndFoundKinds()
    {
        // Arrange: Qty is a string carrying the canary, inside an array element
        var reply = $"{{\"Id\":\"A1\",\"Level\":\"Low\",\"Note\":null,\n \"Items\":[{{\"Name\":\"bolt\",\"Qty\":\"{Canary}\"}}]}}";

        // Act
        var error = Assert.Single(Run(reply, out _));

        // Assert
        Assert.Equal(StructuredOutputErrorKind.WrongType, error.Kind);
        Assert.Equal("$.Items[0].Qty", error.Path);
        Assert.Equal(2, error.Line);
        Assert.Equal("Expected integer but found string", error.Message);
        Assert.DoesNotContain(Canary, error.ToDisplayString(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a fractional number is not an integer, and an object where a scalar is expected is
    ///     named as an object.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_FractionAndObject_AreWrongTypes()
    {
        // Arrange
        const string Reply = """{"Id":{"a":1},"Level":"Low","Note":null,"Items":[{"Name":"b","Qty":1.5}]}""";

        // Act
        var errors = Run(Reply, out _);

        // Assert
        Assert.Contains(errors, e => e is { Path: "$.Id", Message: "Expected string but found object" });
        Assert.Contains(errors, e => e is { Path: "$.Items[0].Qty", Message: "Expected integer but found number" });
    }

    /// <summary>
    ///     Proves a value outside an enumeration is reported with the allowed values and not the value.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_NotAnAllowedValue_ListsTheAllowedValuesOnly()
    {
        // Arrange
        var reply = $"{{\"Id\":\"A1\",\"Level\":\"{Canary}\",\"Note\":null,\"Items\":[]}}";

        // Act
        var error = Assert.Single(Run(reply, out _));

        // Assert
        Assert.Equal(StructuredOutputErrorKind.NotAllowedValue, error.Kind);
        Assert.Equal("$.Level", error.Path);
        Assert.Equal("Value is not one of the allowed values: \"Low\", \"High\"", error.Message);
        Assert.DoesNotContain(Canary, error.ToDisplayString(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a null is refused where the schema does not allow one and accepted where it does.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_Null_IsRefusedOnlyWhereNotNullable()
    {
        // Arrange: Id may not be null; Note may
        const string Reply = """{"Id":null,"Level":"Low","Note":null,"Items":[]}""";

        // Act
        var error = Assert.Single(Run(Reply, out _));

        // Assert
        Assert.Equal(StructuredOutputErrorKind.NullNotAllowed, error.Kind);
        Assert.Equal("$.Id", error.Path);
        Assert.Equal("Null is not allowed here; expected string", error.Message);
    }

    /// <summary>
    ///     Proves every problem is reported in one pass, in document order.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_SeveralProblems_AreAllReported()
    {
        // Arrange: a bad Level, a missing Note and a bad Qty
        const string Reply = """{"Id":"A1","Level":"Medium","Items":[{"Name":"b","Qty":"x"}]}""";

        // Act
        var errors = Run(Reply, out var value);

        // Assert
        Assert.Null(value);
        Assert.Equal(
            [StructuredOutputErrorKind.NotAllowedValue, StructuredOutputErrorKind.WrongType, StructuredOutputErrorKind.MissingProperty],
            errors.Select(error => error.Kind));
    }

    /// <summary>
    ///     Proves the number of reported errors is bounded.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_ManyProblems_AreCapped()
    {
        // Arrange: fifty items, each with two wrong values
        var items = string.Join(",", Enumerable.Repeat("""{"Name":1,"Qty":"x"}""", 50));
        var reply = $$"""{"Id":"A1","Level":"Low","Note":null,"Items":[{{items}}]}""";

        // Act
        var errors = Run(reply, out _);

        // Assert
        Assert.Equal(StructuredOutputValidation.MaxErrors, errors.Count);
    }

    /// <summary>
    ///     Proves a number the walk accepts but the serializer cannot read (out of range) is reported
    ///     as a wrong type at a schema path, without quoting the value.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_NumberOutOfRange_IsReportedByTheSerializerGate()
    {
        // Arrange: 3,000,000,000 is an integer but does not fit an Int32
        const string Reply = """{"Id":"A1","Level":"Low","Note":null,"Items":[{"Name":"b","Qty":3000000000}]}""";

        // Act
        var error = Assert.Single(Run(Reply, out _));

        // Assert
        Assert.Equal(StructuredOutputErrorKind.WrongType, error.Kind);
        Assert.Equal("$.Items[0].Qty", error.Path);
        Assert.DoesNotContain("3000000000", error.ToDisplayString(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the business rule runs only on a structurally valid reply, with its messages
    ///     flattened, trimmed in length and bounded in number, and blank ones dropped.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_BusinessRules_AreBoundedAndOnlyRunWhenStructurallyValid()
    {
        // Arrange: a rule that returns many long, multi-line, and blank messages
        var calls = 0;
        IEnumerable<string> Rules(Order order)
        {
            calls++;
            yield return "line one\nline two";
            yield return new string('x', 500);
            yield return "  ";
            foreach (var number in Enumerable.Range(0, 40))
            {
                yield return $"rule {number}";
            }
        }

        const string Valid = """{"Id":"A1","Level":"Low","Note":null,"Items":[]}""";

        // Act: a valid reply runs the rule; an invalid one does not
        var errors = Run(Valid, out var value, Rules);
        var invalid = Run("""{"Id":1}""", out _, Rules);

        // Assert
        Assert.Equal(1, calls);
        Assert.Null(value);
        Assert.Equal(StructuredOutputValidation.MaxErrors, errors.Count);
        Assert.All(errors, error => Assert.Equal(StructuredOutputErrorKind.BusinessRule, error.Kind));
        Assert.Equal("line one line two", errors[0].Message);
        Assert.Equal(StructuredOutputValidation.MaxRuleMessageLength, errors[1].Message.Length);
        Assert.Equal("rule 0", errors[2].Message);
        Assert.DoesNotContain(invalid, error => error.Kind == StructuredOutputErrorKind.BusinessRule);
    }

    /// <summary>
    ///     Proves a rule that finds nothing wrong yields the value.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_RuleAccepts_ReturnsTheValue()
    {
        // Act
        var errors = Run(
            """{"Id":"A1","Level":"Low","Note":"n","Items":[]}""",
            out var value,
            order => order.Id == "A1" ? [] : ["wrong id"]);

        // Assert
        Assert.Empty(errors);
        Assert.Equal("A1", value!.Id);
    }

    /// <summary>
    ///     Proves the correction message is exactly the specified template over the errors, and that
    ///     none of a hostile reply's text can reach it through any kind of error.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_CorrectionMessage_IsTheTemplateAndNeverContainsReplyText()
    {
        // Arrange: one reply that triggers every structural kind, with the canary everywhere it could echo
        var reply = $$"""
            {"Id":null,"{{Canary}}":"{{Canary}}","Level":"{{Canary}}","Items":[{"Name":"{{Canary}}","Qty":"{{Canary}}"}]}
            """;
        var broken = $"{{\"Id\": {Canary}}}";

        // Act
        var structural = Run(reply, out _);
        var syntax = Run(broken, out _);
        var messages = new[] { structural, syntax }.Select(StructuredOutputValidation.CorrectionMessage).ToArray();

        // Assert: the template, and not a trace of the canary
        Assert.All(messages, message =>
        {
            Assert.StartsWith("Your reply was not valid: ", message, StringComparison.Ordinal);
            Assert.EndsWith(". Reply with only JSON matching the schema.", message, StringComparison.Ordinal);
            Assert.DoesNotContain(Canary, message, StringComparison.Ordinal);
        });
        Assert.Contains(structural, e => e.Kind == StructuredOutputErrorKind.UnexpectedProperty);
        Assert.Contains(structural, e => e.Kind == StructuredOutputErrorKind.NotAllowedValue);
        Assert.Contains(structural, e => e.Kind == StructuredOutputErrorKind.NullNotAllowed);
        Assert.Equal(
            "Your reply was not valid: $ (line 1, position 8): The reply is not valid JSON. Reply with only JSON matching the schema.",
            messages[1]);
    }

    /// <summary>
    ///     Proves the display form includes the location only when there is one.
    /// </summary>
    [Fact]
    public void StructuredOutputError_ToDisplayString_IncludesTheLocationOnlyWhenKnown()
    {
        // Act and assert
        Assert.Equal(
            "$.a (line 2, position 5): bad",
            new StructuredOutputError(StructuredOutputErrorKind.WrongType, "$.a", 2, 5, "bad").ToDisplayString());
        Assert.Equal(
            "$: rule",
            new StructuredOutputError(StructuredOutputErrorKind.BusinessRule, "$", null, null, "rule").ToDisplayString());
    }

    /// <summary>
    ///     Validates a reply against the order schema.
    /// </summary>
    /// <param name="reply">The reply.</param>
    /// <param name="value">The value, when valid.</param>
    /// <param name="rules">The business rule, if any.</param>
    /// <returns>The errors.</returns>
    private static IReadOnlyList<StructuredOutputError> Run(
        string reply,
        out Order? value,
        Func<Order, IEnumerable<string>>? rules = null) =>
        StructuredOutputValidation.Validate(reply, OrderSchema.ToNode(), Strict, rules, out value);

    /// <summary>An allowed level.</summary>
    public enum Level
    {
        /// <summary>Low.</summary>
        Low,

        /// <summary>High.</summary>
        High,
    }

    /// <summary>An order line.</summary>
    /// <param name="Name">The item name.</param>
    /// <param name="Qty">The quantity.</param>
    public sealed record Item(string Name, int Qty);

    /// <summary>An order.</summary>
    public sealed record Order
    {
        /// <summary>Gets the identifier.</summary>
        public required string Id { get; init; }

        /// <summary>Gets the level.</summary>
        public Level Level { get; init; }

        /// <summary>Gets an optional note.</summary>
        public string? Note { get; init; }

        /// <summary>Gets the lines.</summary>
        public required List<Item> Items { get; init; }
    }
}
