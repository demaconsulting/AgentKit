### AgentPack

![AgentKit Tools Agent Structure](AgentView.svg)

The `AgentPack` class publishes the agent family as one pack under the `agent` prefix.

#### Purpose

To be the single public attachment point for policy-governed delegation. The pack holds the
profiles and the runner the application registered, records the packs a delegated agent may draw
its tools from, and — at composition — validates every profile's grants and security level against the parent's
policy and constructs the child-composition seam `agent_run` invokes for each delegated run.

The pack is also what makes the family's construction discipline enforceable. Because
`AgentRunTool.Create` is `internal` and this is the pack all attachment goes through, there is no
way for an application to obtain a run tool that was not created here, from the policy the
composition supplied. Because the pack declares the capability the family requires, the
composition can withhold the family from a host that cannot delegate.

#### Data Model

The class is sealed and immutable after construction; it is safe for concurrent use.

| Member | Type | Invariant |
| --------------------------- | --------------------------- | ------------------------------------------------------ |
| `FamilyPrefix` (constant) | `string` | `agent`; leads every tool name it creates |
| `IToolPack.FamilyPrefix` | `string` | Reports the constant above |
| `RequiredCapabilities` | `HostCapabilities` | `Delegation`; the family is gated on it |
| `_profiles` | `List<AgentProfile>` | Immutable snapshot; no duplicate name |
| `_childPacks` | `List<IToolPack>` | Packs, not tools; no `AgentPack`; unique prefixes |
| `_runner` | Host runner delegate | The host's means of starting an agent |
| `_hostCapabilities` | `HostCapabilities` | Applied when composing a child |
| `_childToolOutput` | `ToolOutputOptions?` | Retention options for a child; `null` for none |
| `_depth` | `int` | Depth of the agent this pack is composed for |
| `CreateTools(PathPolicy)` | `IEnumerable<AIFunction>` | Non-null; no null element; exactly the run tool |

The prefix is published both as a constant and through the contract. The constant lets a test or
a composing application name the family without repeating a string literal, and the contract
member is what `ToolPackBuilder` reads. They cannot disagree, because the contract member returns
the constant. The contract member is implemented explicitly so the constant can keep the name the
contract uses; the class is sealed, so the member is not hidden from a derived type.

##### The child-packs collection is packs, not tools

`_childPacks` takes `IToolPack` instances rather than `AIFunction` instances, and that is the
isolation boundary. A pack can be asked to create a fresh set of tools against a different
policy, which is what gives every delegated agent its own per-composition state. There is no
overload taking `AIFunction` instances, because the only tool list a caller could pass is the
parent's, and the only thing this family could do with it is filter it — which is how a
sub-agent's twelve-item checklist ends up replacing its parent's sixty-eight-item list.

The pack must not appear in its own `_childPacks`. A delegated agent is given the family
automatically, one level deeper, whenever its profile admits `agent_run`; listing it as well
would publish the `agent` prefix twice.

#### Key Methods

##### AgentPack(profiles, runner, childPacks, hostCapabilities)

The original public constructor, kept with exactly the signature it had before retention existed.
Registers the profiles and packs the application supplies, at the root depth of zero, for
delegated agents that do not retain large tool outputs.

**Preconditions:** `profiles`, `runner` and `childPacks` are non-null; `profiles` contains no
null entry and no duplicate name; `childPacks` contains no null entry, no `AgentPack`, and no two
packs claiming one family prefix. `hostCapabilities` defaults to `HostCapabilities.Delegation` so
a child whose profile admits `agent_run` can delegate in turn; a host whose children may also
see, for example, passes `HostCapabilities.Delegation | HostCapabilities.Vision`.

**Algorithm:** delegates to the overload below with `childToolOutput: null`.

**Postconditions:** the pack is immutable, ready to be added to a `ToolPackBuilder`, and can be
added any number of times.

##### AgentPack(profiles, runner, childPacks, hostCapabilities, childToolOutput)

The public constructor for delegated agents that retain large tool outputs. Its preconditions on
`profiles`, `runner`, `childPacks` and `hostCapabilities` are those of the original constructor.
`childToolOutput` may be `null`, which composes children without retention; when supplied, every
delegated agent holding at least one tool is composed with retention of large tool outputs using
those options, and the policy later given to `CreateTools` must have a result ceiling of at least
`ToolOutputSpill.MinimumResultCharacters`, because every child inherits it.

