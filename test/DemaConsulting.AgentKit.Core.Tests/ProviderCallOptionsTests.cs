using System.Text.Json;

namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     Unit tests for the per-call option contract: <see cref="ProviderCallOptions"/>,
///     <see cref="ProviderResponseFormat"/>, <see cref="ProviderCapabilities"/>,
///     <see cref="ProviderOptionNotSupportedException"/> and the default members of
///     <see cref="IProviderSession"/>.
/// </summary>
public class ProviderCallOptionsTests
{
    /// <summary>
    ///     Proves the default options ask for nothing, so they need no capability from any adapter.
    /// </summary>
    [Fact]
    public void ProviderCallOptions_Default_RequestsNothing()
    {
        // Act and assert: no option set, free text, valid
        Assert.Empty(ProviderCallOptions.Default.Requested);
        Assert.Equal(ProviderResponseFormatKind.Text, ProviderCallOptions.Default.ResponseFormat.Kind);
        ProviderCallOptions.Default.Validate();
    }

    /// <summary>
    ///     Proves every set option is listed, in declaration order, and free text is not an option.
    /// </summary>
    [Fact]
    public void ProviderCallOptions_Requested_ListsEverySetOptionInOrder()
    {
        // Arrange: every option set, with a schema response
        var options = new ProviderCallOptions
        {
            MaxOutputTokens = 10,
            Temperature = 0.5f,
            Seed = 7,
            ResponseFormat = ProviderResponseFormat.JsonSchema("shape", Schema()),
            MaxToolTurns = 2,
            MaxAiCredits = 40,
        };

        // Act and assert
        Assert.Equal(
            [
                ProviderCallOption.MaxOutputTokens,
                ProviderCallOption.Temperature,
                ProviderCallOption.Seed,
                ProviderCallOption.JsonSchemaResponse,
                ProviderCallOption.MaxToolTurns,
                ProviderCallOption.MaxAiCredits,
            ],
            options.Requested);
        Assert.Equal(
            [ProviderCallOption.JsonResponse],
            new ProviderCallOptions { ResponseFormat = ProviderResponseFormat.Json }.Requested);
        Assert.Empty(new ProviderCallOptions { ResponseFormat = ProviderResponseFormat.Text }.Requested);
    }

    /// <summary>
    ///     Proves each numeric option is range-checked and names the offending option.
    /// </summary>
    /// <param name="option">Which scenario breaks an option.</param>
    /// <param name="parameter">The option the exception must name.</param>
    [Theory]
    [InlineData("MaxOutputTokens", "MaxOutputTokens")]
    [InlineData("TemperatureNegative", "Temperature")]
    [InlineData("TemperatureNaN", "Temperature")]
    [InlineData("TemperatureInfinity", "Temperature")]
    [InlineData("MaxToolTurns", "MaxToolTurns")]
    [InlineData("MaxAiCreditsZero", "MaxAiCredits")]
    [InlineData("MaxAiCreditsInfinity", "MaxAiCredits")]
    public void ProviderCallOptions_Validate_OutOfRange_ThrowsNamingTheOption(string option, string parameter)
    {
        // Arrange: one option out of range
        var options = option switch
        {
            "MaxOutputTokens" => new ProviderCallOptions { MaxOutputTokens = 0 },
            "TemperatureNegative" => new ProviderCallOptions { Temperature = -0.1f },
            "TemperatureNaN" => new ProviderCallOptions { Temperature = float.NaN },
            "TemperatureInfinity" => new ProviderCallOptions { Temperature = float.PositiveInfinity },
            "MaxToolTurns" => new ProviderCallOptions { MaxToolTurns = 0 },
            "MaxAiCreditsZero" => new ProviderCallOptions { MaxAiCredits = 0 },
            _ => new ProviderCallOptions { MaxAiCredits = double.PositiveInfinity },
        };

        // Act and assert
        var thrown = Assert.Throws<ArgumentOutOfRangeException>(options.Validate);
        Assert.Equal(parameter, thrown.ParamName);
    }

