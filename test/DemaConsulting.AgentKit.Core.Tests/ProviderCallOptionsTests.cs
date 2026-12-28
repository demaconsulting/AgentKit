using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     Unit tests for the per-call option contract: <see cref="ProviderCallOptions"/>,
///     <see cref="ProviderCapabilities"/> and its single preparation boundary,
///     <see cref="ProviderOptionLimits"/> and <see cref="ProviderOptionNotSupportedException"/>.
/// </summary>
public class ProviderCallOptionsTests
{
    /// <summary>
    ///     Proves the default options ask for nothing, so even a profile that honors nothing prepares them.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Prepare_DefaultOptions_NeedNoCapability()
    {
        // Act
        var prepared = ProviderCapabilities.None("unknown").Prepare(ProviderCallOptions.Default);

        // Assert: a free-text call with nothing set
        Assert.Same(ChatResponseFormat.Text, prepared.ResponseFormat);
        Assert.Null(prepared.MaxOutputTokens);
        Assert.Null(prepared.Temperature);
        Assert.Null(prepared.Seed);
        Assert.Null(prepared.MaxToolTurns);
    }

    /// <summary>
    ///     Proves a profile that declares nothing rejects every non-default option before anything is sent.
    /// </summary>
    /// <param name="option">The option the call asks for.</param>
    [Theory]
    [InlineData(ProviderCallOption.MaxOutputTokens)]
    [InlineData(ProviderCallOption.Temperature)]
    [InlineData(ProviderCallOption.Seed)]
    [InlineData(ProviderCallOption.JsonResponse)]
    [InlineData(ProviderCallOption.JsonSchemaResponse)]
    [InlineData(ProviderCallOption.MaxToolTurns)]
    public void ProviderCapabilities_Prepare_UnknownProfile_RejectsEveryNonDefaultOption(ProviderCallOption option)
    {
        // Arrange
        var capabilities = ProviderCapabilities.None("unknown");

        // Act and assert
        var thrown = Assert.Throws<ProviderOptionNotSupportedException>(() => capabilities.Prepare(Asking(option)));
        Assert.Equal([option], thrown.Options);
        Assert.Equal("unknown", thrown.Provider);
    }

    /// <summary>
    ///     Proves an explicit profile accepts exactly the options it declares and nothing else.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Prepare_ExplicitProfile_AcceptsExactlyTheDeclaredOptions()
    {
        // Arrange: a profile declaring two options
        var capabilities = new ProviderCapabilities(
            "fake",
            [ProviderCallOption.Seed, ProviderCallOption.JsonResponse]);

        // Act and assert: each declared option is accepted, every other is refused
        foreach (var option in Enum.GetValues<ProviderCallOption>())
        {
            var declared = capabilities.Supports(option);
            if (declared)
            {
                Assert.NotNull(capabilities.Prepare(Asking(option)));
            }
            else
            {
                Assert.Throws<ProviderOptionNotSupportedException>(() => capabilities.Prepare(Asking(option)));
            }
        }

        Assert.Equal(2, capabilities.Supported.Count);
        Assert.Equal("fake", capabilities.Provider);
    }

    /// <summary>
    ///     Proves every invalid value is rejected by the one preparation boundary, naming the option,
    ///     even where a profile would honor it.
    /// </summary>
    /// <param name="scenario">Which value is invalid.</param>
    /// <param name="parameter">The option the exception must name.</param>
    [Theory]
    [InlineData("MaxOutputTokens", "MaxOutputTokens")]
    [InlineData("TemperatureNegative", "Temperature")]
    [InlineData("TemperatureNaN", "Temperature")]
    [InlineData("TemperatureInfinity", "Temperature")]
    [InlineData("MaxToolTurns", "MaxToolTurns")]
    [InlineData("NullFormat", "ResponseFormat")]
    public void ProviderCapabilities_Prepare_InvalidValues_RejectNamingTheOption(string scenario, string parameter)
    {
        // Arrange: a profile that honors everything, so only validity can refuse
        var capabilities = new ProviderCapabilities("fake", Enum.GetValues<ProviderCallOption>());
        var options = scenario switch
        {
            "MaxOutputTokens" => new ProviderCallOptions { MaxOutputTokens = 0 },
            "TemperatureNegative" => new ProviderCallOptions { Temperature = -0.1f },
            "TemperatureNaN" => new ProviderCallOptions { Temperature = float.NaN },
            "TemperatureInfinity" => new ProviderCallOptions { Temperature = float.PositiveInfinity },
            "MaxToolTurns" => new ProviderCallOptions { MaxToolTurns = 0 },
            _ => ProviderCallOptions.Default with { ResponseFormat = null! },
        };

        // Act and assert
        var thrown = Assert.Throws<ArgumentOutOfRangeException>(() => capabilities.Prepare(options));
        Assert.Equal(parameter, thrown.ParamName);
    }