**Algorithm:** delegates to the private depth-aware constructor with `depth: 0`.

**Postconditions:** as for the original constructor.

**Rationale:** this is an overload rather than an optional parameter appended to the original
constructor, because appending a parameter would remove the original signature from the compiled
assembly and a host built against the earlier release would no longer bind. None of its
parameters is optional, so no call is ambiguous: a call of three or four arguments binds the
original constructor, and a call of five binds this one.

##### private AgentPack(..., ToolOutputOptions? childToolOutput, int depth)

The private depth-aware constructor. Called only by `ComposeChild`, one level deeper than the
composing pack. Depth is private because a public depth parameter would let a composing
application reset the ceiling by starting a nested agent at zero, which is exactly the budget the
family exists to keep.

**Algorithm:** validates the arguments, materializes `profiles` and `childPacks` into internal
lists — a lazily evaluated sequence could yield a different set each time it was enumerated,
which would make a child's composition unrepeatable — validates the materialized collections, and
captures `runner`, `hostCapabilities`, `childToolOutput` and `depth`.

##### RequiredCapabilities

Reports `HostCapabilities.Delegation`. The family starts a second agent, which only the
application can do, so the composition withholds the family from a host that has not declared it
can delegate. Because the builder gates before it asks a pack for its tools, a non-delegating
host never even causes `CreateTools` to run — the family is withheld rather than offered and
refused.

##### CreateTools(PathPolicy policy)

Creates the family's tools, governed by the supplied access policy.

**Preconditions:** `policy` is non-null; it is the policy the composition was built with.

**Algorithm:** validates `policy`; when `_childToolOutput` is set, rejects a policy whose
`Limits.MaxResultCharacters` is below `ToolOutputSpill.MinimumResultCharacters` with
`InvalidOperationException` — every child inherits the policy's limits, so checking here reports
the mistake once, at the application's composition, for every depth, rather than as an exception
in the middle of a run when a child is composed; iterates the registered profiles and runs
`ValidateNarrowing` against each so a profile that cannot narrow, or whose grant the policy does not let a child reach,
fails at composition rather than at run
time; then returns `AgentRunTool.Create` of `policy`, the profile list, the runner, a
`ChildToolComposer` closure over `this` and the policy, and `_depth`.

**Postconditions:** exactly the run tool, non-null, named `agent_`-prefixed and governed by the
supplied policy. Called once per `ToolPackBuilder.Build`, and only for a host that provides the
Delegation capability.

**This pack does not filter on the policy.** `agent_run` writes no file, so the family holds no
tool a policy permitting no writing could prevent from succeeding, and the run tool is published
under every policy. The policy's role here is to bound what a child may be granted, which is a
different question from whether this tool can act. What a *child* is offered is a separate matter,
handled in `ComposeChild`.

##### private ComposeChild(PathPolicy policy, AgentProfile profile)

The `ChildToolComposer` implementation; the whole isolation mechanism.

**Algorithm:** builds the child's policy from `Narrow`, constructs a fresh
`ToolPackBuilder` on that policy under `_hostCapabilities`, adds every pack in `_childPacks` to
it, adds a new `AgentPack` one depth deeper — carrying the runner, the child packs, the host
capabilities, the child retention options and the profiles `Reachable` reports for the child's own
policy, so a child whose profile admits `agent_run` can delegate in turn and a grandchild retains as
its parent does — calls `Build`, and filters the composed tools by the profile's declared names.
When `_childToolOutput` is set and the filtered list is non-empty, it returns
`ToolOutputSpill.Apply(filtered, childPolicy.Limits, _childToolOutput)` and rethrows any
`ArgumentException` from it as `InvalidOperationException`; otherwise the filtered list. The
child's own builder runs without retention, so only this composition sees a list retention cannot
be composed over: a hand-built function from a registered pack with a name longer than
`ToolName.MaxLength`, a child pack publishing under the reserved `tool_output` prefix, or one name
published twice by child packs with overlapping prefixes. `AgentRunTool` turns the exception into a
"could not be composed" refusal rather than ending the agent's turn. Only the `Apply` call is
guarded, so an `ArgumentException` from building the child's policy or its tools is not converted.
The result ceiling needs no check here: `CreateTools` already checked the limits the child
inherits.

