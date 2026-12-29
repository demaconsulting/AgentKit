### AgentPack Unit Verification Design

This document describes the unit-level verification strategy for the `AgentPack` class.

#### Verification Approach

Nothing is mocked or stubbed except the child pack. The pack's job is to compose *other*
families' packs for a child, so verifying it at the unit level with a real sibling family would
make the pack's unit tests depend on an unrelated subsystem — a failure in the sibling would be
indistinguishable from a failure here. The scenarios therefore use the local `StubToolPack`
helper, which publishes named do-nothing tools under a stated prefix and records the policies
it was asked to build against. Every tool it publishes carries a fresh identity per
`CreateTools` call, which is what lets a scenario prove that a child's tools are newly composed
rather than the parent's own tools handed down.

The policy and the `ToolPackBuilder` machinery the pack composes through are real, because the
properties under verification — that the narrowing rules match real `PathPolicy` behavior, that
the child composition runs through a real `ToolPackBuilder`, and that a null policy is rejected
before any composition — are properties of the real thing.

A child may only be as strict as its parent, so the scenarios cover the security level the same way they cover grants.
A profile that states no security level reads under its parent's, a profile may be stricter (level 3 under level 2,
dropping hard links or reduced guarantees) and is refused when it is looser (level 2 or level 1 under level 3, adding
either opt-in), and a level-1 parent, which has no roots, needs a stricter level and stated grants together. The
comparison itself is verified in *PathSecurity Unit Verification Design*; these scenarios verify that the pack applies
it at composition and that the child policy it builds carries the result.

The scenarios that concern reach build a real scratch tree through `ScratchDirectory` with real links (`LinkFixture`, a
junction on Windows and a symbolic link elsewhere), because reach is decided by the file system: a grant over a link
that leads outside the parent, a parent's deny pattern a profile drops or re-cases, and a grant that becomes such a link
after composition. They read through the child's own access (`policy.Open()`), so the assertion is what a tool would
observe.

Unit tests reside in `Agent/AgentPackTests.cs` within the `DemaConsulting.AgentKit.Tools.Tests`
project, and use the shared `StubToolPack` and `TemporaryDirectory` helpers alongside.

#### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **Dependencies**: No external services, databases, or network access required
- **File system**: Scenarios needing a policy working directory create a temporary tree
  through `TemporaryDirectory` and delete it afterwards
- **Isolation**: Each test constructs its own pack, policy and stubs; no state is shared

#### Acceptance Criteria

A unit test run passes when all forty-five scenarios below pass without error or exception beyond those explicitly
asserted. A prefix that differs between the constant and the contract, a capability requirement other than delegation, a
tool count other than one, a malformed registration accepted, a null policy accepted, a child's tools drawn from the
parent's list rather than composed against the child's policy, a grant that leads outside the parent accepted at the
application's own composition or readable by the child, a parent's deny pattern that a profile can drop or re-case, a
profile looser than its parent's security level accepted, a stricter one refused or not carried to the child, a profile
stating no security level that fails to inherit its parent's, a narrowing profile refused, a read-only cap that leaves
anything writable, a delegation refused or thrown over a sibling profile the child can still be narrowed by, a profile
stating no grants that fails to inherit the parent's policy, a result ceiling below the retention minimum accepted for
retaining children, a retaining child admitted an over-long, reserved or duplicate tool name started or thrown rather
than refused, or the constructor that predates retention missing from the compiled assembly each constitute a failure. A
link kind the machine cannot create skips a link scenario unless `FILESCOPE_REQUIRE_LINKS` is `1`.

#### Test Scenarios

##### AgentKitTools-Agent-Pack-FamilyPrefix: The Prefix Is Published as Constant and Contract

**Test**: `AgentPack_FamilyPrefix_IsPublishedAsConstantAndContract`

Asserts the published constant is `agent` and that the contract member reports the same
value, so the two cannot drift apart.

