## ProviderCallOptions

![AgentKit Core Structure](AgentKitCoreView.svg)

The `ProviderCallOptions` unit holds the per-call options a caller may ask of a provider adapter and the
mechanism that honors or refuses each one, and each value, before anything is sent. It comprises the
`ProviderCallOption` enumeration, `ProviderResponseFormat` with its `ProviderResponseFormatKind`, the
`ProviderCallOptions` record, `ProviderCapabilities`, `ProviderOptionLimits` and
`ProviderOptionNotSupportedException`.

### Purpose

**An option is honored or refused, never ignored.** A caller that asks for a seed, a token ceiling or a
reply shape and is not told it was dropped would be auditing a call that did not happen the way it was
recorded. An adapter therefore declares the options it honors, and a call asking for any other is refused
with `ProviderOptionNotSupportedException` before anything is sent, so the call can be retried without the
option, or against an adapter that honors it, with no effect to undo.

**A value is honored or refused, never narrowed.** Some providers honor an option only within a range that is a
fact about the provider: an Ollama request carries its seed as a 32-bit integer, and the Copilot runtime
accepts no AI-credit ceiling below a minimum. An adapter declares those ranges as `ProviderOptionLimits` beside
the options, so they are checked by the same preflight, even before a session exists, and a value outside one
is refused with `ArgumentOutOfRangeException` rather than clamped to fit, which would run a different call
from the one recorded.

**Free text is not an option.** Free text is what every provider produces by default. Asking for it needs no
capability, so `ProviderCallOptions.Requested` never lists it, and the default instance needs nothing from
any adapter.

**The set of reply shapes is closed.** `ProviderResponseFormat` has a private constructor and exactly three
forms, so an adapter can handle every one of them: free text, plain JSON, and JSON constrained to a schema.

**The API is 0.x.** The members of `ProviderCallOption` and `ProviderCallOptions` may grow or change in a
later 0.x release. Nothing here is a stable 1.0 contract.

### Data Model

`ProviderCallOption` — an enumeration naming one thing a caller can ask of a single call: `MaxOutputTokens`,
`Temperature`, `Seed`, `JsonResponse`, `JsonSchemaResponse`, `MaxToolTurns` and `MaxAiCredits`.

`ProviderResponseFormatKind` — `Text`, `Json` or `JsonSchema`.

`ProviderResponseFormat` — an abstract record with a private-protected constructor:

- **`Kind`** (`ProviderResponseFormatKind`) — Which reply shape is asked for.
- **`Text`** and **`Json`** — The shared free-text and plain-JSON instances, which carry no data.
- **`JsonSchema(name, schema, description, strict)`** — Creates a `JsonSchemaFormat`.
- **`JsonSchemaFormat`** — A sealed nested record carrying `Name`, `Schema` (a cloned `JsonElement`),
  `Description` (`string?`) and `Strict` (`bool`, true by default).

`ProviderCallOptions` — an immutable sealed record; every member is optional:

- **`MaxOutputTokens`** (`int?`) — Ceiling on generated tokens.
- **`Temperature`** (`float?`) — Sampling temperature.
- **`Seed`** (`long?`) — Sampling seed.
- **`ResponseFormat`** (`ProviderResponseFormat`) — Reply shape; free text by default.
- **`MaxToolTurns`** (`int?`) — Ceiling on tool-calling rounds.
- **`MaxAiCredits`** (`double?`) — Ceiling on AI credits. Honored only by a provider whose request carries a ceiling.
  A provider whose ceiling belongs to the session rather than the request (Copilot) does not declare it, so it is
  refused before any session is created; that provider takes the ceiling once at session creation and reports it in
  the effective options of every call.
- **`Default`** — The shared instance that asks for nothing.
- **`Requested`** (`IReadOnlyList<ProviderCallOption>`) — The options this instance sets.

`ProviderCapabilities` — an immutable sealed class holding **`Provider`** (`string`, for messages and audit
records), **`Supported`** (`IReadOnlySet<ProviderCallOption>`, a frozen copy of what was declared) and
**`Limits`** (`ProviderOptionLimits`, `ProviderOptionLimits.None` unless declared).

`ProviderOptionLimits` — an immutable sealed record of the value limits of the options an adapter honors:

- **`MinSeed`** (`long`) — Lowest seed accepted; `long.MinValue` by default.
- **`MaxSeed`** (`long`) — Highest seed accepted; `long.MaxValue` by default.
- **`MinAiCredits`** (`double`) — Lowest AI-credit ceiling accepted; 0 by default.
- **`None`** — The shared instance that limits nothing beyond each option's own range.

`ProviderOptionNotSupportedException` — a sealed `NotSupportedException` carrying **`Provider`** and
**`Options`** (a read-only copy of the options refused).

### Key Methods

#### ProviderCallOptions.Requested

**Purpose:** List what the instance asks for, so it can be compared with what an adapter honors.

**Algorithm:** Build a new list in declaration order: the maximum output tokens, the temperature and the seed
when set; then `JsonResponse` for a plain-JSON format or `JsonSchemaResponse` for a schema format; then the
maximum tool turns and the maximum AI credits when set. A free-text format adds nothing. A zero temperature
or seed counts as set.