**Retention is applied after the filter.** The readers are infrastructure for the tools a child
holds rather than a capability a profile grants, so a retaining child can always read what it
retained without its profile naming them. A child holding no tools produces nothing to read back,
so a tool-less profile stays tool-less. Each child gets its own store, exactly as it gets its own
task list.

**Every tool here is new.** The packs are asked for tools again rather than reusing the parent's,
so each child gets its own per-composition state. The parent's tools are not consulted, filtered,
or in scope.

**Policy-derived publication reaches a child automatically, and this is emergent rather than
arranged.** The builder above is constructed over the *child's* policy, so a profile whose grants
are all read-only yields a child whose text-file and file families publish only their non-writing
tools — with no change here and none in those packs. This is the property that makes a read-only
reader child genuinely read-only in what it is offered, not merely in what it is permitted.

**A profile naming a suppressed tool is not an error.** The profile's declared names are applied as
a filter over what the child's composition published — the profile is a filter, never a source of
tools — so a name the child's own policy suppressed yields absence, exactly as a name no attached
pack publishes yields absence. An application that lists `text_file_write` in a read-only reader
profile therefore gets a working reader rather than a composition failure.

##### private Reachable(PathPolicy policy)

Selects the registered profiles a child holding `policy` could still delegate to: those `policy` can still be narrowed
by (`Narrows`). A child holds a narrower policy by design, so a sibling profile it no longer fits (for example one
stating a looser security level) is not a configuration error — the application's own composition already judged every
profile against the policy the application configured — and is simply absent from the child. A model naming one of the
others receives the ordinary unknown-profile refusal from `AgentRunTool`. Reach is not part of this filter: a sibling
whose grants lie wider than the child is still offered, and is inert, because every read it makes is also decided by the
child's policy.

Filtering here, rather than validating only the delegated-to profile, is what keeps the property
at every depth. A child carrying the full registration would raise the same failure the
moment it composed a grandchild, because its pack would re-judge every sibling against the
narrowed policy it holds.

##### private Narrow(PathPolicy policy, AgentProfile profile)

The child's policy: `policy.Narrowed(profile.Grants, profile.Security, profile.Access)`. It returns the parent's policy
unchanged when the profile states nothing that differs; otherwise a policy whose parent is `policy`, so that every
decision the child makes is also the parent's decision (see `PathPolicy.Narrowed` and `PathAccess`). The working
directory and limits are inherited because a child that resolved relative paths differently from its parent would
misread every path the parent passed it in a task. The level is inherited for the same reason in the other direction: a
child reading under a looser level than its parent would be a route around it. Throws `ArgumentException` for a profile
that does not fit.

##### private ValidateNarrowing(PathPolicy policy, AgentProfile profile)

Enforces "grants, security level and access may only narrow" at the application's own composition, in two parts. The
shape is whatever `Narrow` accepts: the level at least as strict as the parent's, grants and a contained level together
under a parent with no roots, and no write cap where the parent cannot write; a failure is rethrown as
`InvalidOperationException` naming the profile. Reach is **not computed**: no grant location is compared with the
parent's, because that comparison is the second implementation of containment (lexical, case-incorrect, blind to links)
the design removes. What a child may open is decided on each call by its own policy and its parents', each on the file
the file system opened, so a grant outside the parent, or leading outside it through a link, can only be inert.

To keep the contract that a configuration mistake is reported where it was made, the application's own composition
(depth 0) also runs `ProbeGrants`. This probe is advisory and is not the security check.

##### private ProbeGrants(PathPolicy policy, AgentProfile profile)

For each grant of the profile whose location exists, asks the parent's own `PathAccess` (`policy.Open()`) to open that
location, and, for a read-write grant, asks `TryResolveWrite`. A refusal of the path itself (outside, through a link the
level refuses, withheld by a pattern, a write where only a read is held) is rethrown as `InvalidOperationException`
naming the profile and carrying the refusal text; a folder is reported as "not a file" once every confinement check has
passed, which is a pass. A location that does not exist yet is skipped, because it is not granted until it exists.
Deeper levels skip the probe; the per-call decision still bounds them.

##### private Narrows(PathPolicy policy, AgentProfile profile)