##### AgentKitTools-Agent-Pack-RequiresDelegation: The Pack Requires Delegation

**Test**: `AgentPack_RequiredCapabilities_IsDelegation`

Normal operation: requiring the delegation capability is what lets the composition withhold
the family from a host that cannot start a second agent.

##### AgentKitTools-Agent-Pack-RegistersRunTool: The Run Tool Is Created

**Test**: `AgentPack_CreateTools_RegistersTheRunTool`

Asserts a single tool named `agent_run`, confirming the pack produces the family's tool for
an application to receive.

##### AgentKitTools-Agent-Pack-PublishedUnderEveryPolicy: The Run Tool Survives a Read-Only Policy

**Test**: `AgentPack_CreateTools_ReadOnlyPolicy_StillPublishesTheRunTool`

Asserts that a policy whose every grant is read-only still yields `agent_run`. Confirms the family
is never narrowed by the access policy: starting a child agent writes no file, and the policy's
role here is to bound what a child may be granted rather than to permit an action this tool
performs.

What a *child* receives is a separate question, verified at the system level by
`AgentKitTools_SystemComposition_DelegatedAgentWithReadOnlyProfile_ReceivesOnlyReadTools`.

##### AgentKitTools-Agent-Pack-RequiresPolicy: A Null Policy Throws

**Test**: `AgentPack_CreateTools_NullPolicy_ThrowsArgumentNullException`

Error path: a family created without a policy would hand a delegating agent unrestricted
delegation while appearing correctly composed, so the mistake is reported at the line that
made it.

##### AgentKitTools-Agent-Pack-RejectsMalformedRegistration: Missing Constructor Parts Throw

**Test**: `AgentPack_Constructor_MissingParts_ThrowArgumentNullException`

Error path at construction: a null profiles collection, runner or child packs collection
throws. Each is a programming error in the composing application, reported at the line that
made it.

##### AgentKitTools-Agent-Pack-RejectsMalformedRegistration: A Duplicate Profile Name Is Refused

**Test**: `AgentPack_Constructor_DuplicateProfileName_ThrowsArgumentException`

Error path at construction: two profiles carrying one name would make the model's selection
ambiguous, and the tool would silently always choose the first. Detecting it at construction
reports the mistake at the line that made it.

##### AgentKitTools-Agent-Pack-RejectsMalformedRegistration: A Null Entry in a Collection Is Refused

**Test**: `AgentPack_Constructor_NullEntries_ThrowArgumentException`

Error path at construction: a null profile or a null child pack is a programming error in
the composing application and is refused explicitly rather than surfacing later as a null
reference.

##### AgentKitTools-Agent-Pack-RejectsMalformedRegistration: An AgentPack Listed as a Child Pack Is Refused

**Test**: `AgentPack_Constructor_AgentPackAsChildPack_ThrowsArgumentException`

Error path at construction: the family adds itself to every child composition one level
deeper, so listing it as a child pack as well would publish the `agent` prefix twice.

##### AgentKitTools-Agent-Pack-RejectsMalformedRegistration: Two Child Packs Sharing a Prefix Are Refused

**Test**: `AgentPack_Constructor_DuplicateChildPackPrefix_ThrowsArgumentException`

Error path at construction: two packs claiming one family prefix would publish tools the
child cannot tell apart, on the same basis `ToolPackBuilder.Add` enforces, and is refused at
construction so the mistake is reported when the application registers the packs rather than
the first time a model happens to delegate.

##### AgentKitTools-Agent-Pack-ChildToolsSubset: A Profile Naming an Unattached Tool Does Not Conjure It

**Test**: `AgentPack_CreateTools_ProfileNamingAnUnattachedTool_DoesNotConjureIt`

Security control: a profile whose declared tool names include a name no registered pack
publishes contributes nothing for that name. The profile is a filter over what was
published, never a source of tools.

##### AgentKitTools-Agent-Pack-ChildToolsSubset: The Child's Tools Are a Subset of What Was Attached

