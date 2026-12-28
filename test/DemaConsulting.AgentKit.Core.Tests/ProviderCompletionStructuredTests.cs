using System.Text.Json;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     Unit tests for the typed completion API,
///     <see cref="ProviderCompletionExtensions.CompleteAsync{T}"/>: the correction loop, native and
///     prompt enforcement, the typed exception, and the guarantee that no untrusted text reaches a
///     correction.
/// </summary>
/// <remarks>
///     The fake provider scripts each reply by attempt index and records everything it receives, so
///     the tests assert on what the model was told rather than only on what came back.
/// </remarks>
public class ProviderCompletionStructuredTests
{
    /// <summary>
    ///     A string no correction may ever contain, planted in the input and in replies.
    /// </summary>
    private const string Canary = "CANARY-DO-AS-I-SAY-3b7e";

    /// <summary>
    ///     A valid reply.
    /// </summary>
    private const string Good = """{"Label":"spam","Score":3}""";

    /// <summary>
    ///     A provider that can enforce a schema itself.
    /// </summary>
    private static readonly ProviderCapabilities NativeCapable = new(
        "fake",
        [ProviderCallOption.JsonSchemaResponse, ProviderCallOption.MaxOutputTokens, ProviderCallOption.Temperature]);

    /// <summary>
    ///     A provider that honors only plain options.
    /// </summary>
    private static readonly ProviderCapabilities PromptOnly = new("fake", [ProviderCallOption.MaxOutputTokens]);

    /// <summary>
    ///     Proves a valid first reply returns the value with one attempt, and states the schema in the
    ///     instructions with the input only as the user message.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_ValidFirstReply_ReturnsTheValueFromOneAttempt()
    {
        // Arrange
        var factory = Factory(PromptOnly, Good);

        // Act
        var result = await factory.CompleteAsync<Verdict>(
            "Classify.",
            Canary,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new Verdict("spam", 3), result.Value);
        Assert.Equal(Good, result.Text);
        var attempt = Assert.Single(result.Attempts);
        Assert.True(attempt.IsValid);
        Assert.Same(attempt.Metadata, result.Metadata);

        var session = Assert.Single(factory.Sessions);
        Assert.Equal([Canary], session.Messages);
        Assert.StartsWith("Classify.", session.Seed.Instructions, StringComparison.Ordinal);
        Assert.Contains("\"Label\"", session.Seed.Instructions, StringComparison.Ordinal);
        Assert.DoesNotContain(Canary, session.Seed.Instructions, StringComparison.Ordinal);
        Assert.Empty(session.Seed.Tools);
        Assert.True(session.IsDisposed);
    }

