## ToolResult

![AgentKit Core Structure](AgentKitCoreView.svg)

The `ToolResult` class constructs the results a guarded tool returns to the model, and defines
the `DenialReason` enumeration naming why a tool refused an operation.

### Purpose

`ToolResult` exists so that every tool in every pack returns one of a small, known set of shapes,
rather than each tool inventing its own. A model consuming a tool's output has no way to ask what
shape it is in, so the shapes have to be fixed by the library.

**Every constructor returns `object`, and that is a consequence rather than a shortcut.** A tool
returns a union — a refusal, or text, or content, or structured data — and `object` is the only
type that expresses it. No strongly-typed signature captures that union: a bespoke result type
would be a plain object and would be serialized just the same. That union is also precisely the
declared return type the underlying function factory would serialize into JSON, which is why a
tool built from these results must be built through `GuardedToolFactory`; see *GuardedToolFactory
Unit Design* for why that matters and what goes wrong when it is bypassed.

**A refusal is a return value, not an exception.** An exception raised while a model is calling a
tool ends the agent's turn and strands it with no way forward. A returned refusal lets the model
read the reason and choose a permitted alternative. Only programming errors — a missing text, an
invalid media type, an undefined reason — are exceptions. This is the same dividing line
*PathPolicy Unit Design* draws.

The class is static and stateless and is therefore safe for concurrent use.

### Data Model

`ToolResult` holds no state. Its only data are the fixed fragments from which a refusal is
composed:

| Member | Type | Description |
| ------------------ | ---------------- | ----------------------------------------------------------------- |
| `DenialPrefix` | `const string` | The fixed word introducing a refusal. |
| `RedirectPrefix` | `const string` | The fixed opening of the classification sentence. |
| `RedirectSuffix` | `const string` | The fixed close of the classification sentence. |

`DenialReason` names the situations a tool may refuse for:

| Member | Value | The situation it names |
| ----------------------------- | ------- | ------------------------------------------------------------- |
| `PathNotPermitted` | 1 | The requested path lies outside the permitted location. |
| `ResourceTooLarge` | 2 | The resource exceeds a ceiling the host configured. |
| `UnsupportedMediaType` | 3 | The media type is not one this tool can handle. |
| `TargetNotFound` | 4 | The requested target does not exist. |
| `HostCapabilityUnavailable` | 5 | The host does not provide the required capability. |
| `InvalidRequest` | 6 | The request is malformed or self-contradictory. |

**There is deliberately no zero member.** `default(DenialReason)` is therefore not a valid reason
and `Denied` rejects it. A refusal with an unspecified reason is a bug, and the absence of a zero
member makes that bug unrepresentable rather than merely discouraged. Adding a member later is
source-compatible; removing one is not.

### Key Methods

#### Text(string text)

Returns the supplied string itself.

**Preconditions:** `text` is non-null. An empty string is permitted — an empty file is a
legitimate read result, and reporting it as a refusal would be a lie.

**Postconditions:** the returned value is the identical string. Text is not wrapped in a content
object, because a plain string is what every runtime already knows how to present to a model.

**Throws:** `ArgumentNullException` when `text` is null.

#### Structured(object value)

Returns the supplied value itself.

**Preconditions:** `value` is non-null.

**Postconditions:** the returned value is the identical object. It is deliberately **not**
serialized here — `GuardedToolFactory` serializes it on the way to the runtime, exactly as the
underlying function factory would have done — so a tool author can assert on the value their tool
produced rather than on its JSON form.

This member exists so that every kind of response a tool can give has one uniform expression.
Without it a tool returning a record or a collection returns it bare, and a reader cannot tell a
deliberate structured result from a value somebody forgot to wrap. It is also the one result kind
the guard does not preserve verbatim, and that is deliberate: a raw object reaching a provider is
unreadable to it.

A null value is refused because a tool with nothing to say returns text or a refusal; a model
shown "null" learns nothing it can act on.

**Throws:** `ArgumentNullException` when `value` is null.

#### Binary(ReadOnlyMemory&lt;byte&gt; data, string mediaType, string? caption)

Returns binary content carrying its media type, preceded by a caption when one is given.

**Preconditions:** `mediaType` is non-null and non-empty.

**Postconditions:** with no caption, a single `DataContent`. With a caption, a
`List<AIContent>` of exactly two parts — a `TextContent` holding the caption at index 0, and the
`DataContent` at index 1. **The order is the contract**: the model reads the parts in sequence
and must be told what the attachment is before it reaches it.

**Throws:** `ArgumentNullException` / `ArgumentException` when `mediaType` is missing or empty.

#### Image(ReadOnlyMemory&lt;byte&gt; data, string mediaType, string? caption)

Delegates to `Binary` once the media type has been confirmed to denote an image, by an
ordinal case-insensitive `image/` prefix test.

The extra check is not ceremony. A caption attached to bytes that are not an image would tell the
model it is looking at a picture when it is not, and the model has no way to discover otherwise;
the mistake is therefore refused at construction rather than being handed to a provider.