**Test**: `AgentPack_CreateTools_ChildTools_AreASubsetOfWhatWasAttached`

Security control and normal operation together: the tools the composer returns to a child
appear both in the profile's declared names and in what the registered packs published,
proving the subset property directly on the composer's output.

##### AgentKitTools-Agent-Pack-ChildToolsComposedAfresh: The Child's Tools Are Composed Afresh per Run

**Test**: `AgentPack_CreateTools_ChildTools_AreComposedAfreshPerRun`

The load-bearing isolation scenario for this unit: the stub records each policy it was
asked to build against, and every tool it publishes carries a fresh identity per
`CreateTools` call. The scenario delegates twice and asserts the stub was consulted twice
with a child policy — never with the parent's tool list, and never producing tools of the
parent's identity. A filter over the parent's list would fail this scenario because the
tools would carry the parent's identity rather than a fresh one.

##### AgentKitTools-Agent-Pack-PolicyNarrowingRejected: A Grant Reaching an Unreachable Location Is Refused

**Test**: `AgentPack_CreateTools_ProfileGrantingAnUnreachableLocation_Throws`

Error path: a profile whose grant names a location the parent's policy does not reach throws
at composition, naming the profile, so a delegating agent cannot acquire reach its operator
did not give it.

##### AgentKitTools-Agent-Pack-PolicyNarrowingRejected: Raising the Access Level Is Refused

**Test**: `AgentPack_CreateTools_ProfileRaisingTheAccessLevel_Throws`

Error path: a profile whose grant states a write where the parent holds only a read throws
at composition, naming the profile. A write over a read-only location is a widening whatever
the location.

##### AgentKitTools-Agent-Pack-PolicyNarrowingRejected: Following Links Under a Blocking Parent Is Refused

**Test**: `AgentPack_CreateTools_BlockParentWithFollowProfile_Throws`

Error path: a profile that asks for level 1 (`LinkMode.Follow`) under a confined, level-3 parent throws at composition
with a message naming the security level. A profile can no longer state an unrestricted grant, so the only way left to
ask for the whole machine's reach is a looser security level, and a child may only be as strict as its parent or
stricter. This replaces the scenario for an unrestricted grant under a rooted parent.

##### AgentKitTools-Agent-Pack-PolicyNarrowingRejected: Loosening to Level 2 Under a Blocking Parent Is Refused

**Test**: `AgentPack_CreateTools_BlockParentWithWithinProfile_Throws`

Error path: a profile asking for level 2 under a level-3 parent throws at composition, because a child that followed
links to another granted location would reach what its parent could not.

##### AgentKitTools-Agent-Pack-StricterSecurityOnly: Allowing Hard Links Is Stricter-Only

**Test**: `AgentPack_CreateTools_AllowHardLinks_IsStricterOnly`

A parent that allows hard links and a profile that drops the allowance yields a child that does not allow them; a
parent that does not allow them and a profile that adds the allowance throws at composition.

##### AgentKitTools-Agent-Pack-StricterSecurityOnly: Accepting Reduced Guarantees Is Stricter-Only

**Test**: `AgentPack_CreateTools_AcceptReducedGuarantees_IsStricterOnly`

The same two-direction check for accepting reduced guarantees (a network share, a FAT file system or a file system
not known to be local): dropping it composes and takes effect, adding it is refused.

##### AgentKitTools-Agent-Pack-StricterSecurityOnly: A Level-1 Parent With Grants and No Stricter Level Is Refused

**Test**: `AgentPack_CreateTools_FollowParentWithGrantsAndNoSecurity_Throws`

**Test**: `AgentPack_CreateTools_FollowParentWithGrantsAndFollowSecurity_Throws`

**Test**: `AgentPack_CreateTools_FollowParentWithStricterSecurityAndNoGrants_Throws`

