## StructuredOutputValidation Unit Verification Design

This document describes the unit-level verification strategy for the `StructuredOutputValidation`
static class.

### Verification Approach

`StructuredOutputValidation` is verified through unit tests that call it directly with a reply and the
contract built for a small `Order` type declared in the test class. The type has a required string, an
enumeration, a nullable string that the C# type leaves optional and a list of items with a string and an
integer, so each kind of failure has a value that triggers it. The returned errors are asserted field by
field: kind, path, line, byte column and message.

**Replies are written to be hostile.** Wherever a reply could echo — a bad value, an unexpected property
name, text where JSON should be — a distinctive canary string sits, and the tests assert the canary appears
in no error's display text and no correction message. This is the security property of the unit, so it is
verified for every kind of error that could carry reply text, not assumed from the fixed templates.

**One gate is reached through every kind of failure.** Loose JSON, an unknown member, a missing member, a
wrong type, a null root and a null in a non-nullable member each yield one `InvalidReply` error. A
framework limitation (a null collection element is not rejected) is pinned by a test, and the caller's rule
is shown refusing it.

**Rules are observed by counting.** The business-rule scenarios count calls to show the rule runs only on
a reply that deserialized, and feed it blank, multi-line, overlong and endless output.

**Bounds are shown with oversized input.** The length scenario passes a reply exactly at the limit and one
character over, with a rule that counts its calls, and asserts that the longer reply yields one error that
states the limit, carries no location and quotes none of the reply, and never reaches the rule. The correction
scenario hands the correction builder a thousand long errors directly, since the validator itself never
produces more than twenty.

**What remains outside automated scope.** The flow of a correction through the completion loop is verified
under *StructuredOutput Unit Verification Design*, where the same property is asserted on what the model is
sent; the bounded size of a correction that reaches the model after a huge caller-rule list is asserted
under *ProviderCompletion Unit Verification Design*.

