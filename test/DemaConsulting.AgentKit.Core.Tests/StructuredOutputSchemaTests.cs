using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     Unit tests for <see cref="StructuredOutputSchema"/>: the strict schema derived from a type,
///     and the constructs refused before anything is sent.
/// </summary>
public class StructuredOutputSchemaTests
{
    /// <summary>
    ///     Proves the derived schema is strict: closed objects, every property required, nullable as
    ///     a type union, enumerations by name, descriptions carried, and no schema-dialect keywords.
    /// </summary>
    [Fact]
    public void StructuredOutputSchema_Create_DerivesAStrictSchema()
    {
        // Act
        var schema = StructuredOutputSchema.Create<Review>();
        var root = schema.Schema;

        // Assert: the root is a closed object listing every property as required
        Assert.Equal("object", root.GetProperty("type").GetString());
        Assert.False(root.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(
            ["Title", "Rating", "Notes", "Verdict", "Tags", "Author"],
            root.GetProperty("required").EnumerateArray().Select(item => item.GetString()));
        Assert.False(root.TryGetProperty("$schema", out _));
        Assert.Equal("A review of a product.", schema.Description);

        var properties = root.GetProperty("properties");
        Assert.Equal("string", properties.GetProperty("Title").GetProperty("type").GetString());
        Assert.Equal("The title.", properties.GetProperty("Title").GetProperty("description").GetString());
        Assert.Equal("integer", properties.GetProperty("Rating").GetProperty("type").GetString());

        // A nullable reference is a union with null
        Assert.Equal(
            ["string", "null"],
            properties.GetProperty("Notes").GetProperty("type").EnumerateArray().Select(item => item.GetString()));

        // An enumeration lists its names
        var verdict = properties.GetProperty("Verdict");
        Assert.Equal("string", verdict.GetProperty("type").GetString());
        Assert.Equal(["Good", "Bad"], verdict.GetProperty("enum").EnumerateArray().Select(item => item.GetString()));

        // An array declares its items
        var tags = properties.GetProperty("Tags");
        Assert.Equal("array", tags.GetProperty("type").GetString());
        Assert.Equal("string", tags.GetProperty("items").GetProperty("type").GetString());

        // A nested object is closed and fully required too
        var author = properties.GetProperty("Author");
        Assert.False(author.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(["Name"], author.GetProperty("required").EnumerateArray().Select(item => item.GetString()));
    }

    /// <summary>
    ///     Proves a property that the C# type leaves optional is still required in the schema, so the
    ///     reply cannot omit it.
    /// </summary>
    [Fact]
    public void StructuredOutputSchema_Create_OptionalCSharpProperty_IsStillRequired()
    {
        // Act
        var schema = StructuredOutputSchema.Create<WithDefaults>();

        // Assert
        Assert.Equal(
            ["Count", "Label"],
            schema.Schema.GetProperty("required").EnumerateArray().Select(item => item.GetString()));
    }

    /// <summary>
    ///     Proves the schema name defaults to the type's, is sanitized, and can be chosen.
    /// </summary>
    [Fact]
    public void StructuredOutputSchema_Create_NameDefaultsToTheTypeAndIsSanitized()
    {
        // Act and assert
        Assert.Equal("Review", StructuredOutputSchema.Create<Review>().Name);
        Assert.Equal("my_schema_v2", StructuredOutputSchema.Create<Review>(name: "my schema!v2").Name);
        Assert.Equal("_", StructuredOutputSchema.Create<Review>(name: "!").Name);
        Assert.Equal(64, StructuredOutputSchema.Create<Review>(name: new string('a', 100)).Name.Length);
    }

    /// <summary>
    ///     Proves the caller's serializer options are copied, not changed, and the copy is strict.
    /// </summary>
    [Fact]
    public void StructuredOutputSchema_BuildStrictOptions_CopiesAndTightens()
    {
        // Arrange: lenient options a caller might hold
        var original = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            AllowTrailingCommas = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };

        // Act
        var strict = StructuredOutputSchema.BuildStrictOptions(original);

        // Assert: the copy is strict and keeps the caller's naming; the original is untouched
        Assert.Equal(JsonUnmappedMemberHandling.Disallow, strict.UnmappedMemberHandling);
        Assert.True(strict.RespectNullableAnnotations);
        Assert.True(strict.RespectRequiredConstructorParameters);
        Assert.False(strict.PropertyNameCaseInsensitive);
        Assert.False(strict.AllowTrailingCommas);
        Assert.False(strict.AllowDuplicateProperties);
        Assert.Equal(JsonNamingPolicy.CamelCase, strict.PropertyNamingPolicy);
        Assert.True(original.PropertyNameCaseInsensitive);
        Assert.Equal(JsonUnmappedMemberHandling.Skip, original.UnmappedMemberHandling);

        // The naming policy shows in the schema
        Assert.Contains(
            "title",
            StructuredOutputSchema.Create<Review>(original).Schema.GetProperty("properties").EnumerateObject().Select(p => p.Name));
    }

    /// <summary>
    ///     Proves each construct outside the supported subset is refused with
    ///     <see cref="NotSupportedException"/>, naming the type and what it needs.
    /// </summary>
    /// <param name="type">The type to derive from.</param>
    /// <param name="fragment">What the refusal must mention.</param>
    [Theory]
    [InlineData(typeof(RecursiveNode), "recursive")]
    [InlineData(typeof(WithDictionary), "open object")]
    [InlineData(typeof(WithObject), "no declared type")]
    [InlineData(typeof(WithElement), "no declared type")]
    [InlineData(typeof(WithPolymorphism), "polymorphism")]
    [InlineData(typeof(WithUnion), "polymorphism")]
    public void StructuredOutputSchema_Create_UnsupportedConstruct_IsRefused(Type type, string fragment)
    {
        // Act
        var thrown = Assert.Throws<NotSupportedException>(
            () => StructuredOutputSchema.Create(type, StructuredOutputSchema.BuildStrictOptions(null), null));

        // Assert: it names the type and says nothing was sent
        Assert.Contains(type.Name, thrown.Message, StringComparison.Ordinal);
        Assert.Contains(fragment, thrown.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was sent", thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a root that is not an object is refused.
    /// </summary>
    [Fact]
    public void StructuredOutputSchema_Create_NonObjectRoot_IsRefused()
    {
        // Act and assert
        Assert.Throws<NotSupportedException>(() => StructuredOutputSchema.Create<List<string>>());
        Assert.Throws<NotSupportedException>(() => StructuredOutputSchema.Create<string>());
        Assert.Throws<NotSupportedException>(() => StructuredOutputSchema.Create<int>());
    }

    /// <summary>
    ///     A review of a product.
    /// </summary>
    [Description("A review of a product.")]
    public sealed record Review
    {
        /// <summary>Gets the title.</summary>
        [Description("The title.")]
        public required string Title { get; init; }

        /// <summary>Gets the rating.</summary>
        public int Rating { get; init; }

        /// <summary>Gets optional notes.</summary>
        public string? Notes { get; init; }

        /// <summary>Gets the verdict.</summary>
        public Verdict Verdict { get; init; }

        /// <summary>Gets the tags.</summary>
        public required List<string> Tags { get; init; }

        /// <summary>Gets the author.</summary>
        public required Person Author { get; init; }
    }

    /// <summary>A verdict.</summary>
    public enum Verdict
    {
        /// <summary>Good.</summary>
        Good,

        /// <summary>Bad.</summary>
        Bad,
    }

    /// <summary>A person.</summary>
    /// <param name="Name">The name.</param>
    public sealed record Person(string Name);

    /// <summary>A type whose properties have defaults.</summary>
    public sealed class WithDefaults
    {
        /// <summary>Gets or sets the count.</summary>
        public int Count { get; set; } = 3;

        /// <summary>Gets or sets the label.</summary>
        public string Label { get; set; } = "x";
    }

    /// <summary>A type that refers to itself.</summary>
    public sealed class RecursiveNode
    {
        /// <summary>Gets or sets the next node.</summary>
        public RecursiveNode? Next { get; set; }
    }

    /// <summary>A type with a dictionary.</summary>
    public sealed class WithDictionary
    {
        /// <summary>Gets or sets the map.</summary>
        public Dictionary<string, string> Map { get; set; } = [];
    }

    /// <summary>A type with an untyped value.</summary>
    public sealed class WithObject
    {
        /// <summary>Gets or sets the value.</summary>
        public object? Value { get; set; }
    }

    /// <summary>A type with a raw JSON element.</summary>
    public sealed class WithElement
    {
        /// <summary>Gets or sets the element.</summary>
        public JsonElement Element { get; set; }
    }

    /// <summary>An abstract base with derived types.</summary>
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
    [JsonDerivedType(typeof(Cat), "cat")]
    [JsonDerivedType(typeof(Dog), "dog")]
    public abstract class Animal
    {
    }

    /// <summary>A cat.</summary>
    public sealed class Cat : Animal
    {
    }

    /// <summary>A dog.</summary>
    public sealed class Dog : Animal
    {
    }

    /// <summary>A type with a polymorphic property.</summary>
    public sealed class WithPolymorphism
    {
        /// <summary>Gets or sets the pet.</summary>
        public Animal Pet { get; set; } = new Cat();
    }

    /// <summary>A type whose property is a union of two shapes.</summary>
    public sealed class WithUnion
    {
        /// <summary>Gets or sets the pet.</summary>
        public Animal? Other { get; set; }
    }
}
