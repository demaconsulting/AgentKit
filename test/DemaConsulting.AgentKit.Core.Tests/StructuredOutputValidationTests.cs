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
    ///     The longest a correction message may be: the template around a description of at most
    ///     the budget, plus the separator and the words saying the description is incomplete.
    /// </summary>
    private static readonly int MaxCorrectionLength =
        "Your reply was not valid: ".Length
        + StructuredOutputValidation.MaxCorrectionDetailLength
        + "; further problems omitted".Length
        + ". Reply with only JSON matching the schema.".Length;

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
    ///     Proves an integer above the signed 64-bit maximum is accepted by the schema walk, so a target
    ///     that can hold it (an unsigned 64-bit property) reads it, and one that cannot is refused by the
    ///     serializer gate rather than reported as "not an integer".
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_UnsignedIntegerAboveInt64_IsAnIntegerForTheWalk()
    {
        // Arrange: ulong.MaxValue, which no Int64 holds
        const string Big = "18446744073709551615";
        var counterSchema = StructuredOutputSchema.Create(typeof(Counter), Strict, null);

        // Act
        var accepted = StructuredOutputValidation.Validate(
            $$"""{"Total":{{Big}}}""",
            counterSchema.ToNode(),
            Strict,
            (Func<Counter, IEnumerable<string>>?)null,
            out Counter? counter);
        var refused = Assert.Single(Run($$"""{"Id":"A1","Level":"Low","Note":null,"Items":[{"Name":"b","Qty":{{Big}}}]}""", out _));

        // Assert: a ulong target reads it; an Int32 target is refused by the serializer gate, not the walk
        Assert.Empty(accepted);
        Assert.Equal(ulong.MaxValue, counter!.Total);
        Assert.Equal(StructuredOutputErrorKind.WrongType, refused.Kind);
        Assert.Equal("$.Items[0].Qty", refused.Path);
        Assert.NotEqual("Expected integer but found number", refused.Message);
        Assert.DoesNotContain(Big, refused.ToDisplayString(), StringComparison.Ordinal);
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
    ///     Proves a reply with a huge number of unexpected properties is reported with exactly the
    ///     capped number of errors, none of which echoes a name, and that the correction made from them
    ///     is bounded.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_HugeObjectOfUnexpectedProperties_IsCappedAndStopsTraversal()
    {
        // Arrange: a valid order plus 50,000 unexpected properties, one named with the canary
        var extra = string.Join(",", Enumerable.Range(0, 50_000).Select(i => $"\"k{i}\":{i}"));
        var reply = $$"""{"Id":"A1","Level":"Low","Note":null,"Items":[],"{{Canary}}":1,{{extra}}}""";

        // Act
        var errors = Run(reply, out var value);
        var correction = StructuredOutputValidation.CorrectionMessage(errors);

        // Assert: exactly the cap, all unexpected-property errors, and no name echoed
        Assert.Equal(StructuredOutputValidation.MaxErrors, errors.Count);
        Assert.All(errors, error => Assert.Equal(StructuredOutputErrorKind.UnexpectedProperty, error.Kind));
        Assert.Null(value);
        Assert.DoesNotContain(Canary, correction, StringComparison.Ordinal);
        Assert.True(correction.Length <= MaxCorrectionLength);
    }

    /// <summary>
    ///     Proves an array of a huge number of wrong items is reported with exactly the capped number
    ///     of errors, and that traversal stops at the cap: walking the array costs no more than
    ///     leaving the same array unvisited.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_HugeArrayOfWrongItems_IsCapped()
    {
        // Arrange: 30,000 wrong items (numbers where objects are expected) in the walked array, and
        // the identical array under an unexpected property, which the walk never enters
        var items = string.Join(",", Enumerable.Repeat("1", 30_000));
        var walked = $$"""{"Id":"A1","Level":"Low","Note":null,"Items":[{{items}}]}""";
        var skipped = $$"""{"Id":"A1","Level":"Low","Note":null,"Items":[],"Zed":[{{items}}]}""";

        // Act: the count of errors
        var errors = Run(walked, out _);

        // Assert: the cap, and the first items are the ones reported
        Assert.Equal(StructuredOutputValidation.MaxErrors, errors.Count);
        Assert.Equal("$.Items[0]", errors[0].Path);
        Assert.True(StructuredOutputValidation.CorrectionMessage(errors).Length <= MaxCorrectionLength);

        // Assert: traversal stopped at the cap. Both replies cost the same to parse and index, so any
        // allocation beyond the skipped one is the walk's, and a walk that stopped at the cap adds
        // next to nothing, where one that visited every item would roughly double it.
        _ = Run(walked, out _);
        _ = Run(skipped, out _);
        var walkedBytes = AllocatedBy(() => Run(walked, out _));
        var skippedBytes = AllocatedBy(() => Run(skipped, out _));
        Assert.True(
            walkedBytes < skippedBytes * 1.2,
            $"Walking the capped array allocated {walkedBytes:N0} bytes against {skippedBytes:N0} for not walking it.");
    }

    /// <summary>
    ///     Proves containers nested inside a container, each holding a huge number of unexpected
    ///     properties, are still capped as a whole.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_NestedHugeContainers_AreCapped()
    {
        // Arrange: three items, each carrying 20,000 unexpected properties
        var extra = string.Join(",", Enumerable.Range(0, 20_000).Select(i => $"\"k{i}\":{i}"));
        var item = $$"""{"Name":"n","Qty":1,{{extra}}}""";
        var reply = $$"""{"Id":"A1","Level":"Low","Note":null,"Items":[{{item}},{{item}},{{item}}]}""";

        // Act
        var errors = Run(reply, out _);

        // Assert
        Assert.Equal(StructuredOutputValidation.MaxErrors, errors.Count);
        Assert.All(errors, error => Assert.Equal(StructuredOutputErrorKind.UnexpectedProperty, error.Kind));
        Assert.True(StructuredOutputValidation.CorrectionMessage(errors).Length <= MaxCorrectionLength);
    }

    /// <summary>
    ///     Proves a reply longer than the limit is refused before it is parsed, as one error that
    ///     states the limit and quotes nothing, while a reply exactly at the limit is still read.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_ReplyLongerThanTheLimit_IsRefusedWithoutParsing()
    {
        // Arrange: valid JSON exactly at the limit, and the same reply one character over
        var calls = 0;
        IEnumerable<string> Rules(Order order)
        {
            calls++;
            return [];
        }

        const string Head = "{\"Id\":\"";
        const string Tail = "\",\"Level\":\"Low\",\"Note\":null,\"Items\":[]}";
        var atLimit = Head + new string('a', StructuredOutputValidation.MaxReplyLength - Head.Length - Tail.Length) + Tail;
        var overLimit = atLimit + " ";

        // Act
        var refused = Run(overLimit, out var refusedValue, Rules);
        var accepted = Run(atLimit, out var acceptedValue, Rules);

        // Assert: refused up front with the limit stated, the rule never consulted for it
        var error = Assert.Single(refused);
        Assert.Equal(StructuredOutputErrorKind.InvalidJson, error.Kind);
        Assert.Equal("$", error.Path);
        Assert.Contains("1,048,576", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("aaaa", error.Message, StringComparison.Ordinal);
        Assert.Null(refusedValue);

        // At the limit the reply is read normally, and the rule ran only for it
        Assert.Equal(StructuredOutputValidation.MaxReplyLength, atLimit.Length);
        Assert.Empty(accepted);
        Assert.NotNull(acceptedValue);
        Assert.Equal(1, calls);
    }

    /// <summary>
    ///     Proves a correction built from far more errors than the cap, each very long, is bounded,
    ///     says it is incomplete, and still starts and ends exactly as the template specifies.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_CorrectionMessage_ManyLongErrors_IsBoundedAndKeepsTheTemplate()
    {
        // Arrange: 1,000 errors of 300 characters, and one single error longer than the whole budget
        var many = Enumerable.Range(0, 1_000)
            .Select(i => new StructuredOutputError(StructuredOutputErrorKind.BusinessRule, "$", null, null, new string('x', 300)))
            .ToArray();
        var single = new[]
        {
            new StructuredOutputError(StructuredOutputErrorKind.BusinessRule, "$", null, null, new string('y', 50_000)),
        };

        // Act
        var manyMessage = StructuredOutputValidation.CorrectionMessage(many);
        var singleMessage = StructuredOutputValidation.CorrectionMessage(single);

        // Assert
        foreach (var message in new[] { manyMessage, singleMessage })
        {
            Assert.StartsWith("Your reply was not valid: ", message, StringComparison.Ordinal);
            Assert.EndsWith(". Reply with only JSON matching the schema.", message, StringComparison.Ordinal);
            Assert.Contains("further problems omitted", message, StringComparison.Ordinal);
            Assert.True(message.Length <= MaxCorrectionLength);
        }

        // Cut between errors: whole errors only, never a partial one
        Assert.Equal(0, (manyMessage.Count(c => c == 'x')) % 300);

        // A short list is not marked as incomplete
        Assert.DoesNotContain(
            "omitted",
            StructuredOutputValidation.CorrectionMessage(many.Take(3).ToArray()),
            StringComparison.Ordinal);

        // More than the cap of short errors fits the size budget, yet only the capped number is described
        var shortErrors = Enumerable.Range(0, 100)
            .Select(i => new StructuredOutputError(StructuredOutputErrorKind.BusinessRule, "$", null, null, $"e{i:D3}"))
            .ToArray();
        var capped = StructuredOutputValidation.CorrectionMessage(shortErrors);
        Assert.Equal(StructuredOutputValidation.MaxErrors, capped.Split("$: e").Length - 1);
        Assert.Contains("further problems omitted", capped, StringComparison.Ordinal);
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
    ///     Measures the bytes the current thread allocates while an action runs.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <returns>The bytes allocated.</returns>
    private static long AllocatedBy(Action action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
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

    /// <summary>A counter holding an unsigned 64-bit total.</summary>
    /// <param name="Total">The total.</param>
    public sealed record Counter(ulong Total);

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
