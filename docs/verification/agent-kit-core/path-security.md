## PathSecurity Unit Verification Design

This document describes the unit-level verification strategy for the `PathSecurity` record and for the way a
`PathPolicy` carries it, including the `PathPolicy.Unrestricted` factory that creates the one policy at level 1.

### Verification Approach

`PathSecurity` holds three settings: the `LinkMode` that chooses the level (`Block` is level 3 and the default,
`Within` is level 2, `Follow` is level 1), `AllowHardLinks` and `AcceptReducedGuarantees`. It does no file system work
itself, so it is verified by unit tests that construct the record and the policy and assert what they report. The
containment the settings produce is verified in *PathAccess Unit Verification Design*, where the settings meet a real
file system.

The suite verifies four properties:

- **Default**: a record built with no arguments, `PathSecurity.Default`, and the security of a policy built without one
  are all level 3 with neither opt-in. The default must be the strictest setting, because every host that states
  nothing inherits it.
- **Levels carried by the policy**: a rooted policy reports exactly the security it was built with, and the
  `PathPolicy.Unrestricted` factory reports level 1 with one rootless grant that keeps the access level, the deny
  patterns and the limits it was given.
- **Level 1 has no roots**: `LinkMode.Follow` together with grants, or with no grants, is refused at construction with a
  message that names `PathPolicy.Unrestricted`, so a host cannot request following links under a boundary that cannot
  hold. The factory itself refuses a missing working directory and an empty deny pattern.
- **Stricter only**: `IsAtLeastAsStrictAs` is verified as a table over the level and both opt-ins, so the order level 3
  over level 2 over level 1, and each opt-in being looser than its absence, is pinned row by row. This is the
  comparison a child policy is held to when a sub-agent narrows its parent (see *AgentPack Unit Verification Design*).

The scenarios assert values the record and policy report and the messages a refusal carries; none depends on the
spelling of the host's temporary directory. `Unrestricted` is a `PathPolicy` factory, but its level-1 behavior is the
subject of this unit's third property and its tests live in `PathSecurityTests.cs`, which is why they are listed here
and the rest of `PathPolicy` is listed in *PathPolicy Unit Verification Design*.

Unit tests reside in `PathSecurityTests.cs` within the `DemaConsulting.AgentKit.Core.Tests` project.

### Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **File system**: A scratch directory per test, created through `ScratchDirectory` from FileScope, used only to give a
  grant an existing root; no file is read
- **Mocking**: None
- **Isolation**: Each test constructs its own record, policy and scratch directory; no state is shared
- **Platform notes**: Nothing here depends on the operating system or on the machine being able to create links; the
  link-dependent scenarios are in *PathAccess Unit Verification Design*

### Acceptance Criteria

A unit test run passes when all nine scenarios below pass without error or exception beyond those explicitly asserted
(four of them are theories whose rows each pass). A default that is not level 3 with no opt-in, a level not carried by
the policy as stated, a level-1 setting accepted together with grants, a refusal that does not name the factory that
creates level 1, a looser setting reported as at least as strict, a stricter setting reported as looser, a missing
security or comparison argument accepted, or a level-1 policy that does not keep its access level, deny patterns and
limits constitutes a failure.

### Test Scenarios

#### AgentKitCore-PathSecurity-Default: The Default Is Level 3 With No Opt-In

**Test**: `PathSecurity_Default_IsLevel3WithNoOptIn`

Reads `PathSecurity.Default` and a freshly constructed record and asserts both are `LinkMode.Block` with hard links and
reduced guarantees refused, and that the two are equal by value.

#### AgentKitCore-PathSecurity-Default: A Policy Built Without Security Is Level 3

**Test**: `PathSecurity_Policy_NoSecurityStated_IsTheDefault`

Builds a policy with the constructor that takes no limits and the one that takes limits but no security, and asserts
each reports `PathSecurity.Default`. Verifies that existing hosts, which state no level, get the strictest one.

#### AgentKitCore-PathSecurity-Levels: A Rooted Policy Carries the Level It Was Given

**Test**: `PathSecurity_Policy_ContainedLevels_AreCarriedByThePolicy`

A theory over `Block` and `Within`. Builds a rooted policy with the level and `AllowHardLinks` set and asserts the
policy reports the very same security instance.

#### AgentKitCore-PathSecurity-Levels: A Level-1 Policy Carries Its Access, Patterns and Limits

**Test**: `PathSecurity_Unrestricted_CarriesAccessPatternsAndLimits`

A theory over `ReadOnly` and `ReadWrite`. Creates the policy through `PathPolicy.Unrestricted` with a `*.key` deny
pattern and custom limits and asserts it follows links, has exactly one grant with no root carrying the requested
access level and pattern, reports the supplied limits, reports a writable location only for read-write, grants the
working directory, and refuses a read of a file matching the pattern. Verifies that the single level-1 grant is
permission and filtering only, never a boundary.

#### AgentKitCore-PathSecurity-Level1HasNoRoots: Following Links Together With Roots Is Refused

**Test**: `PathSecurity_Policy_FollowWithRoots_IsRefusedAndNamesTheFactory`

A theory over a policy with a grant and one with none. Builds the policy with `LinkMode.Follow` and asserts an
`ArgumentException` whose message contains `PathPolicy.Unrestricted`, so the refusal states how to resolve it.

#### AgentKitCore-PathSecurity-Level1HasNoRoots: The Unrestricted Factory Applies Defaults and Guards

**Test**: `PathSecurity_Unrestricted_DefaultsAndGuards`

Creates a level-1 policy without limits and asserts it carries `ToolLimits.Default`; asserts an empty working
directory and an empty deny pattern are refused at construction rather than yielding a policy that behaves unexpectedly.

#### AgentKitCore-PathSecurity-Default: A Missing Security Is a Programming Error

**Test**: `PathSecurity_Policy_NullSecurity_ThrowsArgumentNullException`

Passes `null` for the security of a rooted policy and asserts an `ArgumentNullException`: a policy cannot be built
without a level.

#### AgentKitCore-PathSecurity-StricterOnly: The Strictness Order Is Level, Then Each Opt-In

**Test**: `PathSecurity_IsAtLeastAsStrictAs_ComparesLevelAndOptIns`

A theory of sixteen rows over the level and both opt-ins. Level 3 is at least as strict as every level, level 2 as
level 2 and level 1, and level 1 only as itself. A setting that allows hard links, or accepts reduced guarantees, is not
at least as strict as one that does not, and is when the other does; a row that is stricter in one setting and looser
in another is not at least as strict. This is the boundary condition table for the comparison a child policy is held
to.

#### AgentKitCore-PathSecurity-StricterOnly: Comparing With Nothing Is a Programming Error

**Test**: `PathSecurity_IsAtLeastAsStrictAs_NullOther_ThrowsArgumentNullException`

Asserts `IsAtLeastAsStrictAs(null)` throws `ArgumentNullException`.
