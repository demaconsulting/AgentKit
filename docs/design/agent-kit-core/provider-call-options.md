## ProviderCallOptions

![AgentKit Core Structure](AgentKitCoreView.svg)

The `ProviderCallOptions` unit holds the per-call options a caller may ask of a provider adapter and the
single preparation that honors or refuses each option, and each value, before anything is sent. It comprises
the `ProviderCallOption` enumeration, the `ProviderCallOptions` record, `ProviderCapabilities`,
`ProviderOptionLimits` and `ProviderOptionNotSupportedException`.

### Purpose

**An option is honored or refused, never ignored.** A caller that asks for a seed, a token ceiling or a
reply shape and is not told it was dropped would be auditing a call that did not happen the way it was
recorded. An adapter therefore declares the options it honors, and a call asking for any other is refused
with `ProviderOptionNotSupportedException` before anything is sent, so the call can be retried without the
option, or against an adapter that honors it, with no effect to undo.

**A value is honored or refused, never narrowed.** Some providers honor an option only within a range that is a
fact about the provider: an Ollama request carries its seed as a 32-bit integer. An adapter declares those
ranges as `ProviderOptionLimits` beside the options, so they are checked by the same preparation, even before a
session exists, and a value outside one is refused with `ArgumentOutOfRangeException` rather than clamped to
fit, which would run a different call from the one recorded.

**One boundary prepares every call.** `ProviderCapabilities.Prepare` validates values, validates the response
format, refuses undeclared options and applies the limits, and returns a normalized snapshot. Because a
record's `with` expression bypasses a property's own checks, the options are checked on every call here rather
than at construction.

**A declaration, never an inference.** A profile is declared by the host or a provider-specific helper for the
configured backend and model. Nothing is inferred from a provider's name or a client's type, and a
composition nothing is declared for honors no option.

**Free text is not an option.** Free text is what every provider produces by default. Asking for it needs no
capability, and the default instance needs nothing from any adapter.

**The API is 0.x.** The members of `ProviderCallOption` and `ProviderCallOptions` may grow or change in a
later 0.x release. Nothing here is a stable 1.0 contract.

### Data Model

`ProviderCallOption` — an enumeration naming one thing a caller can ask of a single call: `MaxOutputTokens`,
`Temperature`, `Seed`, `JsonResponse`, `JsonSchemaResponse` and `MaxToolTurns`.

`ProviderCallOptions` — an immutable sealed record; every member is optional:

- **`MaxOutputTokens`** (`int?`) — Ceiling on generated tokens.
- **`Temperature`** (`float?`) — Sampling temperature.
- **`Seed`** (`long?`) — Sampling seed.
- **`ResponseFormat`** (`ChatResponseFormat`) — The reply shape, the Microsoft.Extensions.AI response format:
  `ChatResponseFormat.Text` by default, `ChatResponseFormat.Json`, or a JSON schema from
  `ChatResponseFormat.ForJsonSchema`.
- **`MaxToolTurns`** (`int?`) — Ceiling on tool-calling rounds.
- **`Default`** — The shared instance that asks for nothing.

`ProviderCapabilities` — an immutable sealed class holding **`Provider`** (`string`, for messages and audit
records), **`Supported`** (`IReadOnlySet<ProviderCallOption>`, a frozen copy of what was declared) and
**`Limits`** (`ProviderOptionLimits`, with no narrowing limit unless declared).

`ProviderOptionLimits` — an immutable sealed record of the value limits of the options an adapter honors, all
inclusive:

- **`MinSeed`** (`long`) — Lowest seed accepted; `long.MinValue` by default.
- **`MaxSeed`** (`long`) — Highest seed accepted; `long.MaxValue` by default.
- **`MaxOutputTokens`** (`int?`) — Highest output-token ceiling accepted; null for none known.
- **`MaxTemperature`** (`float?`) — Highest temperature accepted; null for none known.

`ProviderOptionNotSupportedException` — a sealed `NotSupportedException` carrying **`Provider`** and
**`Options`** (a read-only copy of the options refused).

### Key Methods

#### ProviderCapabilities(string provider, IEnumerable&lt;ProviderCallOption&gt; supported, ProviderOptionLimits? limits)

**Purpose:** Declare the options one adapter honors, and the value limits it honors them within.

