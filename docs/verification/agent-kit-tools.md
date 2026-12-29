# System Verification Design

This document describes the system-level verification strategy for the AgentKit Tools.

## Verification Approach

The AgentKit Tools system is verified through system-level integration tests that exercise the
package as a whole from the perspective of a consumer. Tests compose the package through its
public integration surface — the AgentKitCore pack contract — and assert on observable outputs,
without relying on knowledge of internal implementation details. No mocking or stubbing is
required at the system level.

The system under verification at this stage is the package's integration surface: the promise that
its tool families are composed through the AgentKitCore `ToolPackBuilder` under one access policy,
that a composition to which no family has been attached is well defined and contributes no tools,
and that attaching a family contributes exactly that family's tools — or, where the family declares
a host capability, contributes them only when the host provides it. The first such family, the
TextFile family, has its own subsystem and unit verification; see *TextFile Subsystem Verification
Design*. The File family and the Markdown family each likewise have their own subsystem and unit
verification; see *File Subsystem Verification Design* and *Markdown Subsystem Verification Design*.
The Image family is verified with the AgentKitToolsVisual package that ships it; see
*AgentKitToolsVisual System Verification Design*. The Todo family and the Agent family — the latter
gated on the Delegation capability — likewise have their own; see *Todo Subsystem Verification Design* and
*Agent Subsystem Verification Design*. The Memory family likewise has its own; see *Memory
Subsystem Verification Design*. The families introduced in subsequent increments are
verified the same way.

One scenario at this level is genuinely cross-family rather than compositional: a delegated agent
keeping a task list separate from its parent's spans the Agent and Todo subsystems, so it cannot be
verified from inside either one without making one subsystem's tests depend on the other's units.
It is therefore verified here.

The read tools of the TextFile, Markdown and File families confine what they open through the policy's security level,
so that a link is judged by the file system and not by the text of the path. That property belongs to each read tool's
own unit verification (the `...LinkConfinement` scenarios and the link tests that name the real test methods), and the
family-level scenarios show only that the composed tool list reaches it; see *TextFileReadTool Unit Verification
Design*, *TextFileSearchTool Unit Verification Design*, *TextFileCopyLinesTool Unit Verification Design*,
*MarkdownOutlineTool Unit Verification Design* and *FileListTool Unit Verification Design*, and, for how a
sub-agent's security level may only be stricter than its parent's, *AgentPack Unit Verification Design*. The write
tools are decided lexically in this release.

System tests reside in `AgentKitToolsTests.cs` within the
`DemaConsulting.AgentKit.Tools.Tests` project.

## Test Environment

- **Framework**: xUnit v3 running under the .NET SDK
- **Execution**: `dotnet test` invoked by `build.ps1` and the CI pipeline
- **Dependencies**: No external services, databases, or network access required
- **File system**: No file system access is required; the composition baseline is exercised
  entirely in memory
- **Isolation**: Each test method constructs its own policy and builder; no state is shared
  between tests

## External Interface Simulation

No external interface is simulated at the system level. The composition scenarios run against the
in-memory AgentKitCore pack contract, so there is nothing to substitute. The file-system interface
the TextFile family exercises is not simulated either: its subsystem and unit tests use a real
temporary directory tree, because path containment is a security control and a simulated file
system would prove only that the simulation was written consistently.

## System-Level Test Scenarios

### Composition: An Empty Builder Contributes No Tools

**Test**: `AgentKitTools_SystemComposition_EmptyBuilder_ContributesNoTools`

Verifies that the package composes through the AgentKitCore pack contract and that a composition to
which no family has been attached contributes no tools. Constructs a real access policy from
`PathPolicy.Unrestricted`, builds a `ToolPackBuilder` governed by that policy without adding any family,
and asserts the resulting tool list is empty. Confirms the integration surface is well defined
before any family is added and that the package is a peer composed like any other AgentKit pack.

### Composition: The TextFile Family Is Contributed to a Composition

**Test**: `AgentKitTools_SystemComposition_TextFilePack_ContributesTheTextFileFamily`

Verifies that attaching the TextFile pack contributes that family's tools to a composition, under
the one family prefix the pack claims. Constructs a real access policy that permits writing, adds
`TextFilePack` to a
`ToolPackBuilder` governed by it, and asserts the composed list is exactly `text_file_search`,
`text_file_read`, `text_file_create`, `text_file_write`, `text_file_replace`,
`text_file_cut_lines`,
`text_file_copy_lines` and `text_file_paste_lines` — the whole family of eight, which is what a
write-permitting policy publishes. Confirms at the system level that a family is
attached as
one pack rather than tool by tool, and that the package now contributes a capability rather than
only a composition baseline.

### Composition: The File Family Is Contributed to a Composition

