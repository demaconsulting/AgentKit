### DiagramHelpTool

![AgentKit Tools Visual Diagram Structure](DiagramView.svg)

The `DiagramHelpTool` class publishes the `diagram_help` tool: the drawing help for the offered
languages, one topic at a time.

#### Purpose

The rendering library carries a catalog of help cards — one per language, per diagram type and per
subject such as style or composition — written to be read by a model before drawing, and served by
the HelpCards help-card engine. All of it at once is tens of thousands of tokens. Serving the index
first, then one card, lets a model read only what the diagram in hand needs. Serving the library's
own catalog, rendered by the engine the cards are written for, rather than a copy keeps the help in
step with what the library draws.

#### Data Model

The class is static. A constructed tool captures only the pack's filtered HelpCards `HelpCatalog`,
which is immutable, and shares two immutable `HelpRenderOptions`: the index is written as Markdown
with plain topic ids, and a card the same way with the full content of its examples and without its
tags.

| Member | Type | Value |
| --- | --- | --- |
| `ToolName` (constant) | `string` | `diagram_help` |
| `MaxSuggestions` (internal) | `int` | 8 |
| Parameter | `topic` | optional |

#### Key Methods

##### CatalogFor(IReadOnlyList\<string\> formats)

Returns `CanvasNetHelp.Catalog.Filter(include: [], exclude: …)`, every card included unless one of
its tags is excluded. The excluded tags are every format tag of the library's vocabulary
(`HelpTags.FormatTags`) that is not the help tag of an offered language — which covers the formats
the family never draws from source (`pdf`, `pptx`, `vsdx`, `raster`, `mathml`) and any format the
library adds later — and the tags of cards written for the application (`HelpTags.Hosting`,
`HelpTags.FileAccess`, `HelpTags.Limits`). A hidden card is not found by its id or an alias and is
not listed among another card's topics; a card whose parent is hidden is listed as a top-level topic.

##### Create(HelpCatalog catalog, IReadOnlyList\<string\> formats)

Builds the tool through `GuardedToolFactory`, with a description naming the offered languages.
Internal: the pack filters the catalog and supplies it.

##### Help(topic)

- **No topic**: `Diagram help topics for <languages>:`, then the engine's index of the visible
  top-level topics (`RenderIndex` to depth 0) — one line per topic, its id padded to a column, then
  its summary — then a line inviting a call with a topic id.
- **A topic**: `catalog.Find(topic.Trim())`, which matches ids and aliases case-insensitively. The
  answer is the engine's `Render` of the card: its title as a heading, its summary, aliases and body,
  the topics below it under `## Subtopics`, its examples under `## Examples` — each with its name, kind,
  file name, description and full content in a fenced block of its language — and the topics beside
  it under `## See also`.
- **An unknown topic**: `Denied(TargetNotFound)` with `No help topic '<topic>'.` (the echo limited
  to 80 characters) and either `Did you mean: …?` listing up to eight visible card ids containing
  the topic or its last segment, or a pointer to the index.

#### Error Handling

`ArgumentNullException` from `CatalogFor` and `Create`. Every condition a model can provoke is a
returned result.

#### Dependencies

`GuardedToolFactory` and `ToolResult` from AgentKitCore; `CanvasNetHelp` and `HelpTags` from the
CanvasNet Viewer (the cards and their tag vocabulary); `HelpCatalog`, `HelpCard` and
`HelpRenderOptions` from HelpCards (filtering, lookup and rendering); `DiagramFormats` for the help
tags.

#### Callers

`DiagramPack` builds the catalog and the tool; `DiagramRenderTool` asks the same catalog whether a
diagnostics topic is served before naming it; a model calls the tool.
