## HelpCards

### Purpose

`DemaConsulting.HelpCards` is used because the drawing help the diagram family serves is written for it. The CanvasNet
Viewer carries its help as Markdown cards with front matter — one per format, diagram type and subject, with their
example sources — and HelpCards is the engine that reads those cards into a catalog and filters, finds and renders them.
The diagram help tool must hide the cards a model cannot use, answer a topic a model names, and return a card's text
with its example sources; serving the cards through the engine they are written for, rather than parsing them again
here, keeps what the tool says in step with what the library's authors wrote.

It is not chosen on its own: it arrives with `DemaConsulting.CanvasNet.Viewer`, whose `CanvasNetHelp` entry point
exposes its cards as a HelpCards catalog, so AgentKit's choice of CanvasNet (see *CanvasNet Design*) brings it. It was
inspected as the CanvasNet packages were: the version the Viewer depends on is MIT licensed, targets every framework
AgentKit does, carries managed assemblies only — no `runtimes/` folder and no native asset — compiled without unsafe
code and without platform invoke, references no network stack, and depends on no further package. It never opens a file
for this package: the Viewer's cards are embedded in the Viewer assembly and read from there.

### Features Used

- `HelpCatalog.Filter(include, exclude)` — a view of a catalog without every card that carries an excluded tag, in
  which a hidden card is not found by its id or an alias, is not listed among another card's cards, and lifts its
  visible children to the top level
- `HelpCatalog.Find(path)` — the card with an id or alias, matched case-insensitively, or none
- `HelpCatalog.Roots` and `HelpCatalog.Cards` — the top-level cards, and every visible card, for the index and for the
  suggestions of a refused topic
- `HelpCatalog.Render(card, options)` and `HelpCatalog.RenderIndex(options, maxDepth)` — a card as Markdown headed by
  its title, with its summary, aliases, body, the cards below it, its examples and the cards beside it, and the index
  of the top-level cards with their summaries
- `HelpRenderOptions` with `Format = HelpFormat.Markdown`, `LinkStyle = HelpLinkStyle.Plain`,
  `IncludeExampleContent = true` and `IncludeTags = false` — Markdown with plain topic ids, the form the engine itself
  gives an agent, with the full source of every example and without the catalog's tags
- `HelpCard.Id`, `Title`, `Summary` and `Examples` — read by the tests that check a rendered card against the catalog

No type from the library appears in any public AgentKit signature. The engine's own command-line and agent-tool
integrations (`HelpCli`, `HelpAgentTool`) are not used: the diagram help tool is built through AgentKit's guarded
construction path and returns AgentKit's results, so it calls the catalog directly.

### Integration Pattern

`DemaConsulting.HelpCards` is consumed by `AgentKitToolsVisual` **transitively**, through the direct `PackageReference`
on `DemaConsulting.CanvasNet.Viewer`, which declares it as a dependency at the version its cards are built for. There is
no direct reference, so the version is always the one the Viewer was tested with; it reaches a consuming application
the same way. The package also carries MSBuild files under `build/` that embed cards into a project that authors them;
the Viewer's dependency excludes build assets, so they apply neither to this package nor to its consumers.

The catalog is reached from the Diagram subsystem only. `DiagramHelpTool` filters `CanvasNetHelp.Catalog` once per pack,
by the Viewer's tag vocabulary, and renders the index and cards from the filtered view; `DiagramPack` holds that view
and gives it to both of its tools; and `DiagramRenderTool` asks it, through `Find`, whether the diagnostics topic of a
language is served before a failure names it. The catalog and its views are immutable and safe for concurrent use, and
the render options are immutable once constructed, so one view and one set of options are shared by every call.

**Release precondition.** The version the Viewer depends on is a prerelease, so a non-prerelease release of
`AgentKitToolsVisual` also requires a non-prerelease HelpCards, which a stable CanvasNet release needs in any case. The
library is produced by the same organization under the same template and quality gates.
