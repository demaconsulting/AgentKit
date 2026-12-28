using System.Text.Json;
using System.Text.Json.Serialization;

namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     Unit tests for <see cref="StructuredOutputContract"/>: one strict serializer configuration from
///     which the deserialization gate and the exported schema are both derived.
/// </summary>
public class StructuredOutputContractTests
{
    /// <summary>
    ///     Proves the caller's serializer options are copied and left exactly as they were.
    /// </summary>
    [Fact]
    public void StructuredOutputContract_Create_CopiesCallerOptionsWithoutMutatingThem()
    {
        // Arrange: permissive options a strict contract must not inherit or change
        var caller = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
        };

        // Act
        var contract = StructuredOutputContract.Create<Shape>(caller, null);

        // Assert: the caller's options are untouched and still mutable
        Assert.True(caller.PropertyNameCaseInsensitive);
        Assert.True(caller.AllowTrailingCommas);
        Assert.Equal(JsonCommentHandling.Skip, caller.ReadCommentHandling);
        Assert.Equal(JsonUnmappedMemberHandling.Skip, caller.UnmappedMemberHandling);
        Assert.Empty(caller.Converters);
        Assert.False(caller.IsReadOnly);

        // The contract itself is strict
        Assert.False(contract.TypeInfo.Options.PropertyNameCaseInsensitive);
        Assert.False(contract.TypeInfo.Options.AllowTrailingCommas);
        Assert.Equal(JsonUnmappedMemberHandling.Disallow, contract.TypeInfo.Options.UnmappedMemberHandling);
    }

    /// <summary>
    ///     Proves the exported schema is strict: an object that is closed, lists every member (including
    ///     those the C# type leaves optional) as required, names enumerations by value, and carries descriptions.
    /// </summary>
    [Fact]
    public void StructuredOutputContract_Create_SchemaIsStrict_AndOptionalCSharpMembersAreRequired()
    {
        // Act
        var schema = StructuredOutputContract.Create<Shape>(null, null).SchemaFormat.Schema!.Value;

        // Assert
        Assert.Equal("object", schema.GetProperty("type").GetString());
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(
            ["Color", "Label", "Sides"],
            schema.GetProperty("required").EnumerateArray().Select(item => item.GetString()!).Order().ToArray());
        Assert.Equal(
            ["Red", "Blue"],
            schema.GetProperty("properties").GetProperty("Color").GetProperty("enum").EnumerateArray().Select(item => item.GetString()!).ToArray());
        Assert.Equal("The number of sides.", schema.GetProperty("properties").GetProperty("Sides").GetProperty("description").GetString());
    }

    /// <summary>
    ///     Proves the exported schema and the deserialization gate agree: every member the schema requires
    ///     is rejected by deserialization when it is absent.
    /// </summary>
    [Fact]
    public void StructuredOutputContract_Create_SchemaAndDeserializerAgree()
    {
        // Arrange
        var contract = StructuredOutputContract.Create<Shape>(null, null);
        var required = contract.SchemaFormat.Schema!.Value.GetProperty("required").EnumerateArray().Select(item => item.GetString()!).ToArray();
        var full = new Dictionary<string, string> { ["Sides"] = "3", ["Label"] = "null", ["Color"] = "\"Red\"" };

        // Act and assert: the full reply is read, and removing any required member rejects it
        Assert.Empty(StructuredOutputValidation.Validate(Reply(full), contract, null, out _));
        foreach (var name in required)
        {
            var partial = full.Where(pair => pair.Key != name).ToDictionary(pair => pair.Key, pair => pair.Value);
            Assert.NotEmpty(StructuredOutputValidation.Validate(Reply(partial), contract, null, out _));
        }
    }

    /// <summary>
    ///     Proves the schema is detached: a copy made through the preparation boundary is independent of
    ///     it and carries the same content.
    /// </summary>
    [Fact]
    public void StructuredOutputContract_Create_SchemaIsDetached()
    {
        // Arrange
        var format = StructuredOutputContract.Create<Shape>(null, null).SchemaFormat;

        // Act: the schema is read, and prepared into an independent copy
        var raw = format.Schema!.Value.GetRawText();
        var prepared = Assert.IsType<Microsoft.Extensions.AI.ChatResponseFormatJson>(
            new ProviderCapabilities("p", [ProviderCallOption.JsonSchemaResponse])
                .Prepare(new ProviderCallOptions { ResponseFormat = format }).ResponseFormat);

        // Assert
        Assert.Equal(raw, prepared.Schema!.Value.GetRawText());
        Assert.NotSame(format, prepared);
    }

    /// <summary>
    ///     Proves an explicit schema name outside <c>[A-Za-z0-9_-]{1,64}</c> is rejected, never replaced,
    ///     and the boundary names are accepted and kept.
    /// </summary>
    /// <param name="name">The explicit name.</param>
    /// <param name="valid">Whether it is valid.</param>
    [Theory]
    [InlineData("a", true)]
    [InlineData("Az_-09", true)]
    [InlineData("bad name", false)]
    [InlineData("naïve", false)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    public void StructuredOutputContract_Create_ExplicitName_IsValidatedNotReplaced(string name, bool valid)
    {
        // Act and assert
        if (valid)
        {
            Assert.Equal(name, StructuredOutputContract.Create<Shape>(null, name).SchemaFormat.SchemaName);
        }
        else
        {
            Assert.Throws<ArgumentException>(() => StructuredOutputContract.Create<Shape>(null, name));
        }

        // The length boundary
        Assert.Equal(new string('a', 64), StructuredOutputContract.Create<Shape>(null, new string('a', 64)).SchemaFormat.SchemaName);
        Assert.Throws<ArgumentException>(() => StructuredOutputContract.Create<Shape>(null, new string('a', 65)));
    }

    /// <summary>
    ///     Proves a missing name is generated from the type's name, with characters providers refuse replaced.
    /// </summary>
    [Fact]
    public void StructuredOutputContract_Create_GeneratedName_IsSanitizedFromTheClrName()
    {
        // Act
        var plain = StructuredOutputContract.Create<Shape>(null, null).SchemaFormat.SchemaName;
        var generic = StructuredOutputContract.Create<Box<int>>(null, null).SchemaFormat.SchemaName;

        // Assert: "Box`1" has a character providers refuse
        Assert.Equal("Shape", plain);
        Assert.Equal("Box_1", generic);
        Assert.True(ProviderCapabilities.IsValidSchemaName(generic));
    }

    /// <summary>
    ///     Proves an extension-data member is refused, because it would accept the members the contract refuses.
    /// </summary>
    [Fact]
    public void StructuredOutputContract_Create_ExtensionData_IsRejected() =>
        Assert.Throws<NotSupportedException>(() => StructuredOutputContract.Create<WithExtension>(null, null));

    /// <summary>
    ///     Proves a member that is written but cannot be read back is refused, because the schema would
    ///     ask for data deserialization ignores.
    /// </summary>
    [Fact]
    public void StructuredOutputContract_Create_SerializationOnlyMember_IsRejected() =>
        Assert.Throws<NotSupportedException>(() => StructuredOutputContract.Create<WithComputed>(null, null));

    /// <summary>
    ///     Proves a member the serializer is told to ignore is not treated as required.
    /// </summary>
    [Fact]
    public void StructuredOutputContract_Create_IgnoredMember_IsNotRequired()
    {
        // Act
        var contract = StructuredOutputContract.Create<WithIgnored>(null, null);

        // Assert
        Assert.Equal(["Kept"], contract.SchemaFormat.Schema!.Value.GetProperty("required").EnumerateArray().Select(item => item.GetString()!).ToArray());
        Assert.Empty(StructuredOutputValidation.Validate("""{"Kept":1}""", contract, null, out _));
    }

    /// <summary>
    ///     Proves a root that does not serialize as a JSON object is refused.
    /// </summary>
    /// <param name="typeName">Which type.</param>
    [Theory]
    [InlineData("string")]
    [InlineData("list")]
    [InlineData("int")]
    public void StructuredOutputContract_Create_NonObjectRoot_IsRejected(string typeName)
    {
        // Act and assert
        _ = typeName switch
        {
            "string" => Assert.Throws<NotSupportedException>(() => StructuredOutputContract.Create<string>(null, null)),
            "list" => Assert.Throws<NotSupportedException>(() => StructuredOutputContract.Create<List<Shape>>(null, null)),
            _ => Assert.Throws<NotSupportedException>(() => StructuredOutputContract.Create<int>(null, null)),
        };
    }

    /// <summary>
    ///     Proves a recursive type is not refused merely because its schema uses a reference.
    /// </summary>
    [Fact]
    public void StructuredOutputContract_Create_RecursiveType_IsNotRefusedBecauseOfRef()
    {
        // Act
        var contract = StructuredOutputContract.Create<Node>(null, null);

        // Assert: the framework's own reference handling is used, and the nested value is read
        Assert.Contains("$ref", contract.SchemaFormat.Schema!.Value.GetRawText(), StringComparison.Ordinal);
        Assert.Empty(StructuredOutputValidation.Validate("""{"Value":1,"Next":{"Value":2,"Next":null}}""", contract, null, out var node));
        Assert.Equal(2, node!.Next!.Value);
    }

    /// <summary>
    ///     Proves members the framework describes with formats (dates and identifiers) are accepted.
    /// </summary>
    [Fact]
    public void StructuredOutputContract_Create_DateAndGuidMembers_AreAccepted()
    {
        // Arrange
        var contract = StructuredOutputContract.Create<Stamped>(null, null);

        // Act
        var errors = StructuredOutputValidation.Validate(
            """{"At":"2026-01-02T03:04:05Z","Id":"3f2504e0-4f89-11d3-9a0c-0305e82c3301"}""",
            contract,
            null,
            out var value);

        // Assert
        Assert.Empty(errors);
        Assert.Equal(2026, value!.At.Year);
    }

    /// <summary>
    ///     Proves a caller's source-generated resolver is wrapped, so the contract still applies to it.
    /// </summary>
    [Fact]
    public void StructuredOutputContract_Create_SourceGeneratedResolver_ContractStillApplies()
    {
        // Arrange
        var contract = StructuredOutputContract.Create<Shape>(new JsonSerializerOptions { TypeInfoResolver = TestJsonContext.Default }, null);

        // Act and assert: required and closed, exactly as with reflection
        Assert.Empty(StructuredOutputValidation.Validate("""{"Sides":3,"Label":null,"Color":"Red"}""", contract, null, out _));
        Assert.NotEmpty(StructuredOutputValidation.Validate("""{"Sides":3,"Color":"Red"}""", contract, null, out _));
        Assert.NotEmpty(StructuredOutputValidation.Validate("""{"Sides":3,"Label":null,"Color":"Red","X":1}""", contract, null, out _));
    }

    /// <summary>
    ///     Builds an object reply from member names and raw JSON values.
    /// </summary>
    /// <param name="members">The members.</param>
    /// <returns>The reply.</returns>
    private static string Reply(Dictionary<string, string> members) =>
        "{" + string.Join(",", members.Select(pair => $"\"{pair.Key}\":{pair.Value}")) + "}";

    /// <summary>A colour.</summary>
    public enum Color
    {
        /// <summary>Red.</summary>
        Red,

        /// <summary>Blue.</summary>
        Blue,
    }

    /// <summary>A shape.</summary>
    public sealed record Shape
    {
        /// <summary>Gets the number of sides.</summary>
        [System.ComponentModel.Description("The number of sides.")]
        public int Sides { get; init; }

        /// <summary>Gets an optional label.</summary>
        public string? Label { get; init; }

        /// <summary>Gets the colour.</summary>
        public Color Color { get; init; }
    }

    /// <summary>A generic wrapper.</summary>
    /// <typeparam name="T">The wrapped type.</typeparam>
    public sealed class Box<T>
    {
        /// <summary>Gets or sets the value.</summary>
        public T? Value { get; set; }
    }

    /// <summary>A type with extension data.</summary>
    public sealed class WithExtension
    {
        /// <summary>Gets or sets the name.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the extra members.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Extra { get; set; }
    }

    /// <summary>A type with a serialization-only member.</summary>
    public sealed class WithComputed
    {
        /// <summary>Gets or sets the name.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets a computed value that is written but never read.</summary>
        public int Computed => Name.Length;
    }

    /// <summary>A type with an ignored member.</summary>
    public sealed class WithIgnored
    {
        /// <summary>Gets or sets the kept member.</summary>
        public int Kept { get; set; }

        /// <summary>Gets or sets the ignored member.</summary>
        [JsonIgnore]
        public int Skipped { get; set; }
    }

    /// <summary>A recursive type.</summary>
    public sealed class Node
    {
        /// <summary>Gets or sets the value.</summary>
        public int Value { get; set; }

        /// <summary>Gets or sets the next node.</summary>
        public Node? Next { get; set; }
    }

    /// <summary>A type with date and identifier members.</summary>
    public sealed class Stamped
    {
        /// <summary>Gets or sets the time.</summary>
        public DateTimeOffset At { get; set; }

        /// <summary>Gets or sets the identifier.</summary>
        public Guid Id { get; set; }
    }
}

/// <summary>A source-generated serializer context for <see cref="StructuredOutputContractTests.Shape"/>.</summary>
[JsonSerializable(typeof(StructuredOutputContractTests.Shape))]
public sealed partial class TestJsonContext : JsonSerializerContext;