Unit tests reside in `StructuredOutputValidationTests.cs` within the
`DemaConsulting.AgentKit.Core.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **Dependencies**: No external services, file system access or network access required
- **Mocking**: None; the unit is pure
- **Isolation**: Each test validates its own reply; no state is shared

### Acceptance Criteria

A unit test run passes when all nine scenarios below pass without error or exception beyond those
explicitly asserted. A valid reply that yields errors, or an invalid reply that yields a value; loose JSON,
an unknown member, a missing member, a wrong type or a null that is accepted; a path that carries a name the
contract does not declare, or a line or byte column that is not one-based or counts characters; a reply over
the length limit that is deserialized; a business rule that runs on an invalid reply, or whose messages are
not flattened, capped in length and count, and filtered of blanks, or that is read past its inspection bound or
accepted when it is not fully inspected, or whose exception is swallowed; a
returned list that can be mutated; a correction whose described part exceeds its bound, that is cut mid-error
or that is not exactly the template; or any error or correction that contains text from the reply, including
an unexpected property's name, an offending value, the text of a syntax error or the framework exception's
message, each constitute a failure.

### Test Scenarios

#### AgentKitCore-StructuredOutputValidation-AcceptsValidReply: A Valid Reply Returns the Value

**Tests**: `StructuredOutputValidation_Validate_ValidDto_Deserializes`,
`StructuredOutputValidation_Validate_UnsignedIntegerAboveInt64_Succeeds`

Normal operation and boundary. A reply matching the contract, with a null for the nullable member, yields no
errors and the value, with its enumeration, null and item read. A total of 18,446,744,073,709,551,615 read
into an unsigned 64-bit member is accepted.

#### AgentKitCore-StructuredOutputValidation-StrictWholeReply: A Loose or Mismatched Reply Is Rejected

**Tests**: `StructuredOutputValidation_Validate_LooseJson_Rejects`,
`StructuredOutputValidation_Validate_ExtraMember_Rejects`,
`StructuredOutputValidation_Validate_RequiredMemberMissing_RejectsThroughContractMetadata`,
`StructuredOutputValidation_Validate_WrongType_RejectsWithASafePath`,
`StructuredOutputValidation_Validate_NullRoot_Rejects`,
`StructuredOutputValidation_Validate_NullIntoNonNullableMember_Rejects`,
`StructuredOutputValidation_Validate_LoneSurrogate_IsOneFixedInvalidReplyError`

Error paths. Duplicate properties, a comment, a trailing comma, a Markdown fence, trailing content (a second
object and a word), an empty reply and a blank reply each yield one `InvalidReply` error and no value. A
hostile extra member name yields one error at `$`; a reply missing two members the C# type leaves optional
yields one error; a string where a number is required yields one error; the reply `null` yields one error at
`$` with no line; a null in a non-nullable member is rejected at `$.Id`. A lone high and a lone low
surrogate, each in a value, in a property name and as the whole reply, yield one `InvalidReply` error at `$`
with the fixed message, no location and no value, and no exception.

#### AgentKitCore-StructuredOutputValidation-OneLocatedError: The Error Is Located by Safe Path and Byte Column

**Tests**: `StructuredOutputValidation_Validate_WrongType_RejectsWithASafePath`,
`StructuredOutputValidation_Validate_Location_IsOneBasedLineAndByteColumn`

Normal operation and boundary. A string where a quantity is required is located at `$.Items[0].Qty`. The
same syntax error on line 3, after three ASCII characters and after three two-byte characters, has line 3
both times, a positive column, and a column three greater in the multibyte case; the display text says
"line 3, byte column".

#### AgentKitCore-StructuredOutputValidation-NeverEchoesTheReply: Nothing From the Reply Is Quoted

**Tests**: `StructuredOutputValidation_Validate_ExtraMember_Rejects`,
`StructuredOutputValidation_Validate_WrongType_RejectsWithASafePath`,
`StructuredOutputValidation_Validate_Message_NeverCopiesTheFrameworkException`,
`StructuredOutputValidation_Validate_UnsafePropertyNamesAndValues_NeverEnterCorrectionText`,
`StructuredOutputValidation_CorrectionMessage_IsTheTemplateAndNeverContainsReplyText`

Security property. A canary planted as an unexpected member name, a bad enumeration value, a wrong-type
value, a number, a syntax error and a nested key never appears in an error's display text or a correction.
A syntax error and a type error that the framework describes by quoting both yield exactly the fixed message
"The reply could not be deserialized as the required output type." A correction built from a broken reply
and from a wrong-type reply starts and ends with the template, the second starting with
`$.Items[0].Qty (line 1, byte column `.

#### AgentKitCore-StructuredOutputValidation-BoundsReply: An Oversized Reply Is Refused Up Front

**Test**: `StructuredOutputValidation_Validate_ReplyLongerThanTheLimit_IsRefusedWithoutDeserializing`

Boundary. A valid reply of exactly 1,048,576 characters is read, and the rule runs for it; the same reply
one character longer is one `InvalidReply` error at `$` that contains "1,048,576" and none of the reply's
text, with no value, and the rule is not called for it.

#### AgentKitCore-StructuredOutputValidation-BoundedBusinessRules: The Caller's Rule Is Bounded

**Tests**: `StructuredOutputValidation_Validate_CallerRules_RunOnlyAfterDeserializationSucceeds`,
`StructuredOutputValidation_Validate_CallerRules_EnumerationAndMessagesAreBounded`,
`StructuredOutputValidation_Validate_CallerRules_BlankMessagesDoNotHideARealFailure`,
`StructuredOutputValidation_Validate_CallerRules_OnlyBlankMessages_Pass`,
`StructuredOutputValidation_Validate_CallerRules_EndlessBlankMessages_FailClosed`,
`StructuredOutputValidation_Validate_CallerRules_InspectionBound_IsExact`,
`StructuredOutputValidation_Validate_Rules_AcceptOrPropagate`

Normal operation and boundary. A rule counted across an invalid reply and a valid one runs once, only for
the valid reply, whose error is a `BusinessRule` with the rule's message and no value. An endless
enumeration that begins with a two-line message, a 500-character message and a blank one is read until
twenty non-blank messages are taken, producing twenty errors: the lines flattened to one, the long message
cut to 200 characters, the blank dropped and not counted. Twenty-one blank messages followed by one real
message fail with that real message as the only error. A rule that yields only blank messages finds nothing
and the value is returned. An endless lazy run of blank messages is read for exactly 1,001 entries (the bound
plus the one that proves the list goes on) and yields one `BusinessRule` error with the fixed "more than 1,000
entries" message and no value, so the unread tail is never treated as passed. At the bound itself, 999 blanks
followed by a real message report that message; 1,000 blanks followed by a real message report only the fixed
bound error; and a finite list of exactly 1,000 blanks passes with the value. A rule that finds nothing yields
the value; a rule that throws propagates its exception.

#### AgentKitCore-StructuredOutputValidation-NullElementsAreACallerRule: A Null Collection Element Is the Caller's Rule

**Test**: `StructuredOutputValidation_Validate_NullCollectionElement_IsAFrameworkLimitation`

Pinned limitation. A reply with a null item in the list is accepted by deserialization and read as null;
with a rule that refuses a null item, the same reply yields a single `BusinessRule` error.

#### AgentKitCore-StructuredOutputValidation-ErrorsAreASnapshot: The Errors Are Read-Only

**Test**: `StructuredOutputValidation_Validate_Errors_AreAReadOnlySnapshot`

Normal operation. The lists returned for a rule failure and for an invalid reply are not mutable lists, and
adding to or clearing them through the list interface throws `NotSupportedException`.

#### AgentKitCore-StructuredOutputValidation-CorrectionMessageIsFixed: The Correction Is the Template

**Tests**: `StructuredOutputValidation_CorrectionMessage_IsTheTemplateAndNeverContainsReplyText`,
`StructuredOutputValidation_CorrectionMessage_ManyLongErrors_IsBoundedAndKeepsTheTemplate`

Normal operation and boundary. The correction for a few errors starts with "Your reply was not valid: " and
ends with ". Reply with only JSON matching the schema.". For a thousand errors of 300 characters, and for one
error of 50,000, the message stays within the bound, still starts and ends with the template and says
"further problems omitted"; the many-error message contains only whole errors; a three-error message does not
say "omitted"; and a hundred short errors describe exactly twenty and say so.
