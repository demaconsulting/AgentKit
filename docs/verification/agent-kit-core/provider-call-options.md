## ProviderCallOptions Unit Verification Design

This document describes the unit-level verification strategy for the per-call option contract:
`ProviderCallOption`, `ProviderResponseFormat`, `ProviderCallOptions`, `ProviderCapabilities`,
`ProviderOptionLimits` and `ProviderOptionNotSupportedException`.

### Verification Approach

The option contract is verified with unit tests that construct options and capability declarations directly,
since the unit holds values and checks rather than behavior that needs a provider. Each scenario asserts the
observable result: the list of options a call asks for, the exception a range check throws and the option it
names, the list of options a declaration lacks, and the refusal a call receives.

**Refusal is checked for what it says and what it leaves out.** The refusal scenario asks for options carrying
a distinctive seed value and asserts that the message names the provider, the options and the fact that
nothing was sent, and does not contain the value, so a logged message carries nothing the caller supplied.

**Limits are checked at their boundaries, and a value is never narrowed.** The limit scenarios use a declaration
that honors the seed with the 32-bit range and one that honors the credit ceiling with a minimum, and assert
that the bounds themselves are accepted, that a value one outside is refused with
`ArgumentOutOfRangeException` naming the option and carrying the offending value, and that the options object
the caller passed is unchanged. A scenario that asks for an undeclared option and an out-of-range seed together
shows the undeclared option reported first.

**What remains outside automated scope.** That an adapter calls `ThrowIfUnsupported` before it sends is the
adapter's own behavior and is verified with each adapter. The default members of `IProviderSession` and
`IProviderSessionFactory`, which apply this contract to an adapter written before options existed, are
verified under the *ProviderSession Unit Verification Design*; their tests share the test file with this unit,
including the one that shows the factory default declares nothing without creating a session.