**Throws:** `ArgumentException` when the media type does not denote an image, in addition to the
conditions `Binary` reports.

#### Denied(DenialReason reason, string message, string? redirectToolName)

Returns the refusal text a model receives.

**Preconditions:** `reason` is a defined `DenialReason` member; `message` is non-null and
non-empty; `redirectToolName`, when supplied, is a valid tool name.

**Composition**, exactly:

- without a redirect: `Denied ({reason}): {message}`
- with a redirect: `Denied ({reason}): {message} Use the '{redirectToolName}' tool instead.`

The redirect is validated through `ToolName.Validate`, so a refusal cannot direct the model at a
name no tool could legally carry.

`redirectToolName` is not a general recovery hint. The library's rule is that **a denial states a
fact and never prescribes a remedy** — a denial that suggested another tool was measured pushing a
model into a destructive workaround the user had explicitly forbidden. The redirect survives that
rule in exactly two places, and only because in both the naming *is* the fact being stated rather
than a route around what was withheld: binary content is offered to `image_read`, and an `.svg`,
which genuinely is text, is offered to `text_file_read`. Every other refusal — including every
policy refusal — passes `null`.

**Throws:** `ArgumentOutOfRangeException` for an undefined reason; `ArgumentNullException` /
`ArgumentException` for a missing or empty message; `ArgumentException` for an invalid redirect
name.

#### Oversized(string text, string denialMessage)

Returns an internal `OversizedResult` marker carrying the complete output and the refusal message
to use when nothing retains it.

**Why it exists:** a tool whose output exceeds `ToolLimits.MaxResultCharacters` cannot know whether
the application composed retention of large outputs. Returning the marker states the fact once and
lets the composition decide: without retention the guarded wrapper replaces it with exactly
`Denied(ResourceTooLarge, denialMessage)` — the text the tool returned before the marker existed —
and with retention the output is retained and previewed; see *ToolOutputSpill Unit Design*.

**Preconditions:** `text` is non-null; `denialMessage` is non-null and non-empty.

**Postconditions:** the returned value is not a `string`; it is resolved by the `GuardedFunction`
wrapper before any runtime sees it, so a tool built any other way must not return it. The marker
exposes `Text`, `DenialMessage` and `ToDenial()`, which composes the refusal through `Denied`.

**Throws:** `ArgumentNullException` for a missing text or message; `ArgumentException` for an
empty message.

### Error Handling

| Condition | Handling |
| --- | --- |
| Null `text` | `ArgumentNullException` propagates |
| Null structured `value` | `ArgumentNullException` propagates |
| Null or empty `mediaType` | `ArgumentNullException` / `ArgumentException` |
| `mediaType` not denoting an image | `ArgumentException` propagates |
| Undefined `DenialReason` | `ArgumentOutOfRangeException` propagates |
| Null or empty refusal `message` | `ArgumentNullException` / `ArgumentException` |
| Invalid `redirectToolName` | `ArgumentException` propagates |
| Null `Oversized` text, or null or empty refusal message | `ArgumentNullException` / `ArgumentException` |
| A refused operation | Not an error; a refusal is returned |

The dividing line is the same one `PathPolicy` draws: **programming errors propagate; runtime
policy outcomes are returned.**

### Design Constraints

**A refusal adds no host detail of its own.** The composed text consists of a fixed prefix, the
name of the `DenialReason` member, the caller's `message`, and — when a redirect is given — a
fixed sentence naming it. Nothing about the host is added here. The refusal text is handed to a
model and the resulting transcript leaves the process, so the only route by which host layout can
reach it is the caller's `message`. What a caller places there is the caller's decision:
`PathPolicy` supplies a permission map in its denial — echoing the request, the interpretation of
a relative path, and the permitted locations, both stated relative to the working directory so no
host absolute path is added — while a pack composing its own refusal remains free to disclose
nothing. `ToolResult` adds nothing of its own either way.

A defensive check rejecting directory separators in `message` was considered and **rejected**:
legitimate messages contain `/` — for example, "unsupported media type image/svg+xml" — so the
check would refuse correct refusals while still not preventing a determined caller from
interpolating a path.

**Refusals are returned, never thrown.** See *Purpose*. A future change that converts a refusal
into an exception would strand every agent that encounters it.

**Every constructor returns `object`.** This must not be "tightened" into strongly-typed
overloads to make the guarded factory look unnecessary; see *GuardedToolFactory Unit Design*.

### Dependencies

- **ToolName** — validates a redirect tool name; see *ToolName Unit Design*.
- **Microsoft.Extensions.AI.Abstractions** — supplies `AIContent`, `TextContent` and
  `DataContent`, the content types a provider recognizes.

### Callers

`ToolResult` is a public API entry point: a tool author calls it to build the value a tool
returns. Within this system `ToolOutputSpill`, `ToolOutputStore`, `ToolOutputReadTool` and
`ToolOutputSearchTool` compose their refusals through `Denied`, and the `GuardedFunction` wrapper
resolves the `Oversized` marker.
