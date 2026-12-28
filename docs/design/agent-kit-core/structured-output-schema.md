## StructuredOutputSchema

![AgentKit Core Structure](AgentKitCoreView.svg)

The `StructuredOutputSchema` record is a strict JSON schema derived from a .NET type, in the subset
every structured-output provider accepts and this library can validate.

### Purpose

**Generated, then tightened.** The schema comes from `System.Text.Json`'s `JsonSchemaExporter` over
serializer options with strict settings, so the schema and the reading of the reply are derived from
the same type and the same options. The unit then tightens the result: every object is closed
(`additionalProperties: false`) and lists every one of its properties as required, because a reply
that may omit a property cannot be told apart from one that forgot it. A property that may be absent
in the reply is declared nullable instead.

**A subset, refused early.** The supported subset is objects, arrays, strings, numbers, integers,
booleans, enumerations (as their string names, with `enum`) and nullable forms of those, with a
`[Description]` carried as `description`. The root must be a non-nullable object. A type needing
recursion or a shared reference (`$ref`), a dictionary or open object, polymorphism, a union or a
tuple, or a value with no declared type such as `object` or `JsonElement` is refused with
`NotSupportedException` when the schema is derived — before a session exists and before anything is
sent — with a message naming the type and the path of the construct.

**Keywords removed.** `$schema`, `$id`, `format`, `pattern` and `default` are removed from what is sent.
A constraint the type imposes is still enforced when the reply is read by the serializer, but it is
not sent to the provider.

### Data Model

- **`Name`** (`string`) — the schema name sent to the provider: letters, digits, underscores and
  hyphens, at most 64 characters, never empty.
- **`Schema`** (`JsonElement`) — the strict schema, as a JSON object.
- **`Description`** (`string?`) — the description of the root type, or null.
- **`RefusedKeywords`** (private) — `oneOf`, `anyOf`, `allOf`, `not`, `if`, `then`, `else`,
  `patternProperties`, `prefixItems`, `dependentSchemas`, `dependentRequired`,
  `unevaluatedProperties` and `unevaluatedItems`: their presence means the type is outside the subset.
- **`RemovedKeywords`** (private) — `$schema`, `$id`, `format`, `pattern`, `default`.

Invariant: in a schema this unit returns, every object schema is closed, its `required` array lists
every key of its `properties`, and every node declares a `type`.

### Key Methods

#### Create&lt;T&gt;(JsonSerializerOptions? options = null, string? name = null)

**Purpose:** Public entry point deriving the strict schema for `T`.

**Algorithm:** Build the strict options from `options`, then derive the schema for `typeof(T)` as
below.

#### BuildStrictOptions(JsonSerializerOptions? source) (internal)

**Purpose:** Build the serializer options a reply is read with.

**Algorithm:** Copy the caller's options, or start from defaults. On the copy: disallow unmapped
members; respect nullable annotations and required constructor parameters; make property names
case-sensitive; require numbers to be numbers; refuse trailing commas, comments and duplicate
properties; default the type-info resolver; and add a string enumeration converter that refuses
integer values when none is present. The caller's naming policy and converters are kept.

**Postconditions:** A new options instance; the original is never changed. Enumerations are exchanged as
names because a model asked for a number would have to guess an ordinal.

#### Create(Type type, JsonSerializerOptions strictOptions, string? name) (internal)

**Purpose:** Derive the strict schema for a type with already-strict options.

**Algorithm:**

1. Ask `JsonSchemaExporter` for the schema node, treating null-oblivious types as non-nullable and
   adding each type's or property's `[Description]` as `description`.
2. Refuse, with `NotSupportedException`, a result that is not a JSON object, and a root that does not
   declare `object` or that also allows `null`.
3. Tighten the tree (below).
4. Read the root description, parse the node into a `JsonElement` and sanitize the name.

#### Tighten(JsonObject node, string path, string typeName) (private)

**Algorithm:** Refuse a node with `$ref`; refuse a node with any refused keyword; remove the removed
keywords; give a string enumeration the `type` the exporter leaves implicit (`string`, or
`string` and `null` when null is allowed); refuse a node with no declared type; for an object, close
and require it; for an array, refuse a missing item schema and tighten the items. Each refusal states
that nothing was sent.

#### TightenObject(JsonObject node, string path, string typeName) (private)

**Algorithm:** Refuse an object whose `additionalProperties` is not the Boolean false (a dictionary or
open object). Make `required` the list of every property key, in declaration order, and tighten each
property schema.

#### SanitizeName(string? name, Type type) (private)

**Algorithm:** Start from the given name, or the type's name when it is null or blank. Replace every
character outside letters, digits, underscore and hyphen with an underscore. Cut to 64 characters.
Return `response` if the result is empty.

#### DeclaredTypes(JsonObject node) (internal)

Reads the `type` of a node as a list, whether it is one string or an array; null when there is none.
`StructuredOutputValidation` uses it to walk the same schema.

#### ToNode() (internal)

Returns a fresh `JsonObject` copy of the schema for the validator to walk.

### Error Handling

| Condition | Handling |
| --- | --- |
| Type needing recursion, a dictionary, polymorphism, a union, a tuple or an untyped value | `NotSupportedException` |
| Root that is not an object, or is nullable | `NotSupportedException` |
| Null `options` | Not an error; the defaults are used |
| Failure inside `JsonSchemaExporter` | Propagates unchanged |

The `NotSupportedException` for a construct names the type, the path and the construct, and ends
"Nothing was sent." All refusals are raised where the schema is derived, so an unsupported type costs no
call.

### Dependencies

- **System.Text.Json** (part of the .NET runtime, not an OTS item) — supplies `JsonSchemaExporter`,
  `JsonSerializerOptions`, the string enumeration converter and `JsonNode`.

### Callers

- **ProviderCompletion** — builds the strict options and derives the schema before creating a session;
  the schema is stated in the instructions or sent as the native response format; see *ProviderCompletion
  Unit Design*.
- **StructuredOutputValidation** — walks the schema through `ToNode` and `DeclaredTypes`; see
  *StructuredOutputValidation Unit Design*.
- **Applications** — may derive a schema themselves with `Create<T>`, for example to review what a type
  produces.