A level-1 parent has no roots. A profile that states grants without a stricter level (or with the same following
level) would be a rooted policy that still follows links, and a profile that states a stricter level without the grants
it is confined to has no roots to be contained by; each throws at composition, the first two with the message
that a profile may only narrow.

##### AgentKitTools-Agent-Pack-PolicyNarrowingRejected: Dropping or Re-Casing a Parent Exclusion Does Not Widen the Child

**Test**: `AgentPack_CreateTools_ProfileDroppingOrChangingTheCaseOfAParentExclusion_StillWithheld`

A theory over a profile whose grant sits at the same location as the parent's but states no deny pattern, and one that
states the parent's pattern in another case. Both compose (no comparison of patterns exists to refuse them), and the
child's access refuses a read in the folder the parent withholds with the protected-pattern wording while an ordinary
file is read: the parent's own patterns apply to every read of the child, so a pattern can be neither dropped nor
replaced. On a case-sensitive file system (Linux) the second row is what a case-incorrect pattern comparison would
have accepted. This replaces the scenario in which dropping an exclusion was refused at composition.

##### AgentKitTools-Agent-Pack-PolicyNarrowingRejected: A Grant Over a Link Leading Outside the Parent Is Refused

**Test**: `AgentPack_CreateTools_ProfileGrantOverLinkLeadingOutsideTheParent_Throws`

A theory over a level-3 and a level-2 parent. A link inside the parent's folder leads to an ungranted folder and is the
profile's grant. Its location is lexically inside the parent, so a comparison of locations accepts it; the composition
probe asks the parent's own access, which refuses the link, and the profile is refused at composition with the message
that a profile may only narrow. Skipped nowhere: a junction on Windows and a symbolic link elsewhere need no privilege.

##### AgentKitTools-Agent-Pack-PolicyNarrowingRejected: A Grant Linked Outside After Composition Is Refused on Each Read

**Test**: `AgentPack_Child_GrantRootLinkedOutsideTheParentAfterComposition_ReadIsRefused`

A theory over levels 3 and 2. The profile's grant location does not exist at composition, so the probe skips it; it then
becomes a link to an ungranted folder and a child is composed. The child's access refuses a read through it with a path
denial, which proves the parent's own per-call check, and not the advisory probe, is what bounds the child.

##### AgentKitTools-Agent-Pack-PolicyNarrowingAccepted: A Narrowing Profile Reaches the Child

**Test**: `AgentPack_CreateTools_ProfileNarrowingTheGrants_IsAcceptedAndReachesTheChild`

Normal operation: a profile whose grants narrow the parent's policy is accepted, and the
stub's recorded policy shows the child's grants come from the profile rather than from the
parent.

##### AgentKitTools-Agent-Pack-PolicyNarrowingAccepted: A Profile Without Grants Inherits the Parent Policy

**Test**: `AgentPack_CreateTools_ProfileWithoutGrants_InheritsTheParentPolicy`

Normal operation: a profile that states no grants leaves the child on the parent's policy
unchanged, so the common case — most children differ from their parent in what they are
told and which tools they hold, not in where they may work — reaches the child without
restatement.

##### AgentKitTools-Agent-Pack-StricterSecurityOnly: A Profile Without Security Inherits the Parent's

**Test**: `AgentPack_CreateTools_ProfileWithoutSecurity_InheritsTheParentSecurity`

Normal operation: under a level-2 parent, a profile stating nothing and a profile narrowing only the grants both
produce a child that reads at level 2, so a child is never looser than its parent by omission.

##### AgentKitTools-Agent-Pack-StricterSecurityOnly: A Stricter Profile Keeps the Parent's Grants

**Test**: `AgentPack_CreateTools_WithinParentWithBlockProfile_ChildBlocksOverTheParentGrants`

Normal operation: a level-2 parent and a profile that states only level 3 give a child at level 3 over the
parent's own grants and anchor, which still permits a read of a plain file in the workspace.