Unit tests reside in `ProviderCallOptionsTests.cs`, within the `DemaConsulting.AgentKit.Core.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None; no provider is contacted
- **Mocking**: None required; the values are constructed directly
- **Isolation**: Each test constructs its own options and declarations; no state is shared

### Acceptance Criteria

A unit test run passes when all six scenarios below pass without error or exception beyond those explicitly
asserted. Any default instance that asks for an option; any set option that is missing from the list, listed
out of declaration order, or any free-text format listed as an option; any out-of-range value that is
accepted, or a zero temperature or seed that is refused; any schema format built from a blank or provider-invalid
name (outside letters, digits, underscore and hyphen, or over 64 characters) or a
non-object schema; any declaration that reports an honored option as unsupported, or an unhonored one as
supported; any seed or credit ceiling outside a declared limit that is accepted, narrowed or reported after an
undeclared option, any bound that is refused, or contradictory limits that are accepted; and any refusal that
omits the provider or the options, carries an option's value, or fails to say nothing was sent each
constitute a failure.

### Test Scenarios

#### AgentKitCore-ProviderCallOptions-ListsWhatIsRequested: Only What Is Set Is Requested

**Tests**:

- `ProviderCallOptions_Default_RequestsNothing`
- `ProviderCallOptions_Requested_ListsEverySetOptionInOrder`

The default instance lists no option, has the free-text format and validates. An instance with every option
set lists them in declaration order, with the schema response among them; a plain-JSON format lists
`JsonResponse`, and a free-text format lists nothing.

#### AgentKitCore-ProviderCallOptions-RejectsOutOfRangeValues: A Value No Provider Could Honor Is Refused

**Tests**:

- `ProviderCallOptions_Validate_OutOfRange_ThrowsNamingTheOption`
- `ProviderCallOptions_Validate_ZeroTemperatureAndSeed_AreValid`
- `ProviderCallOptions_Validate_NullResponseFormat_Throws`
- `ProviderCallOptions_Validate_JsonSchemaFormatBuiltDirectly_BreakingAnInvariant_Throws`
- `ProviderCallOptions_Validate_JsonSchemaName_AtTheBoundaries_IsAcceptedOrRefused`

Error path and boundary. A zero token ceiling, a negative, not-a-number or infinite temperature, a zero
tool-turn ceiling, and a zero or infinite credit ceiling are each refused with `ArgumentOutOfRangeException`
naming the option. A temperature of zero and a seed of zero validate and are listed as requested. A
`with` expression that forces the response format to null is refused. A schema format built without the
factory method — through the public record constructor with a blank or null name, a name with a character outside
`[A-Za-z0-9_-]` or longer than 64 characters, an array schema or a default
(undefined) schema, or by a `with` expression that blanks the name, gives it a bad character or makes it 65
characters long — is refused by `Validate` with
`ArgumentOutOfRangeException` naming the response format, while a well-formed one built the same way validates.
A name of exactly 64 characters and one using every allowed character validate, whether built by the factory or
directly, and 65 characters, a space, an exclamation mark, a dot and a non-ASCII letter are each refused by
both the factory and `Validate`.

#### AgentKitCore-ProviderCallOptions-ClosedResponseFormats: The Schema Shape Is Built Only From Valid Parts

**Tests**:

- `ProviderResponseFormat_JsonSchema_ValidatesAndCarriesTheSchema`
- `ProviderCallOptions_Validate_JsonSchemaName_AtTheBoundaries_IsAcceptedOrRefused`

A schema format carries its name, description, strictness and a JSON object schema, with the kind
`JsonSchema`. A blank name, a name outside the provider alphabet or over 64 characters, and a schema that is a JSON array are each refused with `ArgumentException`. The
free-text format is a single shared instance and the plain-JSON format has the kind `Json`.

#### AgentKitCore-ProviderCallOptions-DeclaresWhatIsHonored: A Declaration Says What an Adapter Does

**Tests**:

- `ProviderCapabilities_Unsupported_ListsOnlyTheOptionsNotHonored`
- `ProviderCapabilities_Constructors_RejectBadArguments`

A declaration honoring a ceiling and a seed supports those, does not support a temperature, and lists the
temperature and a credit ceiling, in declaration order, as the unsupported options of a call that asks for
four. The default options have nothing unsupported. A blank provider name, a null option set, null options
given to `Unsupported`, an empty option list and a blank provider given to the exception are each refused.

#### AgentKitCore-ProviderCallOptions-RefusesBeforeSending: A Refusal Names the Options and Not Their Values

**Test**: `ProviderCapabilities_ThrowIfUnsupported_NamesProviderAndOptionsOnly`

Error path. A declaration of no capability refuses a call asking for a temperature and the distinctive seed
`424242` with `ProviderOptionNotSupportedException`, which is a `NotSupportedException`, carries the provider
and the options in order, names the provider and `Seed` in its message, says `Nothing was sent`, and does not
contain `424242`. The default options are accepted.

#### AgentKitCore-ProviderCallOptions-DeclaresOptionLimits: A Value Outside a Declared Range Is Refused, Never Narrowed

**Tests**:

- `ProviderCapabilities_Limits_SeedRange_AcceptsTheBoundsAndRefusesOutsideWithoutNarrowing`
- `ProviderCapabilities_Limits_MinAiCredits_RefusesBelowTheMinimum`
- `ProviderCapabilities_Limits_UndeclaredOptionIsReportedBeforeLimits`
- `ProviderCapabilities_Constructor_InvalidLimits_Throws`

Error path and boundary. With a declared seed range of 32 bits, the seeds at both bounds are accepted, and a
seed outside either bound is refused with `ArgumentOutOfRangeException` naming the option and carrying the
value, stating that nothing was sent, with the options object unchanged. With a declared credit minimum of 30,
a ceiling of 30 is accepted and one just below it is refused. A call that asks for an undeclared option and
an out-of-range seed is refused with `ProviderOptionNotSupportedException`, not the range exception. Limits
that contradict themselves, a minimum seed above the maximum, are refused when they are declared. In every
refusal nothing was sent, because the check runs before the adapter does anything.
