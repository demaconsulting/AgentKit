## ProviderCallOptions Unit Verification Design

This document describes the unit-level verification strategy for the per-call option contract:
`ProviderCallOption`, `ProviderCallOptions`, `ProviderCapabilities` and its `Prepare` boundary,
`ProviderOptionLimits` and `ProviderOptionNotSupportedException`.

### Verification Approach

The option contract is verified with unit tests that construct options and capability declarations directly,
since the unit holds values and checks rather than behavior that needs a provider. Each scenario asserts the
observable result: the options `Prepare` returns, the exception it throws and the option it names, and the
refusal a call receives.

**Refusal is checked for what it says and what it leaves out.** The refusal scenario asks for options carrying
a distinctive seed value and asserts that the message names the provider, the options and the fact that
nothing was sent, and does not contain the value, so a logged message carries nothing the caller supplied.

**A declaration is checked against every option.** One scenario walks the whole `ProviderCallOption`
enumeration against a declaration of two options and asserts that exactly those are accepted, and another
asks a declaration of nothing for each non-default option in turn, so a newly added option that no scenario
covers is noticed.

**Limits are checked at their boundaries, and a value is never narrowed.** The limit scenarios use a
declaration that honors the seed with the 32-bit range and one that honors the token ceiling and temperature
with a maximum, and assert that the bounds themselves are accepted and that a value one outside is refused with
`ArgumentOutOfRangeException` naming the option. A scenario that asks for an undeclared option and an
out-of-range seed together shows the undeclared option reported first.

**The response format is checked through its observable result.** The scenarios build formats with the standard
`ChatResponseFormat` factories, including one backed by a document that is disposed after preparation, and
assert the name that is kept or defaulted, the refusals, and that the prepared schema is still readable.

**What remains outside automated scope.** That an adapter prepares a call before it sends is the adapter's own
behavior and is verified with each adapter. The requirement that a session and a factory declare capabilities
is verified under the *ProviderSession Unit Verification Design*; the convenience send that forwards the
default options is verified in `ProviderCallOptionsTests.cs`, which shares its test file with this unit.