    /// <summary>
    ///     Proves a temperature of zero and a seed of zero are valid values, not "unset".
    /// </summary>
    [Fact]
    public void ProviderCallOptions_Validate_ZeroTemperatureAndSeed_AreValid()
    {
        // Arrange: explicit zeros
        var options = new ProviderCallOptions { Temperature = 0f, Seed = 0 };

        // Act and assert: valid, and both reported as requested
        options.Validate();
        Assert.Equal([ProviderCallOption.Temperature, ProviderCallOption.Seed], options.Requested);
    }

    /// <summary>
    ///     Proves a null response format is refused by validation, since <c>with</c> expressions
    ///     bypass any setter check.
    /// </summary>
    [Fact]
    public void ProviderCallOptions_Validate_NullResponseFormat_Throws()
    {
        // Arrange: a with-expression that forces the format to null
        var options = ProviderCallOptions.Default with { ResponseFormat = null! };

        // Act and assert
        Assert.Throws<ArgumentOutOfRangeException>(options.Validate);
    }

    /// <summary>
    ///     Proves a JSON-schema format built without the factory method — through the public record
    ///     constructor, or a <c>with</c> expression — is refused by validation when its name is blank, has
    ///     a character outside <c>[A-Za-z0-9_-]</c> or is longer than 64 characters, or its schema is not a
    ///     JSON object, so it fails before any session is created.
    /// </summary>
    /// <param name="scenario">Which invariant the format breaks.</param>
    [Theory]
    [InlineData("BlankName")]
    [InlineData("NullName")]
    [InlineData("ArraySchema")]
    [InlineData("DefaultSchema")]
    [InlineData("WithBlankName")]
    [InlineData("BadCharacters")]
    [InlineData("TooLong")]
    [InlineData("WithBadCharacters")]
    [InlineData("WithTooLong")]
    public void ProviderCallOptions_Validate_JsonSchemaFormatBuiltDirectly_BreakingAnInvariant_Throws(string scenario)
    {
        // Arrange: formats that bypass ProviderResponseFormat.JsonSchema
        var valid = new ProviderResponseFormat.JsonSchemaFormat("shape", Schema(), null, true);
        ProviderResponseFormat format = scenario switch
        {
            "BlankName" => new ProviderResponseFormat.JsonSchemaFormat(" ", Schema(), null, true),
            "NullName" => new ProviderResponseFormat.JsonSchemaFormat(null!, Schema(), null, true),
            "ArraySchema" => new ProviderResponseFormat.JsonSchemaFormat("shape", JsonDocument.Parse("[]").RootElement, null, true),
            "DefaultSchema" => new ProviderResponseFormat.JsonSchemaFormat("shape", default, null, true),
            "BadCharacters" => new ProviderResponseFormat.JsonSchemaFormat("bad name!", Schema(), null, true),
            "TooLong" => new ProviderResponseFormat.JsonSchemaFormat(new string('a', 65), Schema(), null, true),
            "WithBadCharacters" => valid with { Name = "bad.name" },
            "WithTooLong" => valid with { Name = new string('a', 65) },
            _ => valid with { Name = string.Empty },
        };
        var options = new ProviderCallOptions { ResponseFormat = format };

        // Act and assert
        var thrown = Assert.Throws<ArgumentOutOfRangeException>(options.Validate);
        Assert.Equal(nameof(ProviderCallOptions.ResponseFormat), thrown.ParamName);

        // A well-formed one built the same way is valid
        new ProviderCallOptions { ResponseFormat = valid }.Validate();
    }