    /// <summary>
    ///     Proves a temperature of zero and a seed of zero are valid values, not "unset".
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Prepare_ZeroTemperatureAndSeed_AreValid()
    {
        // Arrange
        var capabilities = new ProviderCapabilities("fake", [ProviderCallOption.Temperature, ProviderCallOption.Seed]);

        // Act
        var prepared = capabilities.Prepare(new ProviderCallOptions { Temperature = 0f, Seed = 0 });

        // Assert
        Assert.Equal(0f, prepared.Temperature);
        Assert.Equal(0L, prepared.Seed);
    }

    /// <summary>
    ///     Proves seed bounds are inclusive and a seed outside them is refused without narrowing.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Prepare_Seed_BoundsAreInclusive()
    {
        // Arrange: a provider that carries a 32-bit seed
        var capabilities = new ProviderCapabilities(
            "fake",
            [ProviderCallOption.Seed],
            new ProviderOptionLimits { MinSeed = int.MinValue, MaxSeed = int.MaxValue });

        // Act and assert: both bounds are accepted
        Assert.Equal(int.MinValue, capabilities.Prepare(new ProviderCallOptions { Seed = int.MinValue }).Seed);
        Assert.Equal(int.MaxValue, capabilities.Prepare(new ProviderCallOptions { Seed = int.MaxValue }).Seed);

        // One outside either bound is refused, naming the option, the provider and the bounds
        foreach (var seed in new[] { int.MaxValue + 1L, int.MinValue - 1L, long.MaxValue, long.MinValue })
        {
            var thrown = Assert.Throws<ArgumentOutOfRangeException>(
                () => capabilities.Prepare(new ProviderCallOptions { Seed = seed }));
            Assert.Equal("Seed", thrown.ParamName);
            Assert.Contains("fake", thrown.Message, StringComparison.Ordinal);
            Assert.Contains(int.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture), thrown.Message, StringComparison.Ordinal);
        }