**Postconditions:** A fresh list, in order; empty for the default instance.

#### ProviderCallOptions.Validate()

**Purpose:** Refuse a value no provider could honor.

**Algorithm:** Throw `ArgumentOutOfRangeException` naming the option when the response format is null, the
output token ceiling is not positive, the temperature is negative or not finite, the tool-turn ceiling is
below one, the AI-credit ceiling is not positive or not finite, or when a JSON-schema response
format has a blank name, a name outside `[A-Za-z0-9_-]` or longer than 64 characters, or a schema that is not a
JSON object. The format is public, so it can be built
without `JsonSchema` (its constructor, or a `with` expression), and the factory method's checks are
repeated here so such a format is refused before any session is created. A zero temperature and a zero seed
are valid.

**Preconditions:** None. Because a record's `with` expression bypasses a property's own checks, an adapter
and the completion API call this on every call rather than relying on construction.

**Postconditions:** Every option that is set is within the range it is defined for.

#### ProviderResponseFormat.JsonSchema(string name, JsonElement schema, string? description, bool strict)

**Purpose:** Build the schema reply shape.

**Algorithm:** Reject a blank name and a name that is longer than 64 characters or has a character outside
`[A-Za-z0-9_-]` (the alphabet and length `StructuredOutputSchema` sanitizes to), reject a schema that is not a JSON
object, and return a
`JsonSchemaFormat` holding a clone of the schema so it does not depend on the caller's document.

**Postconditions:** A format whose `Kind` is `JsonSchema`.

#### ProviderCapabilities(string provider, IEnumerable&lt;ProviderCallOption&gt; supported, ProviderOptionLimits? limits)

**Purpose:** Declare the options one adapter honors, and the value limits it honors them within.

**Algorithm:** Reject a blank provider name and a null option set. Take the limits, or `ProviderOptionLimits.None`
when none; reject, with `ArgumentOutOfRangeException` naming `limits`, a minimum seed above the maximum seed
and a minimum AI-credit ceiling that is negative or not finite. Store the name, a frozen set of the options and
the limits. `ProviderCapabilities.None(provider)` declares an empty set.

#### ProviderCapabilities.Supports, Unsupported and ThrowIfUnsupported

**Purpose:** Check a call's options against the declaration.

**Algorithm:** `Supports` reports whether one option is in the set. `Unsupported(options)` returns the
options from `options.Requested` that are not in the set, in declaration order; it rejects null options.
`ThrowIfUnsupported(options)` works in two stages, in this order:

1. Undeclared options are refused first, with `ProviderOptionNotSupportedException` for the provider and
   those options.
2. The declared ones are then checked against `Limits`: a seed outside `MinSeed` to `MaxSeed`, or an AI-credit
   ceiling below `MinAiCredits`, throws `ArgumentOutOfRangeException` naming `options`, carrying the offending
   value as the actual value, and stating the provider, the bounds and that nothing was sent; for a seed it
   also says the seed is refused, never narrowed.

**Postconditions:** On a throw, nothing has been sent; the call asked for something this adapter does not do,
or for a value it cannot honor. The value is never changed.

#### ProviderOptionNotSupportedException(string provider, IReadOnlyList&lt;ProviderCallOption&gt; options)

**Purpose:** Carry the refusal to the caller.

**Algorithm:** Reject a blank provider, a null list and an empty list. Compose the message from the provider
name and the option names only: "The provider '{provider}' does not support the requested option(s):
{names}. Nothing was sent; remove the option(s) or use a provider that supports them." No option's value
appears in the message.

### Error Handling

| Condition | Handling |
| --- | --- |
| A numeric option out of range, or a null or bad response format | `ArgumentOutOfRangeException` from `Validate` |
| A blank or invalid schema name, or a schema that is not a JSON object | `ArgumentException` from `JsonSchema` |
| A blank provider name, or a null option set or list | `ArgumentException` or `ArgumentNullException` |
| Limits with a minimum seed above the maximum, or a bad credit minimum | `ArgumentOutOfRangeException` |
| An empty option list given to the exception | `ArgumentException` from the constructor |
| A call asking for an option the adapter does not honor | `ProviderOptionNotSupportedException` |
| A seed or credit ceiling outside the declared limits | `ArgumentOutOfRangeException`; value never narrowed |

### Dependencies

This unit depends on no other software unit. It uses only `System.Text.Json` (`JsonElement`) and the .NET base
class library.

### Callers

- **ProviderSession** — `IProviderSession.Capabilities` and `IProviderSessionFactory.Capabilities` return a
  `ProviderCapabilities`, and the default `SendAsync` with options refuses any option it is given; see
  *ProviderSession Unit Design*.
- **ProviderCallMetadata** — records the options a call actually ran with; see *ProviderCallMetadata Unit
  Design*.
- **ProviderCompletion** — validates the options, checks them, and their limits, against the factory's
  capabilities before any session is created and against the session's after, and sets the schema response
  format for a structured call; see *ProviderCompletion Unit Design*.
- **Provider adapters** — declare their capabilities and limits and call `ThrowIfUnsupported` before sending.
