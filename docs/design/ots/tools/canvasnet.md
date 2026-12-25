## CanvasNet Tool

### Purpose

CanvasNet (`DemaConsulting.CanvasNet.Tool`) draws the pictures of the repository at authoring time: it renders the
SVG sources of the README hero banner (`docs/images/hero.svg`) and the architecture figure
(`docs/images/architecture.svg`) to the PNG images that the README shows, and compares a fresh drawing with each
committed PNG. The documents of the repository are compiled by PrintMark, which embeds the CanvasNet drawing library
itself, so the CanvasNet command-line tool is not a part of the document pipeline. It is the command-line tool of the
same CanvasNet imaging library that `AgentKitToolsVisual` ships as a runtime OTS item.

### Features Used

- **Rendering**: `docs/images/render-hero.ps1` and `docs/images/render-architecture.ps1` render
  `docs/images/hero.svg` and `docs/images/architecture.svg` to PNG (`canvasnet render`).
- **Image comparison**: both scripts compare the committed PNG with a fresh drawing (`-Check`,
  `canvasnet compare`).
- **Self-validation**: runs its built-in test suite and writes the results (`--validate --results`).

### Integration Pattern

CanvasNet is installed as a `dotnet` tool via the `dotnet-tools.json` manifest. The build-docs job runs
`dotnet canvasnet --validate --results artifacts/canvasnet-self-validation.trx` before the first document is
compiled and stores the results as OTS evidence. It then runs `pwsh docs/images/render-hero.ps1 -Check` and
`pwsh docs/images/render-architecture.ps1 -Check`, which draw each image again and fail the build when the committed
PNG differs.
