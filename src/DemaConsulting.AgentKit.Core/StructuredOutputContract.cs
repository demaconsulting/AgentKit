using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Core;

/// <summary>
///     The frozen contract a structured reply must satisfy: the strict deserialization metadata, the
///     schema sent to the provider, and the names an error path may safely show.
/// </summary>
/// <typeparam name="T">The type the reply is read as.</typeparam>
/// <param name="TypeInfo">The strict metadata the whole reply is deserialized with.</param>
/// <param name="SchemaFormat">The detached native response format carrying the exported schema.</param>
/// <param name="SafePropertyNames">The JSON property names the contract declares; the only names an error path may carry.</param>
internal sealed record StructuredOutputContract<T>(
    JsonTypeInfo<T> TypeInfo,
    ChatResponseFormatJson SchemaFormat,
    IReadOnlySet<string> SafePropertyNames);

/// <summary>
///     Builds the strict contract for a .NET type from one serializer configuration, so the schema
///     sent to the provider and the gate the reply passes through cannot disagree.
/// </summary>
/// <remarks>
///     <para>
///     The caller's serializer options are copied, never mutated. Strict settings are applied to the
///     copy (unmapped members, comments, trailing commas, duplicate properties and non-string
///     numbers are errors; names are case-sensitive; nullable annotations and required constructor
///     parameters are respected; enumerations are strings), and a wrapping type-info resolver marks
///     every deserializable member required and every object closed. The schema is then exported from
///     that same metadata with <see cref="AIJsonUtilities.CreateJsonSchema"/>, which uses
///     <c>System.Text.Json</c>'s schema exporter, and cloned out of its backing document.
///     </para>
///     <para>
///     Successful deserialization is not full JSON Schema validation: the framework does not enforce
///     every nullability case (a null root and the elements of collections or generic members are not
///     covered), and constraints such as <c>pattern</c> are exported but not checked on read.
///     </para>
/// </remarks>
internal static class StructuredOutputContract
{
    /// <summary>
    ///     Creates the contract for a type.
    /// </summary>
    /// <typeparam name="T">The type the reply is read as; must serialize as a JSON object.</typeparam>
    /// <param name="serializerOptions">The caller's options, or <see langword="null"/> for the defaults.</param>
    /// <param name="schemaName">
    ///     The schema name, or <see langword="null"/> to derive one from the type's name. An explicit
    ///     name must be 1 to 64 characters from <c>[A-Za-z0-9_-]</c>.
    /// </param>
    /// <returns>The frozen contract.</returns>
    /// <exception cref="ArgumentException"><paramref name="schemaName"/> is explicit and invalid.</exception>
    /// <exception cref="NotSupportedException">
    ///     The type is not a JSON object, has an extension-data member, or has a member that is
    ///     written but cannot be read back, so the schema would ask for data the contract cannot take.
    /// </exception>
    internal static StructuredOutputContract<T> Create<T>(JsonSerializerOptions? serializerOptions, string? schemaName)
    {
        if (schemaName is not null && !ProviderCapabilities.IsValidSchemaName(schemaName))
        {
            throw new ArgumentException(
                "A schema name must be 1 to 64 characters from letters, digits, underscores and hyphens.",
                nameof(schemaName));
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        var strict = serializerOptions is null ? new JsonSerializerOptions() : new JsonSerializerOptions(serializerOptions);

        strict.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        strict.RespectNullableAnnotations = true;
        strict.RespectRequiredConstructorParameters = true;
        strict.PropertyNameCaseInsensitive = false;
        strict.NumberHandling = JsonNumberHandling.Strict;
        strict.AllowTrailingCommas = false;
        strict.ReadCommentHandling = JsonCommentHandling.Disallow;
        strict.AllowDuplicateProperties = false;
        strict.TypeInfoResolver = new ContractResolver(strict.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver(), names);

        // Enumerations are exchanged as their names: a model asked for a number would have to guess
        // an ordinal, and the schema would say "integer" instead of listing the allowed values.
        if (!strict.Converters.Any(converter => converter is JsonStringEnumConverter))
        {
            strict.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        }

        var typeInfo = (JsonTypeInfo<T>)strict.GetTypeInfo(typeof(T));
        var schema = AIJsonUtilities.CreateJsonSchema(
            typeof(T),
            serializerOptions: strict,
            inferenceOptions: new AIJsonSchemaCreateOptions
            {
                TransformOptions = new AIJsonSchemaTransformOptions
                {
                    DisallowAdditionalProperties = true,
                    RequireAllProperties = true,
                    MoveDefaultKeywordToDescription = true,
                },
            }).Clone();

        if (!schema.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != "object")
        {
            throw new NotSupportedException(
                $"The type '{typeof(T).Name}' is not a JSON object; a structured reply must be an object.");
        }

        var description = schema.TryGetProperty("description", out var text) ? text.GetString() : null;
        var format = ChatResponseFormat.ForJsonSchema(
            schema,
            schemaName ?? GenerateName(typeof(T)),
            description);

        return new StructuredOutputContract<T>(typeInfo, format, names.ToFrozenSet(StringComparer.Ordinal));
    }

    /// <summary>
    ///     Derives a schema name from a type's name by replacing characters providers refuse.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>A valid name, at most 64 characters.</returns>
    private static string GenerateName(Type type)
    {
        var cleaned = new string([.. type.Name.Select(c => ProviderCapabilities.IsValidSchemaName(c.ToString()) ? c : '_')]);

        return cleaned.Length == 0 ? ProviderCapabilities.DefaultSchemaName : cleaned[..Math.Min(cleaned.Length, ProviderCapabilities.MaxSchemaNameLength)];
    }

    /// <summary>
    ///     Applies the contract to every object type the wrapped resolver describes.
    /// </summary>
    /// <param name="inner">The caller's resolver, or the default reflection resolver.</param>
    /// <param name="names">Where each declared property name is recorded.</param>
    private sealed class ContractResolver(IJsonTypeInfoResolver inner, HashSet<string> names) : IJsonTypeInfoResolver
    {
        /// <inheritdoc/>
        public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options)
        {
            var info = inner.GetTypeInfo(type, options);
            if (info is not { Kind: JsonTypeInfoKind.Object })
            {
                return info;
            }

            info.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
            foreach (var property in info.Properties)
            {
                if (property.IsExtensionData)
                {
                    throw new NotSupportedException(
                        $"The type '{type.Name}' has an extension-data member, which would accept the unknown members the contract refuses.");
                }

                // An ignored member is neither written nor read, so the contract does not mention it.
                if (property is { Get: null, Set: null, AssociatedParameter: null })
                {
                    continue;
                }

                if (property.Set is null && property.AssociatedParameter is null)
                {
                    throw new NotSupportedException(
                        $"The member '{property.Name}' of '{type.Name}' cannot be read back, so the schema would ask for data the contract cannot accept.");
                }

                property.IsRequired = true;
                names.Add(property.Name);
            }

            return info;
        }
    }
}