    /// <summary>
    ///     Proves the schema-name alphabet and length boundaries: a 64-character name and every allowed
    ///     character are valid, through validation and through the factory, while 65 characters and a
    ///     disallowed character are refused by both.
    /// </summary>
    [Fact]
    public void ProviderCallOptions_Validate_JsonSchemaName_AtTheBoundaries_IsAcceptedOrRefused()
    {
        // Arrange: the longest valid name, and one using the whole alphabet
        var longest = new string('a', 64);
        const string Alphabet = "Az_-09";

        // Act and assert: both are valid, however the format is built
        new ProviderCallOptions { ResponseFormat = new ProviderResponseFormat.JsonSchemaFormat(longest, Schema(), null, true) }.Validate();
        new ProviderCallOptions { ResponseFormat = new ProviderResponseFormat.JsonSchemaFormat(Alphabet, Schema(), null, true) }.Validate();
        new ProviderCallOptions { ResponseFormat = ProviderResponseFormat.JsonSchema(longest, Schema()) }.Validate();
        new ProviderCallOptions { ResponseFormat = ProviderResponseFormat.JsonSchema(Alphabet, Schema()) }.Validate();

        // One character too long, and a name with a space or non-ASCII letter, are refused
        foreach (var bad in new[] { longest + "a", "bad name", "bad!", "naïve", "a.b" })
        {
            var options = new ProviderCallOptions { ResponseFormat = new ProviderResponseFormat.JsonSchemaFormat(bad, Schema(), null, true) };
            var thrown = Assert.Throws<ArgumentOutOfRangeException>(options.Validate);
            Assert.Equal(nameof(ProviderCallOptions.ResponseFormat), thrown.ParamName);
            Assert.Throws<ArgumentException>(() => ProviderResponseFormat.JsonSchema(bad, Schema()));
        }
    }

    /// <summary>
    ///     Proves the response-format factory validates its inputs and keeps the schema.
    /// </summary>
    [Fact]
    public void ProviderResponseFormat_JsonSchema_ValidatesAndCarriesTheSchema()
    {
        // Act
        var format = Assert.IsType<ProviderResponseFormat.JsonSchemaFormat>(
            ProviderResponseFormat.JsonSchema("shape", Schema(), "a shape", strict: false));

        // Assert
        Assert.Equal(ProviderResponseFormatKind.JsonSchema, format.Kind);
        Assert.Equal("shape", format.Name);
        Assert.Equal("a shape", format.Description);
        Assert.False(format.Strict);
        Assert.Equal(JsonValueKind.Object, format.Schema.ValueKind);
        Assert.Throws<ArgumentException>(() => ProviderResponseFormat.JsonSchema(" ", Schema()));
        Assert.Throws<ArgumentException>(
            () => ProviderResponseFormat.JsonSchema("shape", JsonDocument.Parse("[]").RootElement));
        Assert.Same(ProviderResponseFormat.Text, ProviderResponseFormat.Text);
        Assert.Equal(ProviderResponseFormatKind.Json, ProviderResponseFormat.Json.Kind);
    }

    /// <summary>
    ///     Proves capabilities report what is and is not honored, in declaration order.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Unsupported_ListsOnlyTheOptionsNotHonored()
    {
        // Arrange: an adapter honoring only a ceiling and a seed
        var capabilities = new ProviderCapabilities(
            "fake",
            [ProviderCallOption.MaxOutputTokens, ProviderCallOption.Seed]);
        var options = new ProviderCallOptions { MaxOutputTokens = 5, Temperature = 1f, Seed = 1, MaxAiCredits = 40 };

        // Act and assert
        Assert.True(capabilities.Supports(ProviderCallOption.Seed));
        Assert.False(capabilities.Supports(ProviderCallOption.Temperature));
        Assert.Equal(
            [ProviderCallOption.Temperature, ProviderCallOption.MaxAiCredits],
            capabilities.Unsupported(options));
        Assert.Empty(capabilities.Unsupported(ProviderCallOptions.Default));
        Assert.Equal("fake", capabilities.Provider);
    }

