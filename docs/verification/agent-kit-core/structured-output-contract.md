## StructuredOutputSchema Unit Verification Design

This document describes the unit-level verification strategy for the `StructuredOutputSchema` record.

### Verification Approach

`StructuredOutputSchema` is verified through unit tests that derive a schema from small test types
declared in the test class and inspect the resulting JSON directly. A `Review` type exercises each
supported shape at once — a required string with a description attribute, an integer, a nullable
string, an enumeration, a list and a nested object — and a type of defaulted properties shows that
optionality in C# does not make a property optional in the schema. Each unsupported construct has
its own small type (a self-referencing node, a dictionary, an untyped `object`, a raw
`JsonElement`, a polymorphic base and a property of a polymorphic type), so a refusal is tied to the
construct that caused it. The strict serializer options are built from deliberately lenient options and
the copy and the original are both asserted.

**What remains outside automated scope.** Whether a given provider accepts the schema is not verified
here; what is checked is that the schema stays inside the subset, and the refusals happen before
anything is sent. The use of the schema in a completion is verified under *ProviderCompletion Unit
Verification Design*.

Unit tests reside in `StructuredOutputSchemaTests.cs` within the `DemaConsulting.AgentKit.Core.Tests`
project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **Dependencies**: No external services, file system access or network access required
- **Mocking**: None; the unit is pure
- **Isolation**: Each test derives its own schema; no state is shared

### Acceptance Criteria

A unit test run passes when all six scenarios below pass without error or exception beyond those
explicitly asserted. An object left open, a property missing from `required`, a nullable value not
expressed as a union with null, an enumeration not listing its names, a description not carried, or any
of the dialect, identifier, format, pattern or default keywords left in the schema; an unsupported
construct or a non-object root that is accepted, or refused without naming the type and that nothing was
sent; a schema name outside letters, digits, underscore and hyphen or longer than 64 characters; or
strict options that change the original, keep a lenient setting, or drop the caller's naming policy
each constitute a failure.

### Test Scenarios

#### AgentKitCore-StructuredOutputSchema-StrictShape: A Strict Schema Is Derived

**Test**: `StructuredOutputSchema_Create_DerivesAStrictSchema`

Normal operation. The root is a closed object whose `required` lists all six properties in declaration
order, with no `$schema`; the root description is carried; the title carries its description; an
integer is an integer; a nullable string is the union of string and null; an enumeration is a string
listing its names; a list declares its string items; and a nested object is closed and fully required.

#### AgentKitCore-StructuredOutputSchema-EveryPropertyRequired: An Optional C# Property Is Still Required

**Test**: `StructuredOutputSchema_Create_OptionalCSharpProperty_IsStillRequired`

Boundary condition. A type whose two properties have defaults lists both as required.

#### AgentKitCore-StructuredOutputSchema-RefusesUnsupportedConstructs: Each Unsupported Construct Is Refused

**Test**: `StructuredOutputSchema_Create_UnsupportedConstruct_IsRefused`

Error paths, one per construct: a recursive type, a dictionary, an untyped object, a raw JSON element, a
polymorphic property and a union each throw `NotSupportedException` whose message names the type, names
the construct and states that nothing was sent.

#### AgentKitCore-StructuredOutputSchema-RequiresObjectRoot: A Non-Object Root Is Refused

**Test**: `StructuredOutputSchema_Create_NonObjectRoot_IsRefused`

Error path. A list of strings, a string and an integer each throw `NotSupportedException`.

#### AgentKitCore-StructuredOutputSchema-NameIsSanitized: The Name Defaults, Is Sanitized and Is Limited

**Test**: `StructuredOutputSchema_Create_NameDefaultsToTheTypeAndIsSanitized`

Boundary values. With no name the schema is named after the type; `my schema!v2` becomes
`my_schema_v2`; `!` becomes `_`; a hundred-character name is cut to 64.

#### AgentKitCore-StructuredOutputSchema-StrictSerializerOptions: The Strict Options Are a Tightened Copy

**Test**: `StructuredOutputSchema_BuildStrictOptions_CopiesAndTightens`

Normal operation. From lenient options, the copy disallows unmapped members, respects nullable
annotations and required constructor parameters, is case-sensitive, and refuses trailing commas and
duplicate properties, while keeping the caller's camel-case policy, which shows in the schema's
property names; the original keeps its case-insensitivity, trailing commas and skipped unmapped
members.
