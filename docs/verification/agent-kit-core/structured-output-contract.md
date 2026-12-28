## StructuredOutputContract Unit Verification Design

This document describes the unit-level verification strategy for the `StructuredOutputContract` class.

### Verification Approach

`StructuredOutputContract` is verified through unit tests that build a contract for small test types
declared in the test class and inspect the exported schema and the deserialization behavior directly. A
`Shape` type exercises a required integer with a description attribute, a nullable string the C# type
leaves optional and an enumeration at once. Each refused shape has its own small type (extension data, a
serialization-only member, a non-object root), so a refusal is tied to the construct that caused it, and
further types show the accepted cases (an ignored member, a recursive type, date and identifier members, a
generic type whose name needs cleaning). The strict options are built from deliberately lenient caller
options, and both the copy and the original are asserted. A source-generated serializer context shows the
contract still applies to a caller's resolver.

**What remains outside automated scope.** Whether a given provider accepts the schema is not verified here;
what is checked is that the schema is strict and agrees with the deserialization gate, and that refusals
happen before anything is sent. The use of the contract in a completion is verified under *ProviderCompletion
Unit Verification Design*, and reading a reply under *StructuredOutputValidation Unit Verification Design*.

Unit tests reside in `StructuredOutputContractTests.cs` within the `DemaConsulting.AgentKit.Core.Tests`
project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **Dependencies**: No external services, file system access or network access required
- **Mocking**: None; the unit is pure
- **Isolation**: Each test builds its own contract; no state is shared

### Acceptance Criteria

A unit test run passes when all eight scenarios below pass without error or exception beyond those
explicitly asserted. An object left open, a member missing from `required`, an enumeration not listing its
names, a description not carried; a required member that deserialization accepts when absent, an ignored
member that is required, or a source-generated resolver the contract does not reach; options that change
the caller's, keep a lenient setting or are not strict; a schema that does not survive its backing document
or differs when prepared; an explicit schema name outside the alphabet or length that is replaced instead
of rejected, or a derived name that is not valid; an extension-data member, a serialization-only member or
a non-object root that is accepted; or a recursive type or date and identifier members that are refused
each constitute a failure.

### Test Scenarios

#### AgentKitCore-StructuredOutputContract-StrictSchema: A Strict Schema Is Exported

**Test**: `StructuredOutputContract_Create_SchemaIsStrict_AndOptionalCSharpMembersAreRequired`

Normal operation. The root is a closed object; `required` lists all three members, including the nullable
`Label` the C# type leaves optional; the enumeration lists `Red` and `Blue`; and the description attribute
is carried as a description.

#### AgentKitCore-StructuredOutputContract-SchemaAndReplyAgree: The Schema and the Reading Agree

**Tests**: `StructuredOutputContract_Create_SchemaAndDeserializerAgree`,
`StructuredOutputContract_Create_IgnoredMember_IsNotRequired`,
`StructuredOutputContract_Create_SourceGeneratedResolver_ContractStillApplies`

Normal and boundary. A full reply is accepted and removing any member the schema requires rejects it. An
ignored member is absent from `required` and a reply without it is accepted. With a source-generated
resolver, a full reply is accepted, a reply missing a member is rejected and a reply with an extra member is
rejected.

#### AgentKitCore-StructuredOutputContract-StrictSerializerOptions: The Options Are a Strict Copy

**Test**: `StructuredOutputContract_Create_CopiesCallerOptionsWithoutMutatingThem`

Normal operation. From lenient caller options, the contract's options are case-sensitive, refuse trailing
commas and disallow unmapped members; the caller's options keep case-insensitivity, trailing commas,
comment skipping and skipped unmapped members, gain no converters and are not read-only.

#### AgentKitCore-StructuredOutputContract-DetachedSchema: The Schema Is Detached

**Test**: `StructuredOutputContract_Create_SchemaIsDetached`

Normal operation. A copy prepared through `ProviderCapabilities.Prepare` carries the same schema text and
is a different instance from the contract's format.

#### AgentKitCore-StructuredOutputContract-SchemaName: The Name Is Derived or Validated

**Tests**: `StructuredOutputContract_Create_GeneratedName_IsSanitizedFromTheClrName`,
`StructuredOutputContract_Create_ExplicitName_IsValidatedNotReplaced`

Boundary values. With no name the schema is named after the type, and a generic type's name becomes
`Box_1`, which is valid. Explicit `a` and `Az_-09` are kept; `bad name`, a name with a non-ASCII letter, the
empty string and blanks throw `ArgumentException`; a 64-character name is kept and a 65-character name is
rejected.

#### AgentKitCore-StructuredOutputContract-RefusesUnreadableShapes: Unreadable Shapes Are Refused

**Tests**: `StructuredOutputContract_Create_ExtensionData_IsRejected`,
`StructuredOutputContract_Create_SerializationOnlyMember_IsRejected`

Error paths. A type with an extension-data member and a type with a computed, write-only-by-the-serializer
member each throw `NotSupportedException`.

#### AgentKitCore-StructuredOutputContract-RequiresObjectRoot: A Non-Object Root Is Refused

**Test**: `StructuredOutputContract_Create_NonObjectRoot_IsRejected`

Error path. A string, a list of objects and an integer each throw `NotSupportedException`.

#### AgentKitCore-StructuredOutputContract-FrameworkTypes: Recursive and Date Types Are Accepted

**Tests**: `StructuredOutputContract_Create_RecursiveType_IsNotRefusedBecauseOfRef`,
`StructuredOutputContract_Create_DateAndGuidMembers_AreAccepted`

Normal operation. A recursive node type produces a schema that uses a reference and reads a nested value; a
type with a date-time offset and an identifier reads valid values.