##### AgentKitTools-Agent-Pack-StricterSecurityOnly: A Level-1 Parent Delegates to a Rooted Child

**Test**: `AgentPack_CreateTools_FollowParentWithGrantsAndStricterSecurity_ChildIsRooted`

A theory over levels 3 and 2. A level-1 parent and a profile that states one read-only grant with the stricter level
give a child rooted at that grant at that level, which permits a read inside the grant and refuses one beside it.

##### AgentKitTools-Agent-Pack-ChildProfilesFilteredToReach: Delegating to the Narrower of Two Profiles Succeeds

**Test**: `AgentPack_CreateTools_DelegatingToTheNarrowerOfTwoProfiles_Succeeds`

The scenario the defect made unusable: two profiles are registered under a parent that covers
both — a reviewer read-only inside the workspace and an editor read-write over all of it — and
the run delegates to the narrower one. The scenario asserts the call returns rather than
throwing, and that the stub's recorded child policy permits a read inside the reviewer's
directory while refusing one at the editor's wider location, so the fix is not a widening.

##### AgentKitTools-Agent-Pack-ChildProfilesFilteredToReach: A Grandchild Is Composed at Depth

**Test**: `AgentPack_CreateTools_GrandchildDelegation_Succeeds`

Proves the property holds at every depth rather than only for the first child: the reviewer's
profile admits `agent_run`, the scenario invokes the child's own run tool, and asserts a
grandchild request arrives at depth two on a policy that still refuses the editor's location.
Validating only the delegated-to profile would pass the first delegation and fail here.

##### AgentKitTools-Agent-Pack-ChildProfilesFilteredToReach: A Looser Sibling Draws the Ordinary Refusal

**Test**: `AgentPack_CreateTools_ChildNamingALooserSiblingProfile_IsRefused`

Error path: under a level-2 parent a level-3 reviewer may delegate and a sibling states level 2. The child, at level 3,
can no longer be narrowed by the sibling and receives the unknown-profile refusal naming the profiles it does have. The
absent profile is a fact about the child's own state, stated the way every other refusal in the family is stated.

##### AgentKitTools-Agent-Pack-PolicyNarrowingRejected: A Wider Sibling Reaches Only What the Child Does

**Test**: `AgentPack_CreateTools_ChildNamingAWiderSiblingProfile_ReachesOnlyWhatTheChildDoes`

The reviewer is confined read-only to a folder and may delegate; the editor states a read-write grant over the whole
workspace. The child delegates to the editor, which composes, and the editor's policy can write nowhere, reads inside
the reviewer's folder and cannot read beside it: the wider grant is inert because every decision is also the reviewer
child's.

##### AgentKitTools-Agent-Pack-AccessCap: A Read-Only Cap Rebuilds Inherited Grants Read-Only

**Test**: `AgentPack_CreateTools_ContainedParentWithAccessReadOnly_RebuildsGrantsReadOnly`

A read-write parent with an exclusion and a profile that states only `Access = ReadOnly`. The child's single grant has
the same location and exclusion, is read-only, and nothing is writable.

##### AgentKitTools-Agent-Pack-AccessCap: Read-Write Under a Read-Only Parent Is Refused

**Test**: `AgentPack_CreateTools_ProfileAccessReadWriteUnderReadOnlyParent_Throws`

Error path: a profile asking for read-write access under a policy that cannot write throws at composition with the
message that a profile may only narrow.

##### AgentKitTools-Agent-Pack-UnrestrictedParentChildren: A Level-1 Parent Delegates to a Read-Only Level-1 Child

**Test**: `AgentPack_CreateTools_FollowParentWithAccessReadOnly_ChildIsLevel1ReadOnly`

A level-1 read-write parent and a profile stating only `Access = ReadOnly`: the child still follows links and reads a
file outside the working directory, can write nowhere, and publishes no writing tool.

##### AgentKitTools-Agent-Pack-ChildToolOutputOptIn: A Retaining Child Receives the Readers After Its Tools

