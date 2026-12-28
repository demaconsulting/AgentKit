## StructuredOutputValidation

![AgentKit Core Structure](AgentKitCoreView.svg)

The `StructuredOutputValidation` static class checks a model's reply against a strict schema and
describes every problem without quoting the reply. It is internal to the library.

### Purpose

**Two gates, one authority.** `System.Text.Json`'s strict deserialization is the authoritative gate for
what a reply means: unmapped members, required members, nullable annotations and types are all
enforced by it. A schema-guided walk over the parsed reply runs first, because deserialization stops
at its first failure and a model correcting its reply is better served by every problem at once. The
walk also enforces the one rule the serializer does not, that every property in the schema is present.
A third, optional gate runs the caller's business rule on a reply that already passed both.

**Nothing from the reply is ever echoed.** Messages are fixed templates filled with names taken from the
schema. An unexpected property is reported by the location of its name and the properties that are
allowed, never by its own name; an invalid value by its expected type and the kind found, never by
its content; a syntax error by line and position, never by the offending text; a residual
serializer failure by a path made of schema names only, never by the serializer's message, which can
quote the text. That is what makes the result safe to send back to the model as a correction. The
single exception is the caller's own business-rule message, which is bounded but not authored here.

**Bounded.** At most 20 errors are reported for one reply, and the walk stops as soon as the 20th is
recorded, so a reply of a million unexpected properties or wrong array items costs no more work than twenty.
A reply longer than 1,048,576 characters is refused before it is parsed, indexed or walked, because those
costs grow with the reply and the provider's output is bounded only when the caller set a token ceiling.
Each business-rule message is cut to 200 characters, and a correction message describes at most 4,000
characters of errors, cut only between errors.

### Data Model

- **`MaxErrors`** (`const int`, 20) — the most errors reported for one reply.
- **`MaxRuleMessageLength`** (`const int`, 200) — the longest a business-rule message may be.
- **`MaxCorrectionDetailLength`** (`const int`, 4,000) — the most characters of error description a
  correction message carries.
- **`MaxReplyLength`** (`const int`, 1,048,576) — the longest reply, in characters, that is parsed and
  walked.
- **`Root`** (`const string`, `$`) — the root path.
- **`Locator`** (private nested class) — indexes the reply once: the byte offset where each line
  starts, and the byte offset of each value or member by a key (a path of escaped names and array
  indexes). It maps a key to a one-based line and a one-based position counted in characters.

The class holds no state between calls.

### Key Methods

#### Validate&lt;T&gt;(string reply, JsonObject schema, JsonSerializerOptions strictOptions, Func&lt;T, IEnumerable&lt;string&gt;&gt;? rules, out T? value)

**Purpose:** Read and validate a reply and return the problems found.

**Algorithm:**

1. A null, empty or blank reply is one `InvalidJson` error at `$` with no location, "The reply is empty".
2. A reply longer than `MaxReplyLength` characters is one `InvalidJson` error at `$` with no location, "The
   reply is longer than 1,048,576 characters". It is returned before the reply is parsed, indexed or walked,
   and quotes nothing from the reply.
3. Parse the reply as UTF-8 with trailing commas, comments and duplicate properties refused. A
   `JsonException` becomes one `InvalidJson` error at `$` with the line and position of the failure and
   the fixed text "The reply is not valid JSON". The exception's own message is discarded.
4. Index the reply with a `Locator` and walk the document and the schema together (below), recording
   every structural problem.
5. When the walk found none, deserialize with the strict options. A `JsonException` becomes one
   `WrongType` error from `Residual`, located by the exception's path only when every segment is the
   root, an array index or a property name the schema declares, and otherwise at `$`.
6. When there are still no errors, a value was read, and a rule was given, run the rule and add its
   messages as errors (below).
7. When there are any errors, `value` is the default.

**Preconditions:** `schema` and `strictOptions` come from `StructuredOutputSchema` for the same type.

**Postconditions:** An empty list means `value` is the valid value; a non-empty list means `value` is
the default. No error holds text from the reply.

#### Walk(JsonElement element, JsonObject schema, string path, string key, Locator locator, List&lt;StructuredOutputError&gt; errors) (private)

**Algorithm:** Stop when 20 errors are recorded. For a null value, report `NullNotAllowed` unless the
schema allows null. For a value whose JSON kind is not one the schema declares, report `WrongType`
("Expected {types} but found {kind}"), where an integer must also fit a signed or an unsigned 64-bit integer, so
a value such as the largest unsigned 64-bit number is an integer for the walk and the target type decides
whether it fits. For a
string whose schema has `enum`, report `NotAllowedValue` listing the allowed values when it is not
one of them. For an object walk its properties; for an array walk each item under an indexed path,
checking the cap before each item, so no path or key is built for an item no error will report.

#### WalkObject(...) (private)

**Algorithm:** For each member of the reply object, first stop when 20 errors are recorded, before a key is
built, the locator consulted or an error allocated. Then, when the schema has no such property, report
`UnexpectedProperty` at the object's path, located at the member name, listing the allowed property
names; otherwise walk the member under `{path}.{name}`. Then, for each schema property not present,
report `MissingProperty` at `{path}.{name}`, located at the object, again only while fewer than 20 errors
are recorded.

#### CorrectionMessage(IReadOnlyList&lt;StructuredOutputError&gt; errors)

**Purpose:** Compose the message sent to the model after an invalid reply.

**Algorithm:** Take at most `MaxErrors` of the errors, even when more are handed in. Join their
`ToDisplayString()` with `; ` while the joined text stays within `MaxCorrectionDetailLength` characters,
stopping at the first error that would not fit; only when a single first error is longer than the whole
budget is it cut mid-text. When any error was left out, append `further problems omitted` (after the
separator when something precedes it). Return exactly
`Your reply was not valid: {errors}. Reply with only JSON matching the schema.`

**Preconditions:** `errors` is non-empty.

**Postconditions:** The message holds the template and the errors, which quote nothing from the reply, and
its described part is at most 4,000 characters (plus the fixed omission notice), however many or however long
the errors are.

#### AddRuleErrors(IEnumerable&lt;string&gt;? messages, List&lt;StructuredOutputError&gt; errors) (private)

**Algorithm:** Drop null and blank messages, take at most 20, replace every control character with a
space, trim, cut to 200 characters, and add each as a `BusinessRule` error at `$` with no location.

### Error Handling

| Condition | Handling |
| --- | --- |
| Empty reply | `InvalidJson` error; no exception |
| Syntax error, trailing content, comment, duplicate property, fence | `InvalidJson` error with line and position |
| Structural mismatch | One error per problem, up to 20 |
| Failure only the serializer finds | `WrongType` error located by schema names only |
| Failure inside the caller's business rule | Propagates to the caller |

A parse exception's own message is discarded, and this unit adds no handling around the business rule.
Validation never throws for a bad reply; every problem is an error in the returned list.

### Dependencies

- **StructuredOutput** — supplies `StructuredOutputError` and `StructuredOutputErrorKind`; see
  *StructuredOutput Unit Design*.
- **StructuredOutputSchema** — supplies `DeclaredTypes`, used to read the types a schema node declares;
  the schema and strict options it is given come from the same unit; see *StructuredOutputSchema Unit
  Design*.
- **System.Text.Json** (part of the .NET runtime, not an OTS item) — parses the reply and is the
  authoritative deserializer.

### Callers

- **ProviderCompletion** — validates each reply of a structured call and composes each correction; see
  *ProviderCompletion Unit Design*.