**Algorithm:** Reject a blank provider name and a null option set. Take the limits, or a default
`ProviderOptionLimits` when none; reject, with `ArgumentOutOfRangeException` naming `limits`, a minimum seed
above the maximum seed, a non-positive output-token limit, and a temperature limit that is negative or not
finite. Store the name, a frozen set of the options and the limits. `ProviderCapabilities.None(provider)`
declares an empty set.

#### ProviderCapabilities.Supports

**Purpose:** Report whether one option is declared.

**Algorithm:** Whether the option is in the frozen set.

#### ProviderCapabilities.Prepare(ProviderCallOptions options)

**Purpose:** Validate a call's options against the declaration and return the normalized snapshot to send.

**Algorithm:** The steps run in this order, with no I/O and no session:

1. Reject null options with `ArgumentNullException`.
2. Validate each value, throwing `ArgumentOutOfRangeException` whose parameter name is the option: a
   non-positive token ceiling, a negative or non-finite temperature, fewer than one tool turn. A temperature of
   zero and a seed of zero are valid.
3. Validate the response format and clone it. A null format is refused. Only `ChatResponseFormatText` and
   `ChatResponseFormatJson` are accepted; a format of any other type is refused. A text format
   is returned as it is and needs no capability. A plain-JSON format needs `JsonResponse`. A JSON-schema format
   needs `JsonSchemaResponse`; its name defaults to `response` when it carries none, and must be 1 to 64
   characters from `[A-Za-z0-9_-]` (an explicit invalid or blank name is refused, not replaced), and its schema
   must be a JSON object; the schema is cloned, so the document it was built from may be disposed afterwards.
   Violations throw `ArgumentOutOfRangeException` naming `ResponseFormat`.
4. Collect the options the call asks for, in declaration order, and throw
   `ProviderOptionNotSupportedException` for the provider and every one the set lacks.
5. Check the declared options against `Limits`: a seed outside `MinSeed` to `MaxSeed`, an output-token ceiling
   above `MaxOutputTokens`, or a temperature above `MaxTemperature` throws `ArgumentOutOfRangeException`
   naming the option, carrying the offending value, and stating the provider and the bound; for a seed it
   also says the seed is refused, never narrowed.
6. Return the options with the cloned response format.

**Postconditions:** On a throw, nothing has been sent; the call asked for something this adapter does not do,
or for a value it cannot honor. The value is never changed. On success the returned options are an
independent snapshot.

#### ProviderOptionNotSupportedException(string provider, IReadOnlyList&lt;ProviderCallOption&gt; options)

**Purpose:** Carry the refusal to the caller.

**Algorithm:** Reject a blank provider, a null list and an empty list. Compose the message from the provider
name and the option names only: "The provider '{provider}' does not support the requested option(s):
{names}. Nothing was sent; remove the option(s) or use a provider that supports them." No option's value
appears in the message.

### Error Handling

| Condition | Handling |
| --- | --- |
| A value out of range, or an invalid response format | `ArgumentOutOfRangeException` from `Prepare` |
| A blank provider name, or a null option set or list | `ArgumentException` or `ArgumentNullException` |
| Limits that contradict themselves or are not positive | `ArgumentOutOfRangeException` |
| An empty option list given to the exception | `ArgumentException` from the constructor |
| An option the adapter does not honor | `ProviderOptionNotSupportedException` |
| A seed, token ceiling or temperature beyond a limit | `ArgumentOutOfRangeException`; never narrowed |

### Dependencies

This unit depends on no other software unit. It uses `ChatResponseFormat` from
Microsoft.Extensions.AI.Abstractions, `System.Text.Json` (`JsonElement`) and the .NET base class library.

### Callers

- **ProviderSession** — `IProviderSession.Capabilities` and `IProviderSessionFactory.Capabilities` return a
  `ProviderCapabilities`, and a session prepares each call through it; see *ProviderSession Unit Design*.
- **ProviderCallMetadata** — records the options a call requested and the options the adapter sent; see
  *ProviderCallMetadata Unit Design*.
- **ProviderCompletion** — prepares the options against the factory's capabilities before any session is
  created and against the session's after, and sets the schema response format for a structured call; see
  *ProviderCompletion Unit Design*.
- **Provider adapters** — declare their capabilities and limits, and prepare each call before sending.