**Test**: `AgentKitTools_SystemComposition_FilePack_ContributesTheFileFamily`

Verifies that attaching the File pack contributes that family's tools to a composition, under
the one family prefix the pack claims. Constructs a real access policy that permits writing, adds
`FilePack` to a
`ToolPackBuilder` governed by it, and asserts the composed list is exactly `file_list`,
`file_copy`, `file_move`, `file_delete`, `file_create_directory`, `file_move_directory` and
`file_delete_directory` — the whole family of seven, which is what a
write-permitting policy publishes.

### Composition: The Markdown Family Is Contributed to a Composition

**Test**: `AgentKitTools_SystemComposition_MarkdownPack_ContributesTheMarkdownFamily`

Verifies that attaching the Markdown pack contributes that family's tools to a composition,
under the one family prefix the pack claims. Constructs a real access policy, adds
`MarkdownPack` to a `ToolPackBuilder` governed by it, and asserts the composed list is exactly
`markdown_outline`.

### Composition: The Todo Family Is Contributed to a Composition

**Test**: `AgentKitTools_SystemComposition_TodoPack_ContributesTheTodoFamily`

Verifies that attaching the Todo pack contributes that family's tools to a composition, under the
one family prefix the pack claims. Constructs a real access policy, adds `TodoPack` to a
`ToolPackBuilder` governed by it, and asserts the composed list is exactly `todo_list`, `todo_set`
and `todo_remove`.

### Composition: The Memory Family Is Contributed to a Composition

**Test**: `AgentKitTools_SystemComposition_MemoryPack_ContributesTheMemoryFamily`

Verifies that attaching the Memory pack contributes that family's tools to a composition, under the
one family prefix the pack claims. Constructs a real access policy and a deterministic offline
embedding generator, adds `MemoryPack` to a `ToolPackBuilder` governed by that policy, and asserts
the composed list is exactly `memory_file`, `memory_recall`, `memory_update`, `memory_revise` and
`memory_forget`. No real embedding backend is involved: the family is composable without one being
reachable, and which backend an application chose is invisible to this package.

### Composition: The Agent Family Is Contributed to a Delegating Host

**Test**: `AgentKitTools_SystemComposition_AgentPack_ContributesTheAgentFamily`

Verifies that attaching the Agent pack to a host that declares the Delegation capability
contributes that family's tools, under the one family prefix the pack claims. Constructs a real
access policy, declares Delegation on a `ToolPackBuilder`, adds an `AgentPack` carrying no profiles
and a runner that answers immediately, and asserts the composed list is exactly `agent_run`.

### Composition: The Agent Family Is Withheld From a Non-Delegating Host

**Test**: `AgentKitTools_SystemComposition_AgentPackWithoutDelegation_ContributesNoTools`

Verifies that attaching the Agent pack to a host that declares no capability contributes no tools.
Confirms at the system level that an application that cannot start a second agent is never offered
a tool whose every use would fail.

### Cross-Family: A Delegated Agent Keeps Its Own Task List

**Test**: `AgentKitTools_SystemComposition_DelegatedAgent_KeepsItsOwnTaskList`

Verifies the one property that spans two families and therefore belongs at the system level: a
delegated agent's task list is its own. Composes a parent carrying both the Todo family and the
Agent family, registers a child profile admitting `todo_list` and `todo_set`, has the parent record
one step of its own, then delegates to a runner that writes two steps into the list it was handed
and reads that list back. Asserts on **both** stores — the parent's list holds exactly its own one
step and the child's holds exactly its own two.

This is a regression test rather than a feature test. Two separate ways of composing a child were
tried while the families were being spiked, and both routed a sub-agent's task list straight into
its parent's: capturing the parent's store while building the child's tools, and filtering a
parent-bound tool list at the `agent_run` call site. Both stores are asserted because a test that
checked only the parent would pass against a composition that gave the child no list at all, and a
test that checked only the child would pass against one where both wrote into the parent's.

### Composition: A Read-Only Policy Withholds the Write-Performing Tools

**Test**: `AgentKitTools_SystemComposition_ReadOnlyPolicy_PublishesOnlyTheToolsThePolicyCanPermit`

Verifies the system-level statement of policy-derived publication: the pack declares what tools
exist, the policy decides which writes are possible, and the tools that can only write are
withheld. Composes
all six families over one policy whose only grant is read-only, declaring both Vision and
Delegation so that nothing is withheld by the capability gate and the policy is the only filter in
play. Asserts the composed list is exactly fourteen tools, in pack-add order: `text_file_search`,
`text_file_read`, `text_file_copy_lines`, `file_list`, `markdown_outline`, `memory_file`,
`memory_recall`, `memory_update`, `memory_revise`, `memory_forget`, `todo_list`, `todo_set`,
`todo_remove` and `agent_run`.

