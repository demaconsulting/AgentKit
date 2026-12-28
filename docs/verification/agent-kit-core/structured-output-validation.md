## StructuredOutputValidation Unit Verification Design

This document describes the unit-level verification strategy for the `StructuredOutputValidation`
static class.

### Verification Approach

`StructuredOutputValidation` is verified through unit tests that call it directly with a reply, the
schema node and the strict options derived for a small `Order` type declared in the test class. The
type has a required string, an enumeration, a nullable string that the C# type leaves optional and a
list of items with a string and an integer, so each kind of error has a value that triggers it. The
returned errors are asserted field by field: kind, path, line, position and message.

**Replies are written to be hostile.** Wherever a reply could echo — a bad value, an unexpected property
name, text where JSON should be — a distinctive canary string sits, and the tests assert the canary
appears in no error's display text and no correction message. This is the security property of the
unit, so it is verified for every kind of error that could carry reply text, not assumed from the
fixed templates.

**Both gates are reached.** Structural scenarios stop at the schema walk. A scenario with a number that is
an integer but does not fit the target type passes the walk and fails only in the serializer, and
shows its location comes from schema names.

**Rules are observed by counting.** The business-rule scenario counts calls to show the rule runs only
on a structurally valid reply, and feeds it blank, multi-line, overlong and numerous messages.

**What remains outside automated scope.** The flow of a correction through the completion loop is
verified under *StructuredOutput Unit Verification Design*, where the same property is asserted on
what the model is sent.

