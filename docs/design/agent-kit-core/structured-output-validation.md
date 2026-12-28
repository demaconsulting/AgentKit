## StructuredOutputValidation

![AgentKit Core Structure](AgentKitCoreView.svg)

The `StructuredOutputValidation` static class reads a model's reply through the strict contract and
describes any problem without quoting the reply. It is internal to the library.

### Purpose

**One gate.** `System.Text.Json`'s strict deserialization of the whole reply is the authority on what the
reply means: syntax, trailing content, unknown and duplicate members, missing required members, nullable
annotations and types are all enforced by it, using the metadata of `StructuredOutputContract`. A failure
is reported as one located error. Deserialization stops at its first failure, so a failed reply yields one
error; the correction loop converges over a few calls, and no second type system is needed to report more.
A second, optional gate runs the caller's business rule on a value that deserialized.

**Nothing from the reply is ever echoed.** Messages are fixed templates. The serializer's own message, which
can quote names and values, is never copied. Its path is shown only when every segment is a name the
contract declares or an array index; otherwise the path is the root, `$`. The line and the one-based UTF-8
byte column are kept as the reader reports them. That is what makes the result safe to send back to the
model as a correction. The single exception is the caller's own business-rule message, which is bounded
but not authored here.

**Bounded.** A reply longer than 1,048,576 characters is refused before it is deserialized, because the cost grows with
the reply and the provider's output is bounded only when the caller set a token ceiling. Blank business-rule messages
are dropped first and at most 20 of the others are taken, each message is cut to 200 characters, at most 1,000 raw
entries of the rule list are inspected (a list still going after that is refused, never accepted on the entries that
were read), and a correction message describes at most 4,000 characters of errors, cut only between errors.

### Data Model

- **`MaxErrors`** (`const int`, 20) — the most non-blank rule messages taken for one reply, and the most errors a
  correction message describes.
- **`MaxInspectedRuleMessages`** (`const int`, 1,000) — the most raw entries, blank or not, read from the rule list
  for one reply.
- **`MaxRuleMessageLength`** (`const int`, 200) — the longest a business-rule message may be.
- **`MaxCorrectionDetailLength`** (`const int`, 4,000) — the most characters of error description a
  correction message carries.
- **`MaxReplyLength`** (`const int`, 1,048,576) — the longest reply, in characters, that is deserialized.
- **`Root`** (`const string`, `$`) — the root path.

The class holds no state between calls.

### Key Methods

#### Validate&lt;T&gt;(string reply, StructuredOutputContract&lt;T&gt; contract, Func&lt;T, IEnumerable&lt;string&gt;&gt;? validator, out T? value)

**Purpose:** Read and validate a reply and return the problems found.

**Algorithm:**

1. A reply longer than `MaxReplyLength` characters is one `InvalidReply` error at `$` with no location,
   "The reply is longer than 1,048,576 characters". It is returned before the reply is deserialized and
   quotes nothing from it.
2. Deserialize the whole reply with the contract's metadata, reading its strict UTF-8 encoding. A reply that
   cannot be encoded (an unpaired UTF-16 surrogate, anywhere) is one `InvalidReply` error at `$` with the
   same fixed message and no location. A `JsonException` becomes one `InvalidReply`
   error with the fixed message "The reply could not be deserialized as the required output type", located
   by the sanitized path, the one-based line and the one-based byte column; the exception's own message is
   discarded.
3. A deserialized null (the reply `null`) is one `InvalidReply` error at `$`, "The reply is null; a JSON
   object is required".
4. Run the caller's validator, when given, on the value and add its messages as `BusinessRule` errors
   (below).
5. When there are no errors, `value` is the deserialized value; otherwise it is the default.

**Preconditions:** `contract` was built for `T` by `StructuredOutputContract`.

**Postconditions:** An empty list means `value` is the valid value; a non-empty list means `value` is the
default. No error holds text from the reply. The returned list is read-only.

#### Rule messages (within Validate)

**Algorithm:** Read the rule list one entry at a time. Drop null and blank messages, and stop once `MaxErrors`
non-blank messages are taken, so blank entries can neither hide a real failure behind them nor count against
that limit. Cut each taken message to `MaxRuleMessageLength` characters before any other processing, so a huge
message costs no more than the limit; replace every control character with a space, trim, and add each as a
`BusinessRule` error at `$` with no location. A validator that yields only blank messages adds no error.

Reading is bounded by `MaxInspectedRuleMessages` raw entries. When an entry past that bound exists, the unread
tail could hold a failure, so the reply fails closed: one more `BusinessRule` error at `$` carries the fixed
message "The validator reported more than 1,000 entries, which is more than are inspected." and nothing from
the caller, and `value` is the default. A list of exactly the bound's worth of entries that then ends is fully
inspected and treated as any other.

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
its described part is at most 4,000 characters (plus the fixed omission notice), however many or however
long the errors are.

#### IsSafePath(string? path, IReadOnlySet&lt;string&gt; names) (private)

**Algorithm:** A path is safe when it is non-empty, at most 200 characters, starts with `$`, and every
following segment is a name in `names` optionally followed by runs of numeric array indexes. Anything else
is not shown.

### Error Handling

| Condition | Handling |
| --- | --- |
| Reply longer than the limit | `InvalidReply` error; no exception |
| Empty reply, syntax error, trailing content, comment, duplicate, fence | `InvalidReply` error, located where known |
| Unpaired surrogate in the reply (not encodable as UTF-8) | `InvalidReply` error at `$`, no location |
| Unknown member, missing member, wrong type, null in a non-nullable member | `InvalidReply` error, one per reply |
| Null root | `InvalidReply` error at `$` |
| Caller's rule reports a problem | `BusinessRule` error, up to 20 |
| Failure inside the caller's business rule | Propagates to the caller |

A deserialization exception's own message is discarded, and this unit adds no handling around the
business rule. Validation never throws for a bad reply; every problem is an error in the returned list.

### Dependencies

- **StructuredOutput** — supplies `StructuredOutputError` and `StructuredOutputErrorKind`; see
  *StructuredOutput Unit Design*.
- **StructuredOutputContract** — supplies the strict deserialization metadata and the safe property names;
  see *StructuredOutputContract Unit Design*.
- **System.Text.Json** (part of the .NET runtime, not an OTS item) — is the authoritative deserializer.

### Callers

- **ProviderCompletion** — validates each reply of a structured call and composes each correction; see
  *ProviderCompletion Unit Design*.