**Test**: `AgentPack_CreateTools_ChildToolOutput_ChildReceivesTheReadersAfterItsTools`

Normal operation: with `childToolOutput` supplied, the child receives the one tool its profile
admits followed by `tool_output_read` and `tool_output_search`, and still not the write tool.

##### AgentKitTools-Agent-Pack-ChildToolOutputOptIn: A Tool-Less Profile Stays Tool-Less

**Test**: `AgentPack_CreateTools_ChildToolOutputForAToollessProfile_ChildStaysToolless`

Boundary condition: a profile admitting nothing is composed with no tools at all, readers included.

##### AgentKitTools-Agent-Pack-ChildToolOutputOptIn: The Choice Is Carried to a Grandchild

**Test**: `AgentPack_CreateTools_ChildToolOutput_IsCarriedToAGrandchild`

Normal operation: a child delegating in turn composes a grandchild that also holds the readers.

##### AgentKitTools-Agent-Pack-ChildToolOutputOptIn: Each Child Has Its Own Store

**Test**: `AgentPack_CreateTools_ChildToolOutput_EachChildHasItsOwnStore`

Isolation: with the result ceiling at the retention minimum and a stub output twice that size, an
output retained by the first child is unknown to the second child's reader.

##### AgentKitTools-Agent-Pack-ChildToolOutputOptIn: Without the Option a Child Is Unchanged

**Test**: `AgentPack_CreateTools_ChildTools_AreASubsetOfWhatWasAttached`

Boundary condition: without `childToolOutput` a child receives exactly the admitted tools, with no
readers appended.

##### AgentKitTools-Agent-Pack-ChildToolOutputOptIn: The Constructor That Predates Retention Is Kept

**Test**: `AgentPack_Constructor_WithoutChildToolOutput_KeepsThePreRetentionSignature`

Compatibility: reflection finds the public constructor taking the profiles, the runner, the child
packs and the host capabilities, with the capabilities still defaulting to delegation, so a host
compiled against the earlier release keeps binding. A child composed through the three-argument
call receives exactly its admitted tool, with no readers.

##### AgentKitTools-Agent-Pack-ChildToolOutputMinimumCeiling: A Ceiling Below the Minimum Is Refused at Composition

**Test**: `AgentPack_CreateTools_ChildToolOutputWithResultCeilingBelowMinimum_ThrowsInvalidOperationException`

Error path and boundary condition: with retention for children and a 2-character ceiling,
`CreateTools` throws `InvalidOperationException` naming the 1,000-character minimum and the
ceiling; the same registration without retention for children creates `agent_run` as before.

##### AgentKitTools-Agent-Pack-ChildToolOutputMinimumCeiling: An Over-Long Child Tool Name Is Refused

**Test**: `AgentPack_CreateTools_ChildToolOutputWithOverlongToolName_IsRefused`

Error path: a retaining child admitted a hand-built tool with a 65-character name is not started;
`agent_run` returns a "could not be composed" refusal naming the 64-character limit.

##### AgentKitTools-Agent-Pack-ChildToolOutputMinimumCeiling: A Reserved Child Tool Name Is Refused

**Test**: `AgentPack_CreateTools_ChildToolOutputWithReservedToolName_IsRefused`

Error path: a retaining child admitted `tool_output_read`, published by a child pack claiming the
`tool_output` prefix, is not started; `agent_run` returns a "could not be composed" refusal naming
the reserved prefix.

##### AgentKitTools-Agent-Pack-ChildToolOutputMinimumCeiling: A Duplicate Child Tool Name Is Refused

**Test**: `AgentPack_CreateTools_ChildToolOutputWithDuplicateToolName_IsRefused`

Error path: child packs `notes` and `notes_x` both publish `notes_x_read`; the retaining child
admitted it is not started, and `agent_run` returns a "could not be composed" refusal naming the
tool.
