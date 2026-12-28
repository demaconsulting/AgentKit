## ProviderCompletion

![AgentKit Core Structure](AgentKitCoreView.svg)

The `ProviderCompletion` unit makes single, tool-free model calls over any `IProviderSessionFactory`. It
holds the `CompletionResult` record and the `ProviderCompletionExtensions` static class, whose
`CompleteAsync` extension methods exist in an untyped form, which returns the model's text, and a typed form,
which reads the reply as a validated object and corrects an invalid reply in the same session.

### Purpose

**Built for untrusted input.** A completion creates a session whose seed has an empty tool list and no
history, sends the input once as the user message, and disposes the session. The model has nothing to call,
so text it was handed, however hostile, can steer only the words it writes back. The instructions are the
application's own and become the system message; the input is never concatenated into them. The empty tool
list is what this unit guarantees. Whether an adapter then exposes no tools to its provider is that adapter's
own documented guarantee, and this unit makes no claim for it.

**Honest about what an adapter can do.** An option is honored or refused before anything is sent, never
silently ignored. The unit checks the options against the capabilities the session declares, in addition to
whatever the session checks itself, because a session written without that check would otherwise drop the
option and the result would be recorded as a call that ran with it. The result carries the metadata of the
call for audit; see *ProviderCallMetadata Unit Design*.

**A bounded correction, with no untrusted text in it.** When the typed form finds the reply invalid it asks
for a correction in the same session, a limited number of times. The correction message is built from fixed
templates and schema names, never from the input or the reply, so nothing an attacker planted in the input
can travel round the loop. The one exception is a message from the caller's own business rule, which is the
caller's responsibility.

**Schema and validation live elsewhere.** How the schema is derived from a type, and how a reply is checked
against it, belong to the structured-output units; see *StructuredOutput Unit Design*, *StructuredOutputSchema
Unit Design* and *StructuredOutputValidation Unit Design*. This unit orchestrates them.

**The API is 0.x.** It may change in a later 0.x release; nothing here is a stable 1.0 contract.

### Data Model

`CompletionResult` — a sealed record returned by the untyped form:

- **`Text`** (`string`) — The model's reply.
- **`Metadata`** (`ProviderCallMetadata`) — What the call did.

The typed form returns `CompletionResult<T>`, defined with the structured-output units: the validated value,
the reply text, the final call's metadata and every attempt.

The class holds no state. `CreateToolFreeSessionAsync` is internal, so the two forms share one way of
creating the session.

### Key Methods

#### CompleteAsync(factory, instructions, input, options, cancellationToken)

**Purpose:** Send one input to a tool-free session and return the reply with its metadata.

**Algorithm:**

1. Reject a null factory, instructions or input. Take the options, or the default instance when none, and
   validate them; an out-of-range option is refused here, before a session exists.
2. Create a session from a seed carrying the instructions, an empty tool list and no history. Blank
   instructions are seeded as null, so an adapter adds no empty system message.
3. In a scope that always disposes the session: check the options against the session's capabilities and
   refuse any option it does not honor; send the input with the options, passing the cancellation token; return
   the turn's text and metadata.

**Preconditions:** `factory`, `instructions` and `input` are not null. The instructions are the application's,
never untrusted text.

**Postconditions:** The session has been disposed. On a refusal nothing was sent.

#### CompleteAsync&lt;T&gt;(factory, instructions, input, structured, options, cancellationToken)

**Purpose:** Send one input to a tool-free session and read the reply as a validated `T`.

**Algorithm:**

1. Reject a null factory, instructions or input. Use default structured-output options when none are given.
   Validate the call options, and refuse with `ArgumentException` naming `options` when they already set a
   response format: the typed call owns it.
2. Derive the schema from `T` with the caller's serializer options. A type outside the supported subset is
   refused here, before a session exists.
3. Compose the instructions: the application's text, trimmed, then a block that asks for one JSON value
   conforming to the schema, with the schema text. When the application's text is blank the block stands
   alone. The input is not part of this text.
4. Create the tool-free session from the composed instructions, as above.
5. In a scope that always disposes the session, choose the mode from the session's capabilities. `Native` is
   chosen when the session honors `JsonSchemaResponse` and the preference is not `Prompt`; otherwise `Prompt`.
   A preference of `Native` against a session that does not honor it is refused with
   `ProviderOptionNotSupportedException` naming `JsonSchemaResponse`. The session already exists at this
   point, because its capabilities are read from it, so it is disposed and nothing has been sent.
6. For `Native`, set the response format to a schema format with the derived schema, name and description. Check
   the resulting options against the session's capabilities and refuse any not honored.
7. Loop over attempts. Before each, observe cancellation. Send the current message with the options; stamp the
   turn's metadata with the mode; validate the reply against the schema, the serializer options and the caller's
   business rule; record an attempt holding the index, the reply text, the metadata and the errors. When there
   are no errors, return the value with the reply text, the metadata and every attempt. When the number of
   corrections made has reached the configured maximum, throw `StructuredOutputException` carrying every
   attempt. Otherwise the next message is the fixed correction text built from the errors, and the loop repeats.

**Preconditions:** As above; the type is within the supported subset.

**Postconditions:** The session has been disposed. Every attempt is recorded with the metadata of its own
call, including the mode. The maximum number of corrections is 2 by default and is range-checked from 0 to 10
by the structured-output options, so a value of 0 means the first reply must be valid.

#### ChooseMode(capabilities, preference)

Private helper that returns `Native` or `Prompt` as in step 5 and throws when `Native` is required and not
honored.

### Error Handling

| Condition | Handling |
| --- | --- |
| Null factory, instructions or input | `ArgumentNullException`, before a session is created |
| An option out of range | `ArgumentOutOfRangeException`, before a session is created |
| A typed call whose options set a response format | `ArgumentException` naming `options`, before a session |
| A type outside the supported schema subset | `NotSupportedException`, before a session is created |
| An option, or required native enforcement, not honored | `ProviderOptionNotSupportedException`; nothing sent |
| No attempt produced a valid reply | `StructuredOutputException` carrying every attempt; counts only |
| Cancellation | `OperationCanceledException`, also between attempts |
| Failure inside the session or the provider | Propagates unchanged |

The session is disposed in every case where one was created.

### Dependencies

- **ProviderSession** — supplies `IProviderSessionFactory`, `IProviderSession`, `ProviderSessionSeed` and
  `ProviderTurn`; see *ProviderSession Unit Design*.
- **ProviderCallOptions** — supplies the options, the capabilities check and the schema response format; see
  *ProviderCallOptions Unit Design*.
- **ProviderCallMetadata** — supplies the metadata each result carries and the `StructuredOutputMode` stamped
  on each attempt; see *ProviderCallMetadata Unit Design*.
- **StructuredOutput**, **StructuredOutputSchema** and **StructuredOutputValidation** — supply the options,
  attempt and result types, the schema derivation, and the reply validation and correction text; see their
  unit designs.

### Callers

- **Applications** — call the extension methods on the factory their provider adapter supplies, for example to
  summarize or classify untrusted text.
- **The system tests** — exercise the tool-free path end to end with a recording provider.