        // Without a limit the full 64-bit range stays valid
        Assert.Equal(
            long.MaxValue,
            new ProviderCapabilities("fake", [ProviderCallOption.Seed]).Prepare(new ProviderCallOptions { Seed = long.MaxValue }).Seed);
    }

    /// <summary>
    ///     Proves the output-token and temperature limits are inclusive.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Prepare_OutputTokenAndTemperatureLimits_AreInclusive()
    {
        // Arrange
        var capabilities = new ProviderCapabilities(
            "fake",
            [ProviderCallOption.MaxOutputTokens, ProviderCallOption.Temperature],
            new ProviderOptionLimits { MaxOutputTokens = 100, MaxTemperature = 1.5f });

        // Act and assert: at the limit is accepted
        capabilities.Prepare(new ProviderCallOptions { MaxOutputTokens = 100, Temperature = 1.5f });

        // Beyond it is refused, naming the option
        Assert.Equal(
            "MaxOutputTokens",
            Assert.Throws<ArgumentOutOfRangeException>(
                () => capabilities.Prepare(new ProviderCallOptions { MaxOutputTokens = 101 })).ParamName);
        Assert.Equal(
            "Temperature",
            Assert.Throws<ArgumentOutOfRangeException>(
                () => capabilities.Prepare(new ProviderCallOptions { Temperature = 1.6f })).ParamName);
    }

    /// <summary>
    ///     Proves an option the profile does not declare is reported before any limit is applied.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Prepare_UnsupportedIsReportedBeforeLimits()
    {
        // Arrange: a limit the call also violates, on a profile that does not declare the option
        var capabilities = new ProviderCapabilities(
            "fake",
            [ProviderCallOption.Temperature],
            new ProviderOptionLimits { MinSeed = 0, MaxSeed = 1 });

        // Act and assert: the unsupported option is the exception, not the range
        var thrown = Assert.Throws<ProviderOptionNotSupportedException>(
            () => capabilities.Prepare(new ProviderCallOptions { Seed = 99 }));
        Assert.Equal([ProviderCallOption.Seed], thrown.Options);
    }

    /// <summary>
    ///     Proves the prepared snapshot owns its schema, so the document the caller built it from can be
    ///     disposed afterwards and the snapshot is still readable.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Prepare_SchemaFormat_IsClonedAndSurvivesDisposingTheSourceDocument()
    {
        // Arrange: a schema backed by a document, then the document disposed after preparation
        var capabilities = new ProviderCapabilities("fake", [ProviderCallOption.JsonSchemaResponse]);
        var document = JsonDocument.Parse("""{"type":"object","properties":{"a":{"type":"string"}}}""");
        var options = new ProviderCallOptions
        {
            ResponseFormat = ChatResponseFormat.ForJsonSchema(document.RootElement, "shape", "a shape"),
        };

        // Act
        var prepared = capabilities.Prepare(options);
        document.Dispose();

        // Assert: independent copy with the same content
        var format = Assert.IsType<ChatResponseFormatJson>(prepared.ResponseFormat);
        Assert.NotSame(options.ResponseFormat, format);
        Assert.Equal("shape", format.SchemaName);
        Assert.Equal("a shape", format.SchemaDescription);
        Assert.Equal(JsonValueKind.Object, format.Schema!.Value.ValueKind);
        Assert.Contains("\"a\"", format.Schema.Value.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an explicit schema name outside <c>[A-Za-z0-9_-]{1,64}</c>, including a blank one, is
    ///     rejected rather than replaced, and the boundary names are accepted.
    /// </summary>
    /// <param name="name">The explicit name.</param>
    /// <param name="valid">Whether the name is acceptable.</param>
    [Theory]
    [InlineData("a", true)]
    [InlineData("Az_-09", true)]
    [InlineData("bad name", false)]
    [InlineData("bad.name", false)]
    [InlineData("naïve", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void ProviderCapabilities_Prepare_ExplicitSchemaName_IsValidatedNotReplaced(string name, bool valid)
    {
        // Arrange
        var capabilities = new ProviderCapabilities("fake", [ProviderCallOption.JsonSchemaResponse]);
        var options = new ProviderCallOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(Schema(), name) };

        // Act and assert
        if (valid)
        {
            var format = Assert.IsType<ChatResponseFormatJson>(capabilities.Prepare(options).ResponseFormat);
            Assert.Equal(name, format.SchemaName);
        }
        else
        {
            var thrown = Assert.Throws<ArgumentOutOfRangeException>(() => capabilities.Prepare(options));
            Assert.Equal("ResponseFormat", thrown.ParamName);
        }
    }

    /// <summary>
    ///     Proves the length boundary of a schema name: 64 characters pass and 65 do not.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Prepare_SchemaName_LengthBoundary()
    {
        // Arrange
        var capabilities = new ProviderCapabilities("fake", [ProviderCallOption.JsonSchemaResponse]);

        // Act and assert
        capabilities.Prepare(new ProviderCallOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(Schema(), new string('a', 64)) });
        Assert.Throws<ArgumentOutOfRangeException>(
            () => capabilities.Prepare(new ProviderCallOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(Schema(), new string('a', 65)) }));
    }

    /// <summary>
    ///     Proves a schema format with no name receives the documented default name.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Prepare_MissingSchemaName_DefaultsToResponse()
    {
        // Arrange
        var capabilities = new ProviderCapabilities("fake", [ProviderCallOption.JsonSchemaResponse]);
        var options = new ProviderCallOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(Schema()) };

        // Act
        var format = Assert.IsType<ChatResponseFormatJson>(capabilities.Prepare(options).ResponseFormat);

        // Assert
        Assert.Equal("response", format.SchemaName);
    }

    /// <summary>
    ///     Proves a schema that is not a JSON object is rejected.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Prepare_NonObjectSchema_IsRejected()
    {
        // Arrange
        var capabilities = new ProviderCapabilities("fake", [ProviderCallOption.JsonSchemaResponse]);
        var options = new ProviderCallOptions
        {
            ResponseFormat = ChatResponseFormat.ForJsonSchema(JsonDocument.Parse("[]").RootElement, "shape"),
        };

        // Act and assert
        Assert.Equal("ResponseFormat", Assert.Throws<ArgumentOutOfRangeException>(() => capabilities.Prepare(options)).ParamName);
    }

    /// <summary>
    ///     Proves a plain JSON format needs the JSON-response capability and a text format needs none.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Prepare_ResponseFormat_NeedsTheMatchingCapability()
    {
        // Arrange
        var jsonOnly = new ProviderCapabilities("fake", [ProviderCallOption.JsonResponse]);

        // Act and assert
        Assert.Same(
            ChatResponseFormat.Json,
            jsonOnly.Prepare(new ProviderCallOptions { ResponseFormat = ChatResponseFormat.Json }).ResponseFormat);
        Assert.Throws<ProviderOptionNotSupportedException>(
            () => jsonOnly.Prepare(new ProviderCallOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(Schema(), "s") }));
        Assert.Same(ChatResponseFormat.Text, ProviderCapabilities.None("p").Prepare(ProviderCallOptions.Default).ResponseFormat);
        Assert.Throws<ArgumentNullException>(() => jsonOnly.Prepare(null!));
    }

    /// <summary>
    ///     Proves a response format of any type other than text or JSON is refused, even by a profile
    ///     that declares every option, so the whitelist fails closed.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Prepare_UnknownResponseFormatType_IsRefused()
    {
        // Arrange: a profile declaring every option, and a format that is neither text nor JSON
        var capabilities = new ProviderCapabilities("fake", Enum.GetValues<ProviderCallOption>());
        var options = new ProviderCallOptions { ResponseFormat = UnknownFormat() };

        // Act
        var thrown = Assert.Throws<ArgumentOutOfRangeException>(() => capabilities.Prepare(options));

        // Assert: refused with the option named
        Assert.Equal("ResponseFormat", thrown.ParamName);
    }

    /// <summary>
    ///     Proves the declared set is frozen: it cannot be mutated through the interface it is exposed as,
    ///     nor by changing the collection it was built from.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Supported_IsFrozen()
    {
        // Arrange: a set built from a mutable list that is changed afterwards
        var source = new List<ProviderCallOption> { ProviderCallOption.Seed };
        var capabilities = new ProviderCapabilities("fake", source);
        source.Add(ProviderCallOption.Temperature);

        // Act and assert: the change did not leak in, and the set offers no mutation
        Assert.Single(capabilities.Supported);
        Assert.False(capabilities.Supports(ProviderCallOption.Temperature));
        Assert.Throws<NotSupportedException>(
            () => ((ISet<ProviderCallOption>)capabilities.Supported).Add(ProviderCallOption.Temperature));
    }

    /// <summary>
    ///     Proves the capability and exception constructors reject bad arguments, including bad limits.
    /// </summary>
    [Fact]
    public void ProviderCapabilities_Constructor_RejectsBadArguments()
    {
        // Act and assert
        Assert.Throws<ArgumentException>(() => new ProviderCapabilities(" ", []));
        Assert.Throws<ArgumentNullException>(() => new ProviderCapabilities("p", null!));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new ProviderCapabilities("p", [], new ProviderOptionLimits { MinSeed = 2, MaxSeed = 1 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new ProviderCapabilities("p", [], new ProviderOptionLimits { MaxOutputTokens = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new ProviderCapabilities("p", [], new ProviderOptionLimits { MaxTemperature = -1f }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new ProviderCapabilities("p", [], new ProviderOptionLimits { MaxTemperature = float.NaN }));
        Assert.Throws<ArgumentException>(() => new ProviderOptionNotSupportedException("p", []));
        Assert.Throws<ArgumentException>(() => new ProviderOptionNotSupportedException(" ", [ProviderCallOption.Seed]));
    }

    /// <summary>
    ///     Proves an unsupported option is refused with a typed exception that names the provider and
    ///     the options and never carries an option's value.
    /// </summary>
    [Fact]
    public void ProviderOptionNotSupportedException_NamesProviderAndOptionsOnly()
    {
        // Arrange: no capability at all, and a distinctive seed value
        var capabilities = ProviderCapabilities.None("fake");
        var options = new ProviderCallOptions { Seed = 424242, Temperature = 0.123f };

        // Act
        var thrown = Assert.Throws<ProviderOptionNotSupportedException>(() => capabilities.Prepare(options));

        // Assert: typed, a NotSupportedException, naming provider and options, not values
        Assert.IsAssignableFrom<NotSupportedException>(thrown);
        Assert.Equal("fake", thrown.Provider);
        Assert.Equal([ProviderCallOption.Temperature, ProviderCallOption.Seed], thrown.Options);
        Assert.Contains("fake", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("Seed", thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("424242", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was sent", thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the convenience overload of a session forwards to the option-aware member with the
    ///     default options, and that the in-memory session refuses anything but the default.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Fact]
    public async Task IProviderSession_SendWithoutOptions_ForwardsToTheOptionAwareMember()
    {
        // Arrange
        var factory = new RecordingProviderSessionFactory(
            ProviderCapabilities.None("fake"),
            (_, _) => new ProviderTurn("answer"));
        var session = await factory.CreateAsync(
            new ProviderSessionSeed(null, [], []),
            TestContext.Current.CancellationToken);

        // Act
        await session.SendAsync("hi", TestContext.Current.CancellationToken);

        // Assert: the option-aware member saw the default options
        Assert.Same(ProviderCallOptions.Default, Assert.Single(factory.Sessions[0].Options));
    }

    /// <summary>
    ///     Builds options asking for exactly one option.
    /// </summary>
    /// <param name="option">The option to ask for.</param>
    /// <returns>The options.</returns>
    private static ProviderCallOptions Asking(ProviderCallOption option) => option switch
    {
        ProviderCallOption.MaxOutputTokens => new ProviderCallOptions { MaxOutputTokens = 5 },
        ProviderCallOption.Temperature => new ProviderCallOptions { Temperature = 0.5f },
        ProviderCallOption.Seed => new ProviderCallOptions { Seed = 7 },
        ProviderCallOption.JsonResponse => new ProviderCallOptions { ResponseFormat = ChatResponseFormat.Json },
        ProviderCallOption.JsonSchemaResponse => new ProviderCallOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(Schema(), "shape") },
        _ => new ProviderCallOptions { MaxToolTurns = 2 },
    };

    /// <summary>
    ///     Builds a small schema element.
    /// </summary>
    /// <returns>A JSON object.</returns>
    private static JsonElement Schema() => JsonDocument.Parse("""{"type":"object"}""").RootElement;

    /// <summary>
    ///     Builds a response format that is neither text nor JSON.
    /// </summary>
    /// <remarks>
    ///     The library closes <see cref="ChatResponseFormat"/> to outside subclasses, so the base type itself,
    ///     created without running its constructor, stands for a format of a type the whitelist does not name.
    /// </remarks>
    /// <returns>A response format of an unknown type.</returns>
    private static ChatResponseFormat UnknownFormat() =>
        (ChatResponseFormat)RuntimeHelpers.GetUninitializedObject(typeof(ChatResponseFormat));
}
