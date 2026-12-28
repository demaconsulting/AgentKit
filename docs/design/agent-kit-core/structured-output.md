## StructuredOutput

![AgentKit Core Structure](AgentKitCoreView.svg)

The `StructuredOutput` unit is the set of public types a structured completion is described with: the
options a caller states, the errors found in a reply, the attempts recorded, the result returned and
the exception raised when no reply was valid.

### Purpose

**Why a unit of types.** A structured completion asks a model for one JSON reply that matches a .NET
type, checks the reply, and asks again when it is wrong. The loop itself lives in the
`ProviderCompletion` unit; this unit owns the vocabulary the loop speaks, so that what a caller
states, what an auditor reads and what is thrown are defined in one place.

**Nothing from the reply or the input is quoted.** A correction message goes back to the model, so any
text an attacker wrote into the input and induced the model to repeat would travel round the loop as
an instruction if it were quoted. A `StructuredOutputError` therefore carries fixed library text, a path made
only of names the contract declares and array indexes, and a location, never the reply's own text. The one
exception is the `BusinessRule` kind, whose message
comes from the caller's own check and is the caller's responsibility, which the option documents.
`StructuredOutputException` follows the same rule: its message is fixed text with counts only, safe
to log and to show, and the raw replies are on `Attempts` for audit, to be treated as untrusted.

**Every attempt is recorded.** The result lists each reply in order, valid or not, with the metadata of
the call that produced it, so an auditor can see what the model said, what was wrong with it and what
each call cost.

**Bounded.** A call may ask for at most ten corrections, because each is another paid call.

### Data Model

- **`StructuredOutputPreference`** (enum) — how the schema is enforced: `Auto` (native when the
  provider supports it, otherwise stated in the instructions), `Native` (required; fail before
  sending when the provider cannot), `Prompt` (always stated in the instructions). The reply is
  validated here in every case.
- **`StructuredOutputErrorKind`** (enum) — `InvalidReply` (the reply could not be deserialized as the
  required type) and `BusinessRule` (the caller's own check rejected the value).
- **`StructuredOutputError`** (sealed record) — `Kind`, `Path` (a JSON path such as
  `$.items[2].name`, with `$` the root), `Line` and `ByteColumn` (one-based; the column counts UTF-8 bytes;
  null when the problem has no location) and `Message` (what is wrong). Invariant: for an `InvalidReply`
  the message and path contain only fixed text and names the contract declares.
- **`StructuredAttempt`** (sealed record) — `Index` (zero-based), `Text` (the raw reply, untrusted),
  `Metadata` (a `ProviderCallMetadata`) and `Errors`. `IsValid` is true when `Errors` is empty.
- **`CompletionResult<T>`** (sealed record) — `Value`, `Text`, `Metadata` of the call that produced
  the valid reply, and `Attempts`, every attempt in order ending with the valid one.
- **`StructuredOutputOptions<T>`** (sealed class) — `MaxCorrections` (default 2, range 0 to
  `MaxCorrectionsLimit` = 10, validated by the setter), `Preference` (default `Auto`), `Validate`
  (an optional business-rule delegate returning one string per problem), `SerializerOptions`
  (optional, copied before use) and `SchemaName` (optional; derived from the type's name when null, and
  an explicit invalid name is rejected before any session is created).
- **`StructuredOutputException`** (sealed class, derives from `InvalidOperationException`) —
  `Attempts` (a read-only copy of every attempt) and `FinalErrors` (the errors of the last attempt).
  The constructor is internal; only the completion loop raises it.

### Key Methods

#### StructuredOutputError.ToDisplayString()

**Purpose:** Format the error as the short single-line text used in a correction message.

**Algorithm:** When both `Line` and `ByteColumn` are present, return
`{Path} (line {Line}, byte column {ByteColumn}): {Message}`; otherwise return `{Path}: {Message}`.

**Postconditions:** A single line containing nothing beyond the error's own fields.

#### StructuredOutputOptions&lt;T&gt;.MaxCorrections (init)

**Purpose:** Validate the correction budget when it is set.

**Algorithm:** Refuse a negative value, then refuse a value above `MaxCorrectionsLimit`, then store it.

**Preconditions:** The value is between 0 and 10 inclusive. Zero means the first reply must be valid.

#### StructuredOutputException(IReadOnlyList&lt;StructuredAttempt&gt; attempts)

**Purpose:** Build the exception from the attempts made.

**Algorithm:** Refuse a null list and an empty list. Compose the message
`The model did not produce a valid structured reply after {n} attempt(s); the last attempt had {m}
error(s). See Attempts for details.` from the attempt count and the error count of the last attempt
only. Store a read-only copy of the attempts and the last attempt's errors.

**Preconditions:** At least one attempt.

**Postconditions:** The message holds counts and no text from any reply or input.

### Error Handling

| Condition | Handling |
| --- | --- |
| `MaxCorrections` outside 0 to 10 | `ArgumentOutOfRangeException` from the setter |
| Exception built with null or no attempts | `ArgumentNullException` or `ArgumentException` (internal constructor) |
| No valid reply within the allowed corrections | The completion loop throws `StructuredOutputException` |

The business-rule delegate is called by `StructuredOutputValidation`, which bounds what it returns; an
exception thrown by the delegate propagates to the caller of the completion.

### Dependencies

- **ProviderCallMetadata** — the type of the metadata each attempt and the result carry; see
  *ProviderCallMetadata Unit Design*.
- **System.Text.Json** (part of the .NET runtime, not an OTS item) — supplies
  `JsonSerializerOptions` for the serializer options.

### Callers

- **ProviderCompletion** — takes `StructuredOutputOptions<T>`, builds each `StructuredAttempt`, returns
  `CompletionResult<T>` and throws `StructuredOutputException`; see *ProviderCompletion Unit Design*.
- **StructuredOutputValidation** — produces `StructuredOutputError` values; see *StructuredOutputValidation
  Unit Design*.
- **Applications** — state the options, read the result and its attempts, and catch the exception.