Unit tests reside in `ProviderCallOptionsTests.cs`, within the `DemaConsulting.AgentKit.Core.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **External services**: None; no provider is contacted
- **Mocking**: None required; the values are constructed directly
- **Isolation**: Each test constructs its own options and declarations; no state is shared

### Acceptance Criteria

A unit test run passes when all seven scenarios below pass without error or exception beyond those explicitly
asserted. Any default options that a declaration of nothing refuses; any invalid value that is accepted, or a
zero temperature or seed that is refused; any schema format built from a blank or provider-invalid name (outside
letters, digits, underscore and hyphen, or over 64 characters) or a non-object schema that is accepted, an
explicit name that is replaced, or a missing name that is not defaulted to `response`; any prepared snapshot
that fails when the source document is disposed; any declaration that reports an honored option as unsupported,
or an unhonored one as supported; any seed, token ceiling or temperature beyond a declared limit that is
accepted, narrowed or reported after an undeclared option, any bound that is refused, or contradictory limits
that are accepted; and any refusal that omits the provider or the options, carries an option's value, or fails
to say nothing was sent each constitute a failure.

### Test Scenarios

#### AgentKitCore-ProviderCallOptions-DefaultAsksForNothing: The Default Needs No Capability

**Test**: `ProviderCapabilities_Prepare_DefaultOptions_NeedNoCapability`

A declaration of nothing prepares the default options. The result is free text, with no token ceiling,
temperature, seed or tool-turn ceiling set.

#### AgentKitCore-ProviderCallOptions-RejectsInvalidValues: A Value No Provider Could Honor Is Refused

**Tests**:

- `ProviderCapabilities_Prepare_InvalidValues_RejectNamingTheOption`
- `ProviderCapabilities_Prepare_ZeroTemperatureAndSeed_AreValid`

Error path and boundary. Against a declaration that honors every option, a zero token ceiling, a negative,
not-a-number or infinite temperature, a zero tool-turn ceiling, and a `with` expression that forces the
response format to null are each refused with `ArgumentOutOfRangeException` naming the option. A temperature of
zero and a seed of zero are accepted and kept.

#### AgentKitCore-ProviderCallOptions-ValidatesResponseFormat: The Schema Shape Is Accepted Only With Valid Parts

**Tests**:

- `ProviderCapabilities_Prepare_ExplicitSchemaName_IsValidatedNotReplaced`
- `ProviderCapabilities_Prepare_SchemaName_LengthBoundary`
- `ProviderCapabilities_Prepare_MissingSchemaName_DefaultsToResponse`
- `ProviderCapabilities_Prepare_NonObjectSchema_IsRejected`
- `ProviderCapabilities_Prepare_ResponseFormat_NeedsTheMatchingCapability`
- `ProviderCapabilities_Prepare_UnknownResponseFormatType_IsRefused`

Error path and boundary. An explicit name of one character, and one using every allowed character, is kept;
a name with a space, a dot, a non-ASCII letter, no characters or only blanks is refused with
`ArgumentOutOfRangeException` naming the response format, not replaced. A name of 64 characters is accepted and
65 are refused. A schema with no name receives `response`. A schema that is a JSON array is refused. A plain-JSON
format is accepted by a declaration of `JsonResponse` and returned as the same shared instance, a schema format
is refused by it, free text needs no declaration, and null options are refused with `ArgumentNullException`. A
response format of any type other than text or JSON (the library closes the base type to outside subclasses, so
the test uses the base type itself) is refused with `ArgumentOutOfRangeException` naming the response format,
even by a profile declaring every option.

#### AgentKitCore-ProviderCallOptions-PreparesAnIndependentSnapshot: The Schema Is Cloned

**Test**: `ProviderCapabilities_Prepare_SchemaFormat_IsClonedAndSurvivesDisposingTheSourceDocument`

A schema built from a parsed document is prepared, then the document is disposed. The prepared format is a
different instance with the same name, description and a readable object schema.

#### AgentKitCore-ProviderCallOptions-DeclaresWhatIsHonored: A Declaration Says What an Adapter Does

**Tests**:

- `ProviderCapabilities_Prepare_ExplicitProfile_AcceptsExactlyTheDeclaredOptions`
- `ProviderCapabilities_Supported_IsFrozen`
- `ProviderCapabilities_Constructor_RejectsBadArguments`

A declaration of a seed and a plain-JSON response accepts a call for each of those and refuses a call for every
other option, and reports its provider name and two supported options. The set cannot be changed through the
interface it is exposed as, nor by changing the collection it was built from. A blank provider name, a null
option set, and, for the exception, an empty option list and a blank provider are each refused.

#### AgentKitCore-ProviderCallOptions-RefusesBeforeSending: A Refusal Names the Options and Not Their Values

**Tests**:

- `ProviderCapabilities_Prepare_UnknownProfile_RejectsEveryNonDefaultOption`
- `ProviderOptionNotSupportedException_NamesProviderAndOptionsOnly`

Error path. A declaration of nothing refuses each non-default option in turn with
`ProviderOptionNotSupportedException`, carrying the provider and that option. Asked for a temperature and the
distinctive seed `424242` together, it throws a `NotSupportedException` carrying the provider and the options in
order, naming the provider and `Seed` in its message, saying `Nothing was sent`, and not containing `424242`.

#### AgentKitCore-ProviderCallOptions-DeclaresOptionLimits: A Value Outside a Declared Range Is Refused, Never Narrowed

**Tests**:

- `ProviderCapabilities_Prepare_Seed_BoundsAreInclusive`
- `ProviderCapabilities_Prepare_OutputTokenAndTemperatureLimits_AreInclusive`
- `ProviderCapabilities_Prepare_UnsupportedIsReportedBeforeLimits`
- `ProviderCapabilities_Constructor_RejectsBadArguments`

Error path and boundary. With a declared seed range of 32 bits, the seeds at both bounds are accepted, and a
seed outside either bound is refused with `ArgumentOutOfRangeException` naming the option, the provider and the
bound; without a limit the full 64-bit range is accepted. With a maximum token ceiling of 100 and a maximum
temperature of 1.5, those values are accepted and 101 and 1.6 are refused naming the option. A call that asks
for an undeclared option and an out-of-range seed is refused with `ProviderOptionNotSupportedException`, not
the range exception. Limits that contradict themselves, a minimum seed above the maximum, a zero token limit
and a negative or not-a-number temperature limit, are refused when they are declared. In every refusal nothing
was sent, because the check runs before the adapter does anything.