The eleven write-performing tools — five in the TextFile family, six in the File family — are
absent. The exact ordered list is asserted rather than set membership, because both which tools
survive and the order a model sees them in are observable and part of the contract. The scenario
is deliberately run over a read-only grant rather than over an empty grant set: under a read-only
grant every surviving tool can genuinely succeed, which a policy granting nothing would not
support, since the survivors would then refuse every path.

### Composition: A Read-Only Workspace With a Writable Session Publishes Every Tool

**Test**: `AgentKitTools_SystemComposition_ReadOnlyWorkspaceWithWritableSession_PublishesEveryTool`

Verifies that the write question is asked of the whole policy rather than of the location relative
names anchor to. Composes the same six families over a policy granting the workspace read-only
and a separate session location read-write, and asserts the composed list is exactly twenty-five
tools in pack-add order — every tool of every family.

This is the scenario the plausible wrong rule breaks. Had the question been "is the working
directory writable", this composition would lose all eleven write-performing tools even though
writing is genuinely possible, and the common read-wide, write-narrow arrangement would be left
unable to edit anything.

### Cross-Family: A Delegated Agent With a Read-Only Profile Receives Only Read Tools

**Test**: `AgentKitTools_SystemComposition_DelegatedAgentWithReadOnlyProfile_ReceivesOnlyReadTools`

Verifies that policy-derived publication reaches a delegated child automatically, and that a write
tool a profile names is simply absent rather than an error. Composes a read-write parent carrying
the TextFile and File families and the Agent family, registers a child profile that narrows the
same root to read-only and whose allow-list names `text_file_search`, `text_file_read`,
`text_file_write` and `file_list`, then delegates to a runner that captures what it was handed.
Asserts the parent holds `text_file_write`, and that the child received exactly
`text_file_search`, `text_file_read` and `file_list`.

The profile deliberately names a write tool the child's own policy suppresses. A profile naming
only read tools would pass whether or not suppression reached the child, so it would verify
nothing. The two properties proven together are that a child is composed through a fresh builder
over its own narrowed policy — so the file families filter for it with no change to the Agent
family — and that the allow-list is a filter over what was published rather than a source of tools,
so a named-but-suppressed tool yields absence rather than a composition failure.

### Large Tool Outputs: Oversized Built-In Results Are Retained

**Test**: `AgentKitTools_SystemComposition_WithToolOutputSpill_OversizedBuiltInResultsAreRetained`

Composes the TextFile, File and Markdown families with retention of large outputs over a workspace
of two hundred notes and a 1,000-character ceiling, the retention minimum. Asserts a full listing
and a broad search are each answered with a preview naming its own reference, that reading a long
file with `text_file_read` is still refused — its source is already pageable — and that searching
the retained search result finds the last note's match.

### Large Tool Outputs: A Delegated Agent's Oversized Answer Is Retained by the Parent

**Test**: `AgentKitTools_SystemComposition_DelegatedAgentOversizedAnswer_IsRetainedByTheParent`

Composes a retaining parent with the Agent family at the 1,000-character retention minimum, passing
`childToolOutput` so children retain too, and a runner answering three hundred lines. Asserts the
parent's `agent_run` result is a preview, the last line reads back exactly, and the child was
handed its admitted tool followed by the two readers.

### Path Denials: No Family Discloses a Host Absolute Path

**Test**: `AgentKitTools_PathDenials_DiscloseNoHostAbsolutePath`

Composes the text file and file families over a read-only working directory and asks
`text_file_read`, `text_file_search` and `file_list` each for a location beside it, reached with
`../outside`. Asserts every result is a `PathNotPermitted` denial that names the working directory
as `. (read-only)` and contains neither the working directory's absolute location nor the temporary
base directory.

### Dependencies: The Tools Assembly References No Imaging Library

**Test**: `AgentKitTools_Dependencies_ToolsAssembly_ReferencesNoImagingLibrary`

Reads the reference table of the built Tools assembly — the table the runtime loads from — and
asserts it names the AgentKitCore assembly and no assembly whose name begins with
`DemaConsulting.CanvasNet`. Confirms that an application composing only this package's families
takes on no imaging dependency; the image family and its imaging library ship in the
AgentKitToolsVisual package.

## Acceptance Criteria

A system-level test run passes when the scenarios above pass without error or exception beyond those explicitly
asserted. Any unexpected exception, a non-empty tool list from an empty composition, a family that does not contribute
its tools when attached, a family contributed to a host that did not declare the capability it requires, a delegated
agent's writes appearing in its parent's task list, an oversized listing, search, outline or delegated answer neither
refused nor retained, a path denial disclosing a host absolute path, an imaging library among the Tools assembly's
references, or a failure to compose through the AgentKitCore pack contract constitutes a failure.
