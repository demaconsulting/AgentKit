## CanvasNet Tool

### Purpose

CanvasNet (`DemaConsulting.CanvasNet.Tool`) draws diagrams and images for the documentation. It renders the
diagram blocks of the Markdown documents during the Pandoc conversion and draws the README images. It is
the command-line tool of the same CanvasNet imaging library that `AgentKitToolsVisual` ships as a runtime OTS item.

### Features Used

- **Pandoc filter**: `docs/filters/canvasnet.lua` starts `canvasnet pandoc-filter` once per document to
  render diagram blocks (such as Mermaid) into the HTML.
- **Rendering**: `docs/images/render-hero.ps1` and `docs/images/render-architecture.ps1` render
  `docs/images/hero.svg` and `docs/images/architecture.svg` to PNG.
- **Image comparison**: both scripts compare the committed PNG with a fresh drawing (`-Check`).
- **Self-validation**: runs its built-in test suite and writes the results (`--validate --results`).

### Integration Pattern

CanvasNet is installed as a `dotnet` tool via the `dotnet-tools.json` manifest. Every document definition
lists `docs/filters/canvasnet.lua` as a Pandoc filter, so each Pandoc step of the build-docs job uses it.
The build-docs job runs the self-validation before the first document is compiled and stores
`artifacts/canvasnet-self-validation.trx` as OTS evidence.
