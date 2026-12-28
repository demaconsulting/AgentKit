namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     Unit tests for <see cref="StructuredOutputValidation"/>: strict whole-reply deserialization
///     through the prepared contract, the one sanitized located error, the caller rules that run only
///     after it, and - above all - that no text from the reply ever appears in a message.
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
    ///     A valid <see cref="Order"/> reply.
    /// </summary>
    private const string ValidOrder = """{"Id":"A1","Level":"Low","Note":null,"Items":[{"Name":"bolt","Qty":3}]}""";

    /// <summary>
    ///     The contract of <see cref="Order"/>.
    /// </summary>
    private static readonly StructuredOutputContract<Order> OrderContract = StructuredOutputContract.Create<Order>(null, null);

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
    ///     Proves a reply that matches the contract is accepted and read as the type.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_ValidDto_Deserializes()
    {
        // Act
        var errors = Run(ValidOrder, out var order);

        // Assert
        Assert.Empty(errors);
        Assert.Equal("A1", order!.Id);
        Assert.Equal(Level.Low, order.Level);
        Assert.Null(order.Note);
        Assert.Equal(new Item("bolt", 3), Assert.Single(order.Items));
    }

    /// <summary>
    ///     Proves a member the contract does not declare is rejected, without echoing its name.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_ExtraMember_Rejects()
    {
        // Arrange: an extra member whose name is hostile
        var reply = $$"""{"Id":"A1","Level":"Low","Note":null,"Items":[],"{{Canary}}":1}""";

        // Act
        var error = Assert.Single(Run(reply, out var value));

        // Assert
        Assert.Null(value);
        Assert.Equal(StructuredOutputErrorKind.InvalidReply, error.Kind);
        Assert.Equal("$", error.Path);
        Assert.DoesNotContain(Canary, error.ToDisplayString(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a member the C# type leaves optional is nevertheless required: presence is enforced by
    ///     the contract metadata, not by a walk over the reply.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_RequiredMemberMissing_RejectsThroughContractMetadata()
    {
        // Arrange: Level and Note have defaults in C#, and are absent
        const string Reply = """{"Id":"A1","Items":[]}""";

        // Act
        var error = Assert.Single(Run(Reply, out var value));

        // Assert
        Assert.Null(value);
        Assert.Equal(StructuredOutputErrorKind.InvalidReply, error.Kind);
    }

    /// <summary>
    ///     Proves a value of the wrong type is rejected and, when it is inside the contract, located by
    ///     a path of contract names and indexes only.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_WrongType_RejectsWithASafePath()
    {
        // Arrange: a string where the quantity must be a number
        var reply = $$"""{"Id":"A1","Level":"Low","Note":null,"Items":[{"Name":"bolt","Qty":"{{Canary}}"}]}""";

        // Act
        var error = Assert.Single(Run(reply, out _));

        // Assert: the contract's own names, no value
        Assert.Equal("$.Items[0].Qty", error.Path);
        Assert.DoesNotContain(Canary, error.ToDisplayString(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves loose JSON is rejected: duplicate properties, comments, trailing commas, Markdown fences,
    ///     trailing top-level content, and an empty reply.
    /// </summary>
    /// <param name="reply">The reply.</param>
    [Theory]
    [InlineData("""{"Id":"A1","Id":"A2","Level":"Low","Note":null,"Items":[]}""")]
    [InlineData("""{"Id":"A1","Level":"Low",/* c */"Note":null,"Items":[]}""")]
    [InlineData("""{"Id":"A1","Level":"Low","Note":null,"Items":[],}""")]
    [InlineData("```json\n{\"Id\":\"A1\",\"Level\":\"Low\",\"Note\":null,\"Items\":[]}\n```")]
    [InlineData("""{"Id":"A1","Level":"Low","Note":null,"Items":[]} {"Id":"A2"}""")]
    [InlineData("""{"Id":"A1","Level":"Low","Note":null,"Items":[]} trailing""")]
    [InlineData("")]
    [InlineData("   \n ")]
    public void StructuredOutputValidation_Validate_LooseJson_Rejects(string reply)
    {
        // Act
        var error = Assert.Single(Run(reply, out var value));

        // Assert
        Assert.Null(value);
        Assert.Equal(StructuredOutputErrorKind.InvalidReply, error.Kind);
    }

    /// <summary>
    ///     Proves an unsigned integer above <see cref="long.MaxValue"/> is accepted without any custom
    ///     numeric classification.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_UnsignedIntegerAboveInt64_Succeeds()
    {
        // Arrange
        var contract = StructuredOutputContract.Create<Counter>(null, null);

        // Act
        var errors = StructuredOutputValidation.Validate("""{"Total":18446744073709551615}""", contract, null, out var value);

        // Assert
        Assert.Empty(errors);
        Assert.Equal(ulong.MaxValue, value!.Total);
    }

    /// <summary>
    ///     Proves a null root is rejected with one fixed error.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_NullRoot_Rejects()
    {
        // Act
        var error = Assert.Single(Run("null", out var value));

        // Assert
        Assert.Null(value);
        Assert.Equal(StructuredOutputErrorKind.InvalidReply, error.Kind);
        Assert.Equal("$", error.Path);
        Assert.Null(error.Line);
    }

    /// <summary>
    ///     Proves a nullable annotation the framework supports is enforced: null into a non-nullable member.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_NullIntoNonNullableMember_Rejects()
    {
        // Act
        var error = Assert.Single(Run("""{"Id":null,"Level":"Low","Note":null,"Items":[]}""", out _));

        // Assert
        Assert.Equal(StructuredOutputErrorKind.InvalidReply, error.Kind);
        Assert.Equal("$.Id", error.Path);
    }

    /// <summary>
    ///     Pins a documented framework limitation: the nullability of a collection element is not
    ///     enforced by deserialization, so a null element is read as null. A caller who needs the
    ///     guarantee states it in a rule.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_NullCollectionElement_IsAFrameworkLimitation()
    {
        // Act
        var errors = Run("""{"Id":"A1","Level":"Low","Note":null,"Items":[null]}""", out var value);

        // Assert: accepted by deserialization, and the caller's rule is the place to refuse it
        Assert.Empty(errors);
        Assert.Null(Assert.Single(value!.Items));
        var refused = Run(
            """{"Id":"A1","Level":"Low","Note":null,"Items":[null]}""",
            out _,
            order => order.Items.Contains(null!) ? ["Items must not contain null."] : []);
        Assert.Equal(StructuredOutputErrorKind.BusinessRule, Assert.Single(refused).Kind);
    }

    /// <summary>
    ///     Proves the location is a one-based line and a one-based UTF-8 byte column, so a multibyte
    ///     value earlier on the line shifts the column by bytes, not characters.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_Location_IsOneBasedLineAndByteColumn()
    {
        // Arrange: the same error on line 3, once after three ASCII characters and once after three two-byte ones
        const string Head = "{\n  \"Id\": \"a\",\n  \"Level\":\"";
        const string Tail = "\", x}";
        var ascii = Head + "eee" + Tail;
        var multibyte = Head + "ééé" + Tail;

        // Act
        var plain = Assert.Single(Run(ascii, out _));
        var shifted = Assert.Single(Run(multibyte, out _));

        // Assert: one-based, on the third line, and the column moves by bytes (three more), not characters
        Assert.Equal(3, plain.Line);
        Assert.Equal(3, shifted.Line);
        Assert.True(plain.ByteColumn > 0);
        Assert.Equal(plain.ByteColumn + 3, shifted.ByteColumn);
        Assert.Contains("line 3, byte column", shifted.ToDisplayString(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a reply holding an unpaired UTF-16 surrogate, which cannot be encoded as text, is one
    ///     fixed invalid-reply error rather than an exception - in a value, in a property name, and as
    ///     the whole reply, for a lone high and a lone low surrogate.
    /// </summary>
    /// <param name="surrogate">The lone surrogate.</param>
    [Theory]
    [InlineData('\uD800')]
    [InlineData('\uDC00')]
    public void StructuredOutputValidation_Validate_LoneSurrogate_IsOneFixedInvalidReplyError(char surrogate)
    {
        // Arrange: the surrogate in a value, in a property name, and as the whole reply
        var replies = new[]
        {
            $$"""{"Id":"A{{surrogate}}1","Level":"Low","Note":null,"Items":[]}""",
            $$"""{"Id":"A1","Level":"Low","Note":null,"Items":[],"x{{surrogate}}":1}""",
            surrogate.ToString(),
        };

        // Act and assert
        foreach (var reply in replies)
        {
            var errors = Run(reply, out var value);

            var error = Assert.Single(errors);
            Assert.Null(value);
            Assert.Equal(StructuredOutputErrorKind.InvalidReply, error.Kind);
            Assert.Equal("The reply could not be deserialized as the required output type.", error.Message);
            Assert.Equal("$", error.Path);
            Assert.DoesNotContain(surrogate, error.ToDisplayString());
        }
    }

    /// <summary>
    ///     Proves the framework exception's message, which can quote the reply, is never copied.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_Message_NeverCopiesTheFrameworkException()
    {
        // Arrange: a syntax error and a type error that the framework describes by quoting
        var replies = new[]
        {
            $"{{\"Id\": {Canary}}}",
            $$"""{"Id":"A1","Level":"{{Canary}}","Note":null,"Items":[]}""",
        };

        // Act and assert
        foreach (var reply in replies)
        {
            var error = Assert.Single(Run(reply, out _));
            Assert.Equal("The reply could not be deserialized as the required output type.", error.Message);
            Assert.DoesNotContain(Canary, error.ToDisplayString(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///     Proves unsafe property names and values never enter an error or a correction, whatever
    ///     position they take in the reply.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_UnsafePropertyNamesAndValues_NeverEnterCorrectionText()
    {
        // Arrange: the canary as a nested unknown member name, an enum value, a number, and a key
        var replies = new[]
        {
            $$"""{"Id":"A1","Level":"Low","Note":null,"Items":[{"Name":"b","Qty":1,"{{Canary}}":2}]}""",
            $$"""{"Id":"A1","Level":"{{Canary}}","Note":null,"Items":[]}""",
            $$"""{"Id":"A1","Level":"Low","Note":null,"Items":[{"Name":"b","Qty":{{Canary}}}]}""",
            $$$"""{"{{{Canary}}}":{"{{{Canary}}}":[{{{Canary}}}]}}""",
        };

        // Act and assert
        foreach (var reply in replies)
        {
            var errors = Run(reply, out _);
            Assert.NotEmpty(errors);
            Assert.All(errors, error => Assert.DoesNotContain(Canary, error.ToDisplayString(), StringComparison.Ordinal));
            Assert.DoesNotContain(Canary, StructuredOutputValidation.CorrectionMessage(errors), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///     Proves the caller's rules run only on a reply that deserialized.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_CallerRules_RunOnlyAfterDeserializationSucceeds()
    {
        // Arrange
        var calls = 0;
        IEnumerable<string> Rules(Order order)
        {
            calls++;
            return ["rule broken"];
        }

        // Act: an invalid reply does not run the rule, a valid one does
        var invalid = Run("""{"Id":1}""", out _, Rules);
        var rejected = Run(ValidOrder, out var value, Rules);

        // Assert
        Assert.Equal(1, calls);
        Assert.Null(value);
        Assert.DoesNotContain(invalid, error => error.Kind == StructuredOutputErrorKind.BusinessRule);
        var error = Assert.Single(rejected);
        Assert.Equal(StructuredOutputErrorKind.BusinessRule, error.Kind);
        Assert.Equal("rule broken", error.Message);
    }

    /// <summary>
    ///     Proves the caller's rule output is bounded: blank messages are dropped first and at most 20
    ///     of the others are taken (an endless run of real messages stops), each message is cut at 200
    ///     characters before it is processed, and control characters are replaced.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_CallerRules_EnumerationAndMessagesAreBounded()
    {
        // Arrange: an endless enumeration whose entries are long, multi-line, or blank
        var inspected = 0;
        IEnumerable<string> Rules(Order order)
        {
            inspected++;
            yield return "line one\nline two";
            yield return new string('x', 500);
            yield return "  ";
            foreach (var number in Enumerable.Range(0, int.MaxValue))
            {
                inspected++;
                yield return $"rule {number}";
            }
        }

        // Act
        var errors = Run(ValidOrder, out var value, Rules);

        // Assert: the blank one dropped and not counted, 20 messages taken, text flattened and cut
        Assert.Null(value);
        Assert.Equal(StructuredOutputValidation.MaxErrors, errors.Count);
        Assert.Equal(StructuredOutputValidation.MaxErrors - 1, inspected);
        Assert.All(errors, error => Assert.Equal(StructuredOutputErrorKind.BusinessRule, error.Kind));
        Assert.Equal("line one line two", errors[0].Message);
        Assert.Equal(StructuredOutputValidation.MaxRuleMessageLength, errors[1].Message.Length);
        Assert.Equal("rule 0", errors[2].Message);
    }

    /// <summary>
    ///     Proves blank messages cannot hide a real failure: twenty blank messages followed by one real
    ///     message still fail, and the real message is the only error.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_CallerRules_BlankMessagesDoNotHideARealFailure()
    {
        // Arrange: more blank entries than the bound, then one real failure
        IEnumerable<string> Rules(Order order) =>
            [.. Enumerable.Repeat(" ", StructuredOutputValidation.MaxErrors), "", "real failure"];

        // Act
        var errors = Run(ValidOrder, out var value, Rules);

        // Assert
        Assert.Null(value);
        var error = Assert.Single(errors);
        Assert.Equal(StructuredOutputErrorKind.BusinessRule, error.Kind);
        Assert.Equal("real failure", error.Message);
    }

    /// <summary>
    ///     Proves a rule that yields only blank messages has found nothing wrong.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_CallerRules_OnlyBlankMessages_Pass()
    {
        // Act
        var errors = Run(ValidOrder, out var value, _ => ["", "  ", "\t\n"]);

        // Assert
        Assert.Empty(errors);
        Assert.Equal("A1", value!.Id);
    }

    /// <summary>
    ///     Proves an endless run of blank messages terminates at the inspection bound and fails
    ///     closed: the unread tail is not treated as passed, and the one error quotes no caller text.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_CallerRules_EndlessBlankMessages_FailClosed()
    {
        // Arrange: a lazy validator that is effectively endless and yields only blank strings
        var inspected = 0;
        IEnumerable<string> Rules(Order order)
        {
            foreach (var _ in Enumerable.Range(0, int.MaxValue))
            {
                inspected++;
                yield return " ";
            }
        }

        // Act
        var errors = Run(ValidOrder, out var value, Rules);

        // Assert: one bound plus the entry that proved the list continues was read; the reply is refused
        Assert.Equal(StructuredOutputValidation.MaxInspectedRuleMessages + 1, inspected);
        Assert.Null(value);
        var error = Assert.Single(errors);
        Assert.Equal(StructuredOutputErrorKind.BusinessRule, error.Kind);
        Assert.Equal(
            "The validator reported more than 1,000 entries, which is more than are inspected.",
            error.Message);
    }

    /// <summary>
    ///     Proves the inspection bound is exact: a real failure that is the last inspected entry is
    ///     reported as itself, one entry later the list is refused for its length, and a finite list of
    ///     exactly the bound's worth of blanks passes.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_CallerRules_InspectionBound_IsExact()
    {
        // Arrange: blanks followed by a real failure, and a finite list of blanks only
        var bound = StructuredOutputValidation.MaxInspectedRuleMessages;
        IEnumerable<string> LastInspected(Order order) =>
            [.. Enumerable.Repeat(" ", bound - 1), "real failure"];
        IEnumerable<string> FirstBeyond(Order order) =>
            [.. Enumerable.Repeat(" ", bound), "real failure"];
        IEnumerable<string> OnlyBlanks(Order order) => [.. Enumerable.Repeat(" ", bound)];

        // Act
        var lastInspected = Run(ValidOrder, out var lastValue, LastInspected);
        var firstBeyond = Run(ValidOrder, out var beyondValue, FirstBeyond);
        var onlyBlanks = Run(ValidOrder, out var blanksValue, OnlyBlanks);

        // Assert
        Assert.Null(lastValue);
        Assert.Equal("real failure", Assert.Single(lastInspected).Message);
        Assert.Null(beyondValue);
        Assert.Equal(
            "The validator reported more than 1,000 entries, which is more than are inspected.",
            Assert.Single(firstBeyond).Message);
        Assert.Empty(onlyBlanks);
        Assert.Equal("A1", blanksValue!.Id);
    }

    /// <summary>
    ///     Proves a rule that finds nothing wrong yields the value, and a rule that throws propagates
    ///     rather than becoming a model-correction failure.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_Rules_AcceptOrPropagate()
    {
        // Act
        var errors = Run(ValidOrder, out var value, order => order.Id == "A1" ? [] : ["wrong id"]);

        // Assert
        Assert.Empty(errors);
        Assert.Equal("A1", value!.Id);
        Assert.Throws<InvalidOperationException>(
            () => Run(ValidOrder, out _, _ => throw new InvalidOperationException("the caller's bug")));
    }

    /// <summary>
    ///     Proves the returned error list is a read-only snapshot.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_Errors_AreAReadOnlySnapshot()
    {
        // Act
        var errors = Run(ValidOrder, out _, _ => ["one"]);
        var invalid = Run("{", out _);

        // Assert: neither can be mutated through a cast
        Assert.IsNotType<List<StructuredOutputError>>(errors);
        Assert.IsNotType<List<StructuredOutputError>>(invalid);
        Assert.Throws<NotSupportedException>(() => ((IList<StructuredOutputError>)errors).Add(errors[0]));
        Assert.Throws<NotSupportedException>(() => ((IList<StructuredOutputError>)invalid).Clear());
    }

    /// <summary>
    ///     Proves a reply longer than the limit is refused before it is deserialized, as one error that
    ///     states the limit and quotes nothing, while a reply exactly at the limit is still read.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_Validate_ReplyLongerThanTheLimit_IsRefusedWithoutDeserializing()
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
        Assert.Equal(StructuredOutputErrorKind.InvalidReply, error.Kind);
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
    ///     Proves the correction message is exactly the specified template over the errors, and that
    ///     none of a hostile reply's text can reach it.
    /// </summary>
    [Fact]
    public void StructuredOutputValidation_CorrectionMessage_IsTheTemplateAndNeverContainsReplyText()
    {
        // Arrange
        var broken = Run($"{{\"Id\": {Canary}}}", out _);
        var typed = Run($$"""{"Id":"A1","Level":"Low","Note":null,"Items":[{"Name":"b","Qty":"{{Canary}}"}]}""", out _);

        // Act
        var messages = new[] { broken, typed }.Select(StructuredOutputValidation.CorrectionMessage).ToArray();

        // Assert: the template, and not a trace of the canary
        Assert.All(messages, message =>
        {
            Assert.StartsWith("Your reply was not valid: ", message, StringComparison.Ordinal);
            Assert.EndsWith(". Reply with only JSON matching the schema.", message, StringComparison.Ordinal);
            Assert.DoesNotContain(Canary, message, StringComparison.Ordinal);
        });
        Assert.StartsWith(
            "Your reply was not valid: $.Items[0].Qty (line 1, byte column ",
            messages[1],
            StringComparison.Ordinal);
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
            .Select(_ => new StructuredOutputError(StructuredOutputErrorKind.BusinessRule, "$", null, null, new string('x', 300)))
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
        Assert.Equal(0, manyMessage.Count(c => c == 'x') % 300);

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
            "$.a (line 2, byte column 5): bad",
            new StructuredOutputError(StructuredOutputErrorKind.InvalidReply, "$.a", 2, 5, "bad").ToDisplayString());
        Assert.Equal(
            "$: rule",
            new StructuredOutputError(StructuredOutputErrorKind.BusinessRule, "$", null, null, "rule").ToDisplayString());
    }

    /// <summary>
    ///     Validates a reply against the order contract.
    /// </summary>
    /// <param name="reply">The reply.</param>
    /// <param name="value">The value, when valid.</param>
    /// <param name="rules">The business rule, if any.</param>
    /// <returns>The errors.</returns>
    private static IReadOnlyList<StructuredOutputError> Run(
        string reply,
        out Order? value,
        Func<Order, IEnumerable<string>>? rules = null) =>
        StructuredOutputValidation.Validate(reply, OrderContract, rules, out value);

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
