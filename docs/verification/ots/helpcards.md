## HelpCards Verification

This document provides the verification evidence for the `HelpCards` OTS software item.

### Required Functionality

`HelpCards` is the engine of the help cards the CanvasNet Viewer carries, and the diagram help tool serves those cards
through it: it must produce from a catalog a view without every card that carries one of a given set of tags, in which
a hidden card is neither found nor listed; find a card by its id or an alias, matched case-insensitively, and report
when no card matches; and render a card as Markdown with its title, summary, body, the cards below it and the full
source of each of its examples, and the index of the top-level cards with their summaries.

### Verification Approach

Like the other runtime library dependencies, this OTS item has no self-validation command. Per `software-items.md`, an
OTS library is verified through integration tests proving the required functionality works, so the evidence is
AgentKit's own tests: each exercises the library through the diagram help tool, invoked the way a runtime invokes it,
over the real CanvasNet catalog filtered as a pack filters it. The expected text is taken from the catalog itself — a
card's title, summary and example sources, the summaries of the top-level cards — rather than from strings copied from
one release of the cards, so the scenarios observe what the engine does with the cards rather than what the cards say.
These tests run on every platform with no platform filter, so a single-OS run satisfies them.

### Test Scenarios

#### DiagramHelpTool_Help_NoTopic_ReturnsTheIndexOfTopLevelTopics

**Scenario**: The help tool of a pack offering every language is called with no topic.

**Expected**: One line for each top-level card of the filtered catalog, starting with its id and ending with its
summary; no line for a card below the top level, for a card written for the application, or for a format the pack does
not offer.

**Requirement coverage**: `AgentKit-OTS-HelpCards-TagFilter`, `AgentKit-OTS-HelpCards-Render`.

#### DiagramHelpTool_Help_Topic_ReturnsTheCardWithItsExampleSources

**Scenario**: The help tool is asked for `mermaid/flowchart`, and for the alias `Mermaid/Graph` written in another case
with white space around it.

**Expected**: The card headed by its title, with its summary and the source of each of its examples in a fenced block
of the example's language; the alias returns the same text.

**Requirement coverage**: `AgentKit-OTS-HelpCards-Lookup`, `AgentKit-OTS-HelpCards-Render`.

#### DiagramHelpTool_Help_HostOrientedCards_AreHidden

**Scenario**: The help tool is asked for the `mermaid` card, and for `mermaid/options` and `files`, cards written for
the application.

**Expected**: The `mermaid` card lists the cards below it, without `mermaid/options`; both host cards are refused as not
found.

**Requirement coverage**: `AgentKit-OTS-HelpCards-TagFilter`, `AgentKit-OTS-HelpCards-Render`.

#### DiagramHelpTool_Help_UnofferedLanguage_IsNotServed

**Scenario**: The help tool of a pack offering Mermaid alone reads its index and is asked for `plantuml`.

**Expected**: The index names no other language, and the PlantUML card is refused as not found.

**Requirement coverage**: `AgentKit-OTS-HelpCards-TagFilter`.

#### DiagramRenderTool_Render_BrokenSource_IsShapedWithItsLocationAndHelpTopic

**Scenario**: A broken source of each language is drawn through the render tool.

**Expected**: The failure names the diagnostics topic of the language, which the render tool names only when the
filtered catalog finds it.

**Requirement coverage**: `AgentKit-OTS-HelpCards-Lookup`.

### Requirements Coverage

- **`AgentKit-OTS-HelpCards-TagFilter`**:
  DiagramHelpTool_Help_HostOrientedCards_AreHidden,
  DiagramHelpTool_Help_UnofferedLanguage_IsNotServed,
  DiagramHelpTool_Help_NoTopic_ReturnsTheIndexOfTopLevelTopics
- **`AgentKit-OTS-HelpCards-Lookup`**:
  DiagramHelpTool_Help_Topic_ReturnsTheCardWithItsExampleSources,
  DiagramRenderTool_Render_BrokenSource_IsShapedWithItsLocationAndHelpTopic
- **`AgentKit-OTS-HelpCards-Render`**:
  DiagramHelpTool_Help_NoTopic_ReturnsTheIndexOfTopLevelTopics,
  DiagramHelpTool_Help_Topic_ReturnsTheCardWithItsExampleSources,
  DiagramHelpTool_Help_HostOrientedCards_AreHidden