Reports whether `Narrow` accepts the profile, for the child-level filter in `Reachable`; `ValidateNarrowing` rejects
with the same test, so the two cannot disagree about what "narrower" means. A profile stating nothing narrows
vacuously: it inherits the policy it is judged against. Otherwise `PathPolicy.Narrowed` applies:

1. The profile's level (or the parent's, when it states none) must be at least as strict as the parent's
   (`PathSecurity.IsAtLeastAsStrictAs`): level 3 under level 2 or 1 and level 2 under level 1 narrow; level 2 or 1 under
   level 3, or setting `AllowHardLinks` or `AcceptReducedGuarantees` where the parent does not, widen.
2. Under a parent with no roots (level 1, `PathPolicy.Unrestricted`), grants and a contained level go together: a
   profile that states grants must state a contained level to confine them, and a profile that states a contained
   level must state the grants it is confined to, because there is no root to inherit. A profile that states neither
   inherits level 1.
3. `Access = ReadWrite` is refused where the parent cannot write. `Access = ReadOnly` caps the whole child: inherited
   and stated grants are rebuilt read-only, and a level-1 parent yields a level-1 read-only child.

#### Error Handling

`ArgumentNullException` is raised for a null `profiles`, `runner` or `childPacks`.
`ArgumentException` is raised for a null profile, a duplicate profile name, a null child pack,
an `AgentPack` listed as a child pack, or two child packs sharing a family prefix. Each is a
programming error in the composing application, reported at the line that made it.

`ArgumentNullException` is also raised in `CreateTools` for a null policy — the same failure the
run tool's factory would raise, checked here as well so the failure names the composing
application's mistake at the line that made it.

`InvalidOperationException` is raised in `CreateTools` when a registered profile cannot narrow the parent's policy (a
looser security level, a write cap where the parent cannot write, grants without a stricter level or a stricter level
without grants under a level-1 parent), or when, at the application's own composition, a grant location that exists is
refused by the parent's own access (see `ProbeGrants`). Its message names the profile so the developer knows which one
to fix and states the rule: grants, security level and access may only narrow. The exception belongs to the
application's own composition; a child never raises it over a sibling profile, because a child carries only the
profiles its own policy can still be narrowed by.

`InvalidOperationException` is also raised in `CreateTools` when retention options for children
were supplied and the policy's result ceiling is below `ToolOutputSpill.MinimumResultCharacters`.
Its message names the minimum and the ceiling. Every child inherits the ceiling, so no child
composition can meet it later.

The pack's own methods are not reachable from a model's tool call; `ComposeChild`, called by
`agent_run` when a model delegates, is. When retention options for children were supplied and
`ToolOutputSpill.Apply` cannot compose retention over a child's admitted tools — a name longer
than 64 characters, a name under the reserved `tool_output` prefix, or a name two child packs both
publish — `ComposeChild` rethrows its `ArgumentException` as `InvalidOperationException`, and
`AgentRunTool` returns it to the model as a "could not be composed" refusal without starting the
child. Only that `Apply` call is converted: an exception raised earlier, while the child's policy
or tool list is built, propagates as raised, and `AgentRunTool` turns it into a refusal only when
it is an `InvalidOperationException`. A result ceiling below the minimum never reaches this path,
because `CreateTools` rejects it when the application composes the pack.

#### Dependencies

`IToolPack`, `HostCapabilities`, `PathPolicy`, `PathRule`, `PathSecurity`, `AccessLevel`, `ToolPackBuilder`, `ToolName`,
`ToolLimits`, `ToolOutputOptions` and `ToolOutputSpill` from AgentKitCore (`PathPolicy.Narrowed` derives each child's
policy, and `PathPolicy.Open` and `PathAccess` answer the composition probe). `AgentProfile`, `ChildAgentRequest`,
`AgentRunTool` and `ChildToolComposer` from this subsystem. `AIFunction` from `Microsoft.Extensions.AI.Abstractions`, as
the type the created tools take. The file-scope library is not used directly: the link mode is part of the narrowing
rules inside `PathPolicy`.

#### Callers

An application constructs an `AgentPack` and adds it to a `ToolPackBuilder`; the builder then
calls `CreateTools`, but only for a host that declared the Delegation capability. `ComposeChild`
calls the private depth-aware constructor when a child is composed. Nothing else in this package
calls the unit.