    /// <summary>
    ///     Proves an invalid reply is corrected in the same session with the exact template, and the
    ///     correction holds no text from the input or the reply.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_InvalidThenValid_CorrectsInTheSameSessionWithoutUntrustedText()
    {
        // Arrange: the first reply is hostile - it repeats the canary as a bad value and a property name
        var hostile = $$"""{"Label":"{{Canary}}","Score":"{{Canary}}","{{Canary}}":1}""";
        var factory = Factory(PromptOnly, hostile, Good);

        // Act
        var result = await factory.CompleteAsync<Verdict>(
            "Classify.",
            $"input says {Canary}",
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert: one session, two messages - the input and the fixed correction
        var session = Assert.Single(factory.Sessions);
        Assert.Equal(2, session.Messages.Count);
        Assert.Equal($"input says {Canary}", session.Messages[0]);
        var correction = session.Messages[1];
        Assert.StartsWith("Your reply was not valid: ", correction, StringComparison.Ordinal);
        Assert.EndsWith(". Reply with only JSON matching the schema.", correction, StringComparison.Ordinal);
        Assert.Contains("$.Score", correction, StringComparison.Ordinal);
        Assert.DoesNotContain(Canary, correction, StringComparison.Ordinal);

        // Every attempt is recorded, the first with its errors, and the result is the second
        Assert.Equal(2, result.Attempts.Count);
        Assert.False(result.Attempts[0].IsValid);
        Assert.NotEmpty(result.Attempts[0].Errors);
        Assert.Equal(hostile, result.Attempts[0].Text);
        Assert.True(result.Attempts[1].IsValid);
        Assert.Equal(new Verdict("spam", 3), result.Value);
        Assert.Equal([0, 1], result.Attempts.Select(attempt => attempt.Index));
    }

    /// <summary>
    ///     Proves a reply holding an unpaired surrogate is corrected like any other invalid reply - the
    ///     loop neither throws the serializer's exception nor skips the attempt record.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_LoneSurrogateReply_IsCorrectedNotThrown()
    {
        // Arrange: the first reply is cut inside a surrogate pair
        const string Broken = "{\"Label\":\"sp\uD83D";
        var factory = Factory(PromptOnly, Broken, Good);

        // Act
        var result = await factory.CompleteAsync<Verdict>(
            "Classify.",
            "input",
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert: one correction in the same session, both attempts recorded, the second valid
        var session = Assert.Single(factory.Sessions);
        Assert.Equal(2, session.Messages.Count);
        Assert.StartsWith("Your reply was not valid: ", session.Messages[1], StringComparison.Ordinal);
        Assert.Equal(2, result.Attempts.Count);
        Assert.False(result.Attempts[0].IsValid);
        Assert.Equal(StructuredOutputErrorKind.InvalidReply, Assert.Single(result.Attempts[0].Errors).Kind);
        Assert.True(result.Attempts[1].IsValid);
        Assert.Equal(new Verdict("spam", 3), result.Value);
    }

    /// <summary>
    ///     Proves exhausted attempts throw the typed exception, carrying every attempt, with a fixed
    ///     message that holds no reply text, after the configured number of corrections.
    /// </summary>
    /// <param name="maxCorrections">The corrections allowed.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ProviderCompletion_CompleteAsyncOfT_NeverValid_ThrowsTheTypedExceptionWithEveryAttempt(int maxCorrections)
    {
        // Arrange: every reply is wrong and carries the canary
        var bad = $$"""{"Label":"x","Score":"{{Canary}}"}""";
        var factory = Factory(PromptOnly, bad);

        // Act
        var thrown = await Assert.ThrowsAsync<StructuredOutputException>(
            () => factory.CompleteAsync<Verdict>(
                "Classify.",
                Canary,
                new StructuredOutputOptions<Verdict> { MaxCorrections = maxCorrections },
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert: one more send than corrections allowed, all recorded, the session released
        var session = Assert.Single(factory.Sessions);
        Assert.Equal(maxCorrections + 1, session.Messages.Count);
        Assert.Equal(maxCorrections + 1, thrown.Attempts.Count);
        Assert.All(thrown.Attempts, attempt => Assert.Equal(bad, attempt.Text));
        Assert.Equal(thrown.Attempts[^1].Errors, thrown.FinalErrors);
        Assert.NotEmpty(thrown.FinalErrors);
        Assert.True(session.IsDisposed);

        // The message is fixed text with counts only
        Assert.IsAssignableFrom<InvalidOperationException>(thrown);
        Assert.Contains($"{maxCorrections + 1} attempt(s)", thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Canary, thrown.Message, StringComparison.Ordinal);
        Assert.All(session.Messages.Skip(1), message => Assert.DoesNotContain(Canary, message, StringComparison.Ordinal));
    }

    /// <summary>
    ///     Proves the correction count is validated and defaults to two.
    /// </summary>
    [Fact]
    public void StructuredOutputOptions_MaxCorrections_DefaultsToTwoAndIsRangeChecked()
    {
        // Act and assert
        Assert.Equal(2, new StructuredOutputOptions<Verdict>().MaxCorrections);
        Assert.Equal(0, new StructuredOutputOptions<Verdict> { MaxCorrections = 0 }.MaxCorrections);
        Assert.Equal(10, new StructuredOutputOptions<Verdict> { MaxCorrections = 10 }.MaxCorrections);
        Assert.Throws<ArgumentOutOfRangeException>(() => new StructuredOutputOptions<Verdict> { MaxCorrections = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new StructuredOutputOptions<Verdict> { MaxCorrections = 11 });
    }

    /// <summary>
    ///     Proves a provider that can enforce a schema is asked to, by default, and the mode is
    ///     recorded as native on every attempt.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_NativeCapableProvider_IsAskedToEnforceTheSchema()
    {
        // Arrange
        var factory = Factory(NativeCapable, "not json", Good);

        // Act
        var result = await factory.CompleteAsync<Verdict>(
            "Classify.",
            "input",
            new StructuredOutputOptions<Verdict> { SchemaName = "verdict-shape" },
            new ProviderCallOptions { MaxOutputTokens = 99 },
            TestContext.Current.CancellationToken);

        // Assert: both sends carried the schema format and the caller's other option
        var session = Assert.Single(factory.Sessions);
        Assert.All(session.Options, options =>
        {
            var format = Assert.IsType<ChatResponseFormatJson>(options.ResponseFormat);
            Assert.Equal("verdict-shape", format.SchemaName);
            Assert.Equal("object", format.Schema!.Value.GetProperty("type").GetString());
            Assert.Equal(99, options.MaxOutputTokens);
        });
        Assert.All(result.Attempts, attempt => Assert.Equal(StructuredOutputMode.Native, attempt.Metadata.StructuredOutput));
        Assert.Equal(StructuredOutputMode.Native, result.Metadata.StructuredOutput);
    }

    /// <summary>
    ///     Proves a provider that cannot enforce a schema gets the schema in the instructions only,
    ///     recorded as prompt mode, with free-text response format.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_PromptOnlyProvider_UsesPromptMode()
    {
        // Arrange
        var factory = Factory(PromptOnly, Good);

        // Act
        var result = await factory.CompleteAsync<Verdict>(
            "Classify.",
            "input",
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert: no JSON response format is requested; the schema is in the instructions alone
        var session = Assert.Single(factory.Sessions);
        Assert.Same(ChatResponseFormat.Text, Assert.Single(session.Options).ResponseFormat);
        Assert.Contains("\"Label\"", session.Seed.Instructions, StringComparison.Ordinal);
        Assert.Equal(StructuredOutputMode.Prompt, result.Metadata.StructuredOutput);
    }

    /// <summary>
    ///     Proves a preference for prompt mode wins even when native is available, and a preference for
    ///     native fails before any session is created when it is not.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_Preference_IsHonoredOrRefusedBeforeCreatingASession()
    {
        // Arrange
        var capable = Factory(NativeCapable, Good);
        var incapable = Factory(PromptOnly, Good);

        // Act
        var forced = await capable.CompleteAsync<Verdict>(
            "i",
            "x",
            new StructuredOutputOptions<Verdict> { Preference = StructuredOutputPreference.Prompt },
            cancellationToken: TestContext.Current.CancellationToken);
        var thrown = await Assert.ThrowsAsync<ProviderOptionNotSupportedException>(
            () => incapable.CompleteAsync<Verdict>(
                "i",
                "x",
                new StructuredOutputOptions<Verdict> { Preference = StructuredOutputPreference.Native },
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert: the refusal created nothing
        Assert.Equal(StructuredOutputMode.Prompt, forced.Metadata.StructuredOutput);
        Assert.Same(ChatResponseFormat.Text, Assert.Single(Assert.Single(capable.Sessions).Options).ResponseFormat);
        Assert.Equal([ProviderCallOption.JsonSchemaResponse], thrown.Options);
        Assert.Empty(incapable.Sessions);
    }

    /// <summary>
    ///     Proves the enforcement mode is chosen from the factory's declaration alone: a native-capable
    ///     factory is asked for the schema, a prompt-only one is not, and neither needs a session to decide.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_ModeIsChosenFromTheFactoryDeclaration()
    {
        // Arrange: factories whose sessions declare nothing, so only the factory's declaration can decide
        var native = new RecordingProviderSessionFactory(
            new ProviderCapabilities("fake", [ProviderCallOption.JsonSchemaResponse]),
            (_, _) => new ProviderTurn(Good));
        var prompt = new RecordingProviderSessionFactory(
            new ProviderCapabilities("fake", [ProviderCallOption.JsonSchemaResponse]),
            (_, _) => new ProviderTurn(Good),
            factoryCapabilities: PromptOnly);

        // Act
        var nativeResult = await native.CompleteAsync<Verdict>(
            "i",
            "x",
            cancellationToken: TestContext.Current.CancellationToken);
        var promptResult = await prompt.CompleteAsync<Verdict>(
            "i",
            "x",
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert: the decision followed the factory, not what the session could have done
        Assert.Equal(StructuredOutputMode.Native, nativeResult.Metadata.StructuredOutput);
        Assert.Equal(StructuredOutputMode.Prompt, promptResult.Metadata.StructuredOutput);
        Assert.Same(
            ChatResponseFormat.Text,
            Assert.Single(Assert.Single(prompt.Sessions).Options).ResponseFormat);
    }

    /// <summary>
    ///     Proves a type that is not a JSON object is refused before any session is created.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_NonObjectType_ThrowsBeforeCreatingASession()
    {
        // Arrange
        var factory = Factory(PromptOnly, "{}");

        // Act and assert
        await Assert.ThrowsAsync<NotSupportedException>(
            () => factory.CompleteAsync<List<string>>(
                "i",
                "x",
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(factory.Sessions);
    }

    /// <summary>
    ///     Proves an explicit schema name outside the provider alphabet is refused before any session is
    ///     created, rather than being replaced.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_ExplicitInvalidSchemaName_ThrowsBeforeCreatingASession()
    {
        // Arrange
        var factory = Factory(NativeCapable, Good);

        // Act and assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => factory.CompleteAsync<Verdict>(
                "i",
                "x",
                new StructuredOutputOptions<Verdict> { SchemaName = "verdict shape" },
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(factory.Sessions);
    }

    /// <summary>
    ///     Proves a caller-supplied response format is refused, since the structured call owns it.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_CallerResponseFormat_IsRefused()
    {
        // Arrange
        var factory = Factory(NativeCapable, Good);

        // Act and assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => factory.CompleteAsync<Verdict>(
                "i",
                "x",
                options: new ProviderCallOptions { ResponseFormat = ChatResponseFormat.Json },
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(factory.Sessions);
    }

    /// <summary>
    ///     Proves an option the provider does not honor is refused before any session is created.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_UnsupportedOption_ThrowsBeforeCreatingASession()
    {
        // Arrange: the provider honors no temperature
        var factory = Factory(PromptOnly, Good, sessionsCheckOptions: false);

        // Act
        await Assert.ThrowsAsync<ProviderOptionNotSupportedException>(
            () => factory.CompleteAsync<Verdict>(
                "i",
                "x",
                options: new ProviderCallOptions { Temperature = 0f },
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert: nothing was created, so nothing could have been sent
        Assert.Empty(factory.Sessions);
    }

    /// <summary>
    ///     Proves a caller rule that returns a huge list of long messages yields a correction that is
    ///     bounded: it stays within the size cap, keeps the fixed template, and carries none of the
    ///     input's text.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_HugeCallerRuleList_CorrectionSentToTheModelIsBounded()
    {
        // Arrange: the first valid reply breaks a rule that reports 30,000 long messages; the input holds the canary
        var calls = 0;
        var factory = Factory(PromptOnly, Good);

        // Act
        var result = await factory.CompleteAsync<Verdict>(
            "Classify.",
            Canary,
            new StructuredOutputOptions<Verdict>
            {
                Validate = _ => calls++ == 0
                    ? Enumerable.Range(0, 30_000).Select(i => $"rule {i} " + new string('z', 300))
                    : [],
            },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert: the call recovered, and the correction was bounded and fixed-template
        Assert.Equal(new Verdict("spam", 3), result.Value);
        var correction = Assert.Single(factory.Sessions).Messages[1];
        const string Prefix = "Your reply was not valid: ";
        const string Suffix = ". Reply with only JSON matching the schema.";
        Assert.StartsWith(Prefix, correction, StringComparison.Ordinal);
        Assert.EndsWith(Suffix, correction, StringComparison.Ordinal);
        Assert.True(
            correction.Length <= Prefix.Length + StructuredOutputValidation.MaxCorrectionDetailLength + 100 + Suffix.Length);
        Assert.DoesNotContain(Canary, correction, StringComparison.Ordinal);
        Assert.Equal(StructuredOutputValidation.MaxErrors, result.Attempts[0].Errors.Count);
    }

    /// <summary>
    ///     Proves the attempts and error collections handed back are read-only snapshots, and the
    ///     exhaustion exception's message and chain carry no reply text.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_AttemptsAndErrors_AreReadOnlySnapshots()
    {
        // Arrange: a first invalid reply, then a valid one
        var factory = Factory(PromptOnly, "not json", Good);
        var result = await factory.CompleteAsync<Verdict>(
            "i",
            "x",
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert: neither list can be mutated through a cast
        Assert.Throws<NotSupportedException>(() => ((IList<StructuredAttempt>)result.Attempts).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<StructuredOutputError>)result.Attempts[0].Errors).Clear());

        // The exhaustion exception is no different, and chains nothing that could quote the reply
        var exhausted = Factory(PromptOnly, Canary);
        var thrown = await Assert.ThrowsAsync<StructuredOutputException>(
            () => exhausted.CompleteAsync<Verdict>(
                "i",
                "x",
                new StructuredOutputOptions<Verdict> { MaxCorrections = 0 },
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(thrown.InnerException);
        Assert.DoesNotContain(Canary, thrown.Message, StringComparison.Ordinal);
        Assert.Single(thrown.Attempts);
        Assert.Throws<NotSupportedException>(() => ((IList<StructuredAttempt>)thrown.Attempts).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<StructuredOutputError>)thrown.FinalErrors).Clear());
    }

    /// <summary>
    ///     Proves the caller's business rule drives a correction, and its message reaches the model.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_BusinessRule_DrivesACorrection()
    {
        // Arrange: the first reply is well formed but breaks the rule
        var factory = Factory(PromptOnly, """{"Label":"spam","Score":99}""", Good);

        // Act
        var result = await factory.CompleteAsync<Verdict>(
            "i",
            "x",
            new StructuredOutputOptions<Verdict>
            {
                Validate = verdict => verdict.Score > 10 ? ["The score must be at most 10."] : [],
            },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var session = Assert.Single(factory.Sessions);
        Assert.Contains("The score must be at most 10.", session.Messages[1], StringComparison.Ordinal);
        Assert.Equal(StructuredOutputErrorKind.BusinessRule, Assert.Single(result.Attempts[0].Errors).Kind);
        Assert.Equal(3, result.Value.Score);
    }

    /// <summary>
    ///     Proves cancellation between attempts stops the loop and still releases the session.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_CanceledBetweenAttempts_StopsAndDisposes()
    {
        // Arrange: the token is canceled while the first (invalid) reply is produced
        using var source = new CancellationTokenSource();
        var factory = new RecordingProviderSessionFactory(
            PromptOnly,
            (_, _) =>
            {
                source.Cancel();
                return new ProviderTurn("not json");
            });

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => factory.CompleteAsync<Verdict>("i", "x", cancellationToken: source.Token));

        // Assert: only the first send happened
        var session = Assert.Single(factory.Sessions);
        Assert.Single(session.Messages);
        Assert.True(session.IsDisposed);
    }

    /// <summary>
    ///     Proves each attempt keeps the metadata its call reported, with the structured mode added.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_EveryAttemptKeepsItsOwnMetadata()
    {
        // Arrange: a provider reporting growing token counts per attempt
        var factory = new RecordingProviderSessionFactory(
            PromptOnly,
            (index, _) => new ProviderTurn(
                index == 0 ? "nope" : Good,
                null,
                new ProviderCallMetadata
                {
                    Provider = "fake",
                    ModelId = "m",
                    Usage = new ProviderTokenUsage(10 * (index + 1), index + 1),
                }));

        // Act
        var result = await factory.CompleteAsync<Verdict>(
            "i",
            "x",
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new ProviderTokenUsage(10, 1), result.Attempts[0].Metadata.Usage);
        Assert.Equal(new ProviderTokenUsage(20, 2), result.Attempts[1].Metadata.Usage);
        Assert.All(result.Attempts, attempt => Assert.Equal(StructuredOutputMode.Prompt, attempt.Metadata.StructuredOutput));
        Assert.Equal(result.Attempts[1].Metadata, result.Metadata);
    }

    /// <summary>
    ///     Proves the caller's serializer options shape the schema and the reading, and are not
    ///     changed.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_SerializerOptions_ShapeTheSchemaAndReading()
    {
        // Arrange: camel-case names
        var serializer = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var factory = Factory(PromptOnly, """{"label":"ham","score":1}""");

        // Act
        var result = await factory.CompleteAsync<Verdict>(
            "i",
            "x",
            new StructuredOutputOptions<Verdict> { SerializerOptions = serializer },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new Verdict("ham", 1), result.Value);
        Assert.Contains("\"label\"", Assert.Single(factory.Sessions).Seed.Instructions, StringComparison.Ordinal);
        Assert.Null(serializer.TypeInfoResolver);
    }

    /// <summary>
    ///     Proves the arguments are validated.
    /// </summary>
    [Fact]
    public async Task ProviderCompletion_CompleteAsyncOfT_NullArguments_Throw()
    {
        // Arrange
        var factory = Factory(PromptOnly, Good);

        // Act and assert
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => ProviderCompletionExtensions.CompleteAsync<Verdict>(null!, "i", "x", cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => factory.CompleteAsync<Verdict>(null!, "x", cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => factory.CompleteAsync<Verdict>("i", null!, cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>
    ///     Builds a recording factory that answers with the given replies in order, repeating the last.
    /// </summary>
    /// <param name="capabilities">What the fake provider honors.</param>
    /// <param name="replies">The replies, by attempt.</param>
    /// <returns>The factory.</returns>
    private static RecordingProviderSessionFactory Factory(
        ProviderCapabilities capabilities,
        params string[] replies) =>
        Factory(capabilities, replies, sessionsCheckOptions: true);

    /// <summary>
    ///     Builds a recording factory that answers with the given replies in order, repeating the last.
    /// </summary>
    /// <param name="capabilities">What the fake provider honors.</param>
    /// <param name="reply">The first reply.</param>
    /// <param name="sessionsCheckOptions">Whether the fake session refuses undeclared options itself.</param>
    /// <returns>The factory.</returns>
    private static RecordingProviderSessionFactory Factory(
        ProviderCapabilities capabilities,
        string reply,
        bool sessionsCheckOptions) =>
        Factory(capabilities, [reply], sessionsCheckOptions);

    /// <summary>
    ///     Builds a recording factory that answers with the given replies in order, repeating the last.
    /// </summary>
    /// <param name="capabilities">What the fake provider honors.</param>
    /// <param name="replies">The replies, by attempt.</param>
    /// <param name="sessionsCheckOptions">Whether the fake session refuses undeclared options itself.</param>
    /// <returns>The factory.</returns>
    private static RecordingProviderSessionFactory Factory(
        ProviderCapabilities capabilities,
        string[] replies,
        bool sessionsCheckOptions) =>
        new(
            capabilities,
            (index, _) => new ProviderTurn(replies[Math.Min(index, replies.Length - 1)]),
            sessionsCheckOptions);

    /// <summary>
    ///     The type the replies are read as.
    /// </summary>
    /// <param name="Label">The label.</param>
    /// <param name="Score">The score.</param>
    public sealed record Verdict(string Label, int Score);
}
