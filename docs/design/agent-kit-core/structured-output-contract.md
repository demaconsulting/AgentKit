## StructuredOutputContract

![AgentKit Core Structure](AgentKitCoreView.svg)

The `StructuredOutputContract` static class builds, for a .NET type, the one strict contract a structured
reply must satisfy: the metadata the whole reply is deserialized with, the JSON schema sent to the provider,
and the property names an error path may safely show. The unit is internal; `ProviderCompletion` builds the
contract and the validator reads from it.

### Purpose

**One configuration, two uses.** The schema and the reading of the reply are derived from the same strict
serializer configuration, so what the provider is asked for and what is accepted cannot disagree. The
caller's `JsonSerializerOptions` are copied, never mutated. On the copy, unmapped members are disallowed,
nullable annotations and required constructor parameters are respected, property names are case-sensitive,
numbers must be numbers, and comments, trailing commas and duplicate properties are refused. Enumerations
are exchanged as their names, with a string enumeration converter that refuses integers added when none is
present, because a model asked for a number would have to guess an ordinal.

**Every member required, every object closed.** A wrapping `IJsonTypeInfoResolver` is installed over the
caller's resolver (or the default reflection resolver). For every object type it describes, it disallows
unmapped members and marks every readable member required, because a reply that may omit a member cannot be
told apart from one that forgot it. A member that may be absent is declared nullable instead. The wrapper
also covers a caller's source-generated resolver, so the contract applies however metadata is supplied.

**Schema from the framework.** The schema is exported from that same metadata with
`AIJsonUtilities.CreateJsonSchema`, with additional properties disallowed and every property required. It is
then cloned out of its backing document so it stays valid after that document is disposed, and wrapped as a
native `ChatResponseFormatJson` carrying the schema name and the root description.

**Not full schema validation.** Successful deserialization is not complete JSON Schema validation: the
framework does not enforce every nullability case (a null root and the elements of collections are not
covered), and a constraint such as `pattern` is exported but not checked on read.

### Data Model

`StructuredOutputContract<T>` is an internal record:

- **`TypeInfo`** (`JsonTypeInfo<T>`) — the strict metadata the whole reply is deserialized with.
- **`SchemaFormat`** (`ChatResponseFormatJson`) — the detached native response format carrying the schema.
- **`SafePropertyNames`** (`IReadOnlySet<string>`) — the JSON property names the contract declares; the only
  names an error path may carry.

Invariant: in the exported schema the root is a closed object, and every member of every object the
resolver describes is required.

### Key Methods

#### Create&lt;T&gt;(JsonSerializerOptions? serializerOptions, string? schemaName) (internal)

**Purpose:** Build the contract for `T`.

**Algorithm:**

1. Reject an explicit `schemaName` that is not 1 to 64 characters from letters, digits, underscore and
   hyphen, with `ArgumentException`.
2. Copy the caller's options (or start from defaults) and apply the strict settings above, wrapping the
   resolver and adding the string enumeration converter when none is present.
3. Obtain the type metadata for `T` from the copy.
4. Export the schema with `AIJsonUtilities.CreateJsonSchema` and clone it.
5. Refuse, with `NotSupportedException`, a schema whose root is not an object.
6. Build the response format from the schema, its root description and the schema name, which is the
   explicit name or one derived from the type.

**Postconditions:** A frozen contract; the caller's options are unchanged.

#### GenerateName(Type type) (private)

**Algorithm:** Replace each character of the type's name that providers refuse with an underscore and cut
to 64 characters; return the default name `response` if nothing remains. For example `Box<int>` becomes
`Box_1`.

#### ContractResolver.GetTypeInfo(Type type, JsonSerializerOptions options) (private)

**Algorithm:** Ask the wrapped resolver for the type's metadata. For a non-object type, return it
unchanged. For an object type, disallow unmapped members and examine each property: refuse extension data;
skip a property the serializer ignores (neither read nor written); refuse a property that is written but
cannot be read back; otherwise mark it required and record its JSON name.

### Error Handling

| Condition | Handling |
| --- | --- |
| Explicit schema name outside 1 to 64 characters from letters, digits, underscore, hyphen | `ArgumentException` |
| Root that is not a JSON object | `NotSupportedException` |
| Extension-data member | `NotSupportedException` |
| Member that is written but cannot be read back | `NotSupportedException` |
| Null `serializerOptions` or `schemaName` | Not an error; defaults and a derived name are used |
| Failure inside the framework's metadata or schema export | Propagates unchanged |

All refusals are raised when the contract is built, so an unusable type costs no call. A dictionary or
other open object root is not refused specially, and a recursive type is accepted with the framework's
own reference handling.

### Dependencies

- **System.Text.Json** (part of the .NET runtime, not an OTS item) — supplies serializer options, type
  metadata and the string enumeration converter.
- **Microsoft.Extensions.AI** (an OTS item) — supplies `AIJsonUtilities.CreateJsonSchema` and
  `ChatResponseFormat`.
- **ProviderCallOptions** — `ProviderCapabilities.IsValidSchemaName`, `MaxSchemaNameLength` and
  `DefaultSchemaName` define the one schema-name rule; see *ProviderCallOptions Unit Design*.

### Callers

- **ProviderCompletion** — builds the contract before creating a session and sends the schema as the
  native response format or states it in the instructions; see *ProviderCompletion Unit Design*.
- **StructuredOutputValidation** — reads each reply with the contract's metadata and quotes only its safe
  names; see *StructuredOutputValidation Unit Design*.