Unit tests reside in `StructuredOutputValidationTests.cs` within the
`DemaConsulting.AgentKit.Core.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **Dependencies**: No external services, file system access or network access required
- **Mocking**: None; the unit is pure
- **Isolation**: Each test validates its own reply; no state is shared

### Acceptance Criteria

A unit test run passes when all twenty-four scenarios below pass without error or exception beyond those
explicitly asserted. A valid reply that yields errors, or an invalid reply that yields a value; loose
JSON that is accepted; a problem that is missed, reported at the wrong place, or reported in the wrong kind; more than
twenty errors; a business rule that runs on an invalid reply, or whose messages are not flattened,
capped in length and count, and filtered of blanks; a correction that is not exactly the template; or
any error or correction that contains text from the reply, including an unexpected property's name,
an offending value, the text of a syntax error or the text of a number that could not be read, each
constitute a failure.

### Test Scenarios

#### AgentKitCore-StructuredOutputValidation-AcceptsValidReply: A Valid Reply Returns the Value

**Test**: `StructuredOutputValidation_Validate_ValidReply_ReturnsTheValue`

Normal operation. A reply matching the schema, with a null for the nullable property, yields no errors
and an `Order` whose identifier, enumeration, null note and single item are as written.

#### AgentKitCore-StructuredOutputValidation-AcceptsValidReply: A Rule That Accepts Returns the Value

**Test**: `StructuredOutputValidation_Validate_RuleAccepts_ReturnsTheValue`

A rule that finds nothing wrong yields no errors and the value.

#### AgentKitCore-StructuredOutputValidation-StrictJsonSyntax: An Empty Reply Has No Location

**Test**: `StructuredOutputValidation_Validate_EmptyReply_IsInvalidJsonWithoutALocation`

Boundary values. An empty reply and a whitespace-only reply are each one `InvalidJson` error at `$`,
with no line or position, and the message "The reply is empty".

#### AgentKitCore-StructuredOutputValidation-StrictJsonSyntax: A Syntax Error Is Located, Not Quoted

**Test**: `StructuredOutputValidation_Validate_SyntaxError_ReportsLineAndPositionNotText`

Error path. Canary text where a property should be, on the third line, is reported as line three,
position three, with the fixed message, and the display text has no canary.

#### AgentKitCore-StructuredOutputValidation-StrictJsonSyntax: Positions Count Characters

**Test**: `StructuredOutputValidation_Validate_SyntaxErrorAfterMultibyteText_CountsCharacters`

Boundary condition. Three two-byte characters before the error leave the position at the character
index plus one, not the byte index.

#### AgentKitCore-StructuredOutputValidation-StrictJsonSyntax: Loose JSON Is Invalid

**Test**: `StructuredOutputValidation_Validate_LooseJson_IsInvalid`

Error paths. Trailing content, a trailing comma, a comment, a duplicate property and a Markdown-fenced
reply are each one `InvalidJson` error.

#### AgentKitCore-StructuredOutputValidation-ReportsEveryStructuralProblem: A Missing Property Is Reported at Its Path

**Test**: `StructuredOutputValidation_Validate_MissingProperty_IsReportedAtItsPath`

Boundary condition. An absent property the C# type leaves optional is a `MissingProperty` error at
`$.Note`, located at the object, with the message "Required property is missing".

#### AgentKitCore-StructuredOutputValidation-ReportsEveryStructuralProblem: An Unexpected Property Lists the Allowed Names

**Test**: `StructuredOutputValidation_Validate_UnexpectedProperty_NameIsNotEchoed`

Error path. An extra property on the third line is an `UnexpectedProperty` error at `$`, located at the
name, whose message lists the four allowed names.

#### AgentKitCore-StructuredOutputValidation-ReportsEveryStructuralProblem: Names Are Case-Sensitive

**Test**: `StructuredOutputValidation_Validate_DifferentlyCasedName_IsUnexpectedAndMissing`

A differently cased name is an unexpected property and leaves the real property missing.

#### AgentKitCore-StructuredOutputValidation-ReportsEveryStructuralProblem: A Wrong Type Names Expected and Found Kinds

**Test**: `StructuredOutputValidation_Validate_WrongType_ReportsExpectedAndFoundKinds`

Error path. A string where an integer is expected, inside an array element, is a `WrongType` error at
`$.Items[0].Qty` on line two, with the message "Expected integer but found string".

#### AgentKitCore-StructuredOutputValidation-ReportsEveryStructuralProblem: A Fraction and an Object Are Wrong Types

**Test**: `StructuredOutputValidation_Validate_FractionAndObject_AreWrongTypes`

Boundary values. A fractional number is not an integer, and an object where a string is expected is
named as an object.

#### AgentKitCore-StructuredOutputValidation-ReportsEveryStructuralProblem: A Disallowed Value Lists the Allowed Ones

**Test**: `StructuredOutputValidation_Validate_NotAnAllowedValue_ListsTheAllowedValuesOnly`

Error path. A value outside the enumeration is a `NotAllowedValue` error at `$.Level` whose message
lists the allowed names and not the value.

#### AgentKitCore-StructuredOutputValidation-ReportsEveryStructuralProblem: Null Is Refused Only Where Not Nullable

**Test**: `StructuredOutputValidation_Validate_Null_IsRefusedOnlyWhereNotNullable`

Boundary condition. Null for the identifier is a `NullNotAllowed` error naming the expected string;
null for the nullable note is accepted.

#### AgentKitCore-StructuredOutputValidation-ReportsEveryStructuralProblem: Several Problems Are All Reported

**Test**: `StructuredOutputValidation_Validate_SeveralProblems_AreAllReported`

A bad enumeration value, a bad integer and a missing property are reported together in document
order, and no value is returned.

#### AgentKitCore-StructuredOutputValidation-SerializerIsAuthoritative: A Residual Failure Is Reported by Schema Path

**Test**: `StructuredOutputValidation_Validate_NumberOutOfRange_IsReportedByTheSerializerGate`

Error path. An integer too large for the target type passes the walk and fails in the serializer, and is
a `WrongType` error at `$.Items[0].Qty` whose display text does not contain the number.

#### AgentKitCore-StructuredOutputValidation-NeverEchoesTheReply: A Syntax Error Does Not Echo

**Test**: `StructuredOutputValidation_Validate_SyntaxError_ReportsLineAndPositionNotText`

The canary placed where a property should be is absent from the error's display text.

#### AgentKitCore-StructuredOutputValidation-NeverEchoesTheReply: An Unexpected Property Name Does Not Echo

**Test**: `StructuredOutputValidation_Validate_UnexpectedProperty_NameIsNotEchoed`

A property named with the canary is absent from the error's display text.

#### AgentKitCore-StructuredOutputValidation-NeverEchoesTheReply: A Wrong Value Does Not Echo

**Test**: `StructuredOutputValidation_Validate_WrongType_ReportsExpectedAndFoundKinds`

A value that is the canary, of the wrong type, is absent from the error's display text.

#### AgentKitCore-StructuredOutputValidation-NeverEchoesTheReply: A Disallowed Value Does Not Echo

**Test**: `StructuredOutputValidation_Validate_NotAnAllowedValue_ListsTheAllowedValuesOnly`

An enumeration value that is the canary is absent from the error's display text.

#### AgentKitCore-StructuredOutputValidation-NeverEchoesTheReply: A Serializer Failure Does Not Echo

**Test**: `StructuredOutputValidation_Validate_NumberOutOfRange_IsReportedByTheSerializerGate`

The out-of-range number is absent from the error's display text.

#### AgentKitCore-StructuredOutputValidation-NeverEchoesTheReply: No Correction Carries Reply Text

**Test**: `StructuredOutputValidation_CorrectionMessage_IsTheTemplateAndNeverContainsReplyText`

A reply that triggers an unexpected property, a bad enumeration value and an unwanted null, each with
the canary where it could echo, and a syntactically broken reply produce corrections without the
canary.

#### AgentKitCore-StructuredOutputValidation-CapsErrorCount: Many Problems Are Capped

**Test**: `StructuredOutputValidation_Validate_ManyProblems_AreCapped`

Boundary value. Fifty items with two wrong values each yield exactly twenty errors.

#### AgentKitCore-StructuredOutputValidation-BoundedBusinessRules: Rules Are Bounded and Run Only on a Valid Reply

**Test**: `StructuredOutputValidation_Validate_BusinessRules_AreBoundedAndOnlyRunWhenStructurallyValid`

A rule returning a two-line message, a 500-character message, a blank and forty numbered messages is
called once, for the valid reply only; twenty business-rule errors result, the first flattened to one
line, the second cut to 200 characters, the blank dropped; the value is withheld; an invalid reply
yields no business-rule error.

#### AgentKitCore-StructuredOutputValidation-CorrectionMessageIsFixed: The Correction Is the Template

**Test**: `StructuredOutputValidation_CorrectionMessage_IsTheTemplateAndNeverContainsReplyText`

Each correction starts with "Your reply was not valid: " and ends with ". Reply with only JSON matching
the schema."; for the broken reply it equals the template over its single syntax error exactly.