    /// <summary>
    ///     Proves an unsupported option is refused with a typed exception that names the provider and
    ///     the options and never carries an option's value.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_ThrowIfUnsupported_NamesProviderAndOptionsOnly()
    {
        // Arrange: no capability at all, and a distinctive seed value
        var capabilities = ProviderCapabilities.None("fake");
        var options = new ProviderCallOptions { Seed = 424242, Temperature = 0.123f };

        // Act
        var thrown = Assert.Throws<ProviderOptionNotSupportedException>(() => capabilities.ThrowIfUnsupported(options));

        // Assert: typed, a NotSupportedException, naming provider and options, not values
        Assert.IsAssignableFrom<NotSupportedException>(thrown);
        Assert.Equal("fake", thrown.Provider);
        Assert.Equal([ProviderCallOption.Temperature, ProviderCallOption.Seed], thrown.Options);
        Assert.Contains("fake", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("Seed", thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("424242", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was sent", thrown.Message, StringComparison.Ordinal);
        capabilities.ThrowIfUnsupported(ProviderCallOptions.Default);
    }

    /// <summary>
    ///     Proves the capability and exception constructors reject bad arguments.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Constructors_RejectBadArguments()
    {
        // Act and assert
        Assert.Throws<ArgumentException>(() => new ProviderCapabilities(" ", []));
        Assert.Throws<ArgumentNullException>(() => new ProviderCapabilities("p", null!));
        Assert.Throws<ArgumentNullException>(() => ProviderCapabilities.None("p").Unsupported(null!));
        Assert.Throws<ArgumentException>(() => new ProviderOptionNotSupportedException("p", []));
        Assert.Throws<ArgumentException>(() => new ProviderOptionNotSupportedException(" ", [ProviderCallOption.Seed]));
    }

    /// <summary>
    ///     Proves a session written before options existed inherits defaults that fail safe: it
    ///     declares nothing, refuses any option, and forwards a call with none.
    /// </summary>
    [Fact]
    public async Task IProviderSession_DefaultMembers_LegacyImplementerRefusesOptionsAndForwardsPlainCalls()
    {
        // Arrange: an implementer that only knows the original members
        IProviderSession session = new LegacyProviderSession();
        var legacy = (LegacyProviderSession)session;

        // Act and assert: it declares nothing
        Assert.Empty(session.Capabilities.Supported);
        Assert.Equal("unknown", session.Capabilities.Provider);

        // A call with an option is refused before the legacy send runs
        await Assert.ThrowsAsync<ProviderOptionNotSupportedException>(
            () => session.SendAsync("hi", new ProviderCallOptions { Seed = 1 }, TestContext.Current.CancellationToken));
        Assert.Equal(0, legacy.SendCount);

        // A call with no options reaches the original member
        var turn = await session.SendAsync("hi", ProviderCallOptions.Default, TestContext.Current.CancellationToken);
        Assert.Equal("legacy answer", turn.ResponseText);
        Assert.Equal(1, legacy.SendCount);
    }

    /// <summary>
    ///     Proves a factory written before factory capabilities existed inherits a default that fails
    ///     safe, and that reading it creates no session.
    /// </summary>
    [Fact]
    public void IProviderSessionFactory_Capabilities_DefaultDeclaresNothingWithoutCreatingASession()
    {
        // Arrange: a factory that only knows CreateAsync
        var legacy = new LegacyProviderSessionFactory();
        IProviderSessionFactory factory = legacy;

        // Act
        var capabilities = factory.Capabilities;

        // Assert: nothing declared, the unknown provider, and no session was created to find out
        Assert.Empty(capabilities.Supported);
        Assert.Equal("unknown", capabilities.Provider);
        Assert.Equal(0, legacy.CreateCount);
        Assert.Throws<ProviderOptionNotSupportedException>(
            () => capabilities.ThrowIfUnsupported(new ProviderCallOptions { Seed = 1 }));
    }

    /// <summary>
    ///     Proves a seed range limit accepts its bounds, refuses a value outside them without
    ///     narrowing it, and names the option and the bounds.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Limits_SeedRange_AcceptsTheBoundsAndRefusesOutsideWithoutNarrowing()
    {
        // Arrange: a provider that carries a 32-bit seed
        var capabilities = new ProviderCapabilities(
            "fake",
            [ProviderCallOption.Seed],
            new ProviderOptionLimits { MinSeed = int.MinValue, MaxSeed = int.MaxValue });

        // Act and assert: both bounds are accepted
        capabilities.ThrowIfUnsupported(new ProviderCallOptions { Seed = int.MinValue });
        capabilities.ThrowIfUnsupported(new ProviderCallOptions { Seed = int.MaxValue });
        capabilities.ThrowIfUnsupported(new ProviderCallOptions { Seed = 0 });

        // One outside either bound is refused, and the exception names the option, the provider and the bounds
        foreach (var seed in new[] { int.MaxValue + 1L, int.MinValue - 1L, long.MaxValue, long.MinValue })
        {
            var thrown = Assert.Throws<ArgumentOutOfRangeException>(
                () => capabilities.ThrowIfUnsupported(new ProviderCallOptions { Seed = seed }));
            Assert.Contains("Seed", thrown.Message, StringComparison.Ordinal);
            Assert.Contains("fake", thrown.Message, StringComparison.Ordinal);
            Assert.Contains(int.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture), thrown.Message, StringComparison.Ordinal);
        }

        // Without a limit the full 64-bit range stays valid
        new ProviderCapabilities("fake", [ProviderCallOption.Seed])
            .ThrowIfUnsupported(new ProviderCallOptions { Seed = long.MaxValue });
    }

    /// <summary>
    ///     Proves a minimum AI-credit limit is enforced at its boundary.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Limits_MinAiCredits_RefusesBelowTheMinimum()
    {
        // Arrange
        var capabilities = new ProviderCapabilities(
            "fake",
            [ProviderCallOption.MaxAiCredits],
            new ProviderOptionLimits { MinAiCredits = 30 });

        // Act and assert: the minimum is accepted, anything below it is refused naming it
        capabilities.ThrowIfUnsupported(new ProviderCallOptions { MaxAiCredits = 30 });
        capabilities.ThrowIfUnsupported(new ProviderCallOptions { MaxAiCredits = 1000 });
        var thrown = Assert.Throws<ArgumentOutOfRangeException>(
            () => capabilities.ThrowIfUnsupported(new ProviderCallOptions { MaxAiCredits = 29.9 }));
        Assert.Contains("MaxAiCredits", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("30", thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an option the adapter does not declare is reported before any limit is applied.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Limits_UndeclaredOptionIsReportedBeforeLimits()
    {
        // Arrange: limits that the call also violates, on an adapter declaring neither option
        var capabilities = new ProviderCapabilities(
            "fake",
            [ProviderCallOption.Temperature],
            new ProviderOptionLimits { MinSeed = 0, MaxSeed = 1, MinAiCredits = 30 });

        // Act and assert: the unsupported options are the exception, not the range
        var thrown = Assert.Throws<ProviderOptionNotSupportedException>(
            () => capabilities.ThrowIfUnsupported(new ProviderCallOptions { Seed = 99, MaxAiCredits = 1 }));
        Assert.Equal([ProviderCallOption.Seed, ProviderCallOption.MaxAiCredits], thrown.Options);
    }

    /// <summary>
    ///     Proves invalid limits are rejected when the declaration is built.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Constructor_InvalidLimits_Throws()
    {
        // Act and assert
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new ProviderCapabilities("p", [], new ProviderOptionLimits { MinSeed = 2, MaxSeed = 1 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new ProviderCapabilities("p", [], new ProviderOptionLimits { MinAiCredits = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new ProviderCapabilities("p", [], new ProviderOptionLimits { MinAiCredits = double.NaN }));
        Assert.Same(ProviderOptionLimits.None, new ProviderCapabilities("p", []).Limits);
    }

    /// <summary>
    ///     Builds a small schema element.
    /// </summary>
    /// <returns>A JSON object.</returns>
    private static JsonElement Schema() => JsonDocument.Parse("""{"type":"object"}""").RootElement;
}
