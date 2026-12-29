## Rendering

![AgentKit Tools Visual Rendering Structure](RenderingView.svg)

The Rendering subsystem holds the internal pieces every visual tool that draws shares: the
bounded renderer, which reads the files a drawn document references only through the resolver of the
call's access, the shaping of failures into text a model can act on, and the saving of a picture
under the write grant.

### Overview

A visual tool that draws a document hands the rendering library content written by, or chosen by, a
model. Four things must then hold for every such tool alike, and holding them in one subsystem is
what keeps them alike:

1. **Every file the document references is confined** to what the agent may read, by the resolver of
   the call's `PathAccess` (`Resources`), because the rendering library would otherwise open those
   files itself and read any local file by default. The resolver applies the policy's security level
   and grants (a link refused at level 3, followed only to a granted location at level 2), so a
   reference is held to exactly what a file a tool opens is held to.
2. **Every render is bounded** by the pixel budget, the binary ceiling, the largest render side, the
   triangle limit, the timeout and the pack's concurrency bound, and is drawn on an opaque white
   background.
3. **Every failure is shaped** into text with a stable code, a location, the offending line with a
   caret, model-facing advice and every note — with host paths removed — and a picture that would
   mislead a model is promoted to a failure.
4. **Every saved picture** goes only where the write decision permits, replacing an earlier one in
   one step. The write decision is still lexical; the file system's confinement of writes follows in a
   later release.

The subsystem contains three units and three supporting types:

| Unit | Responsibility |
| --- | --- |
| `VisualRenderer` | Draws within the bounds on opaque white, promoting misleading pictures |
| `RenderErrorShaper` | Classifies, locates and words a failure for a model |
| `RenderDestination` | Saves a picture under the write grant, replacing atomically |

`RenderRequest`, `RenderOutcome` and `RenderFailure` are supporting types rather than units: each is
an immutable carrier of values between the units above, with no behavior a requirement would
promise beyond what the units promise observably. They are documented here and covered by this
subsystem's review-set.

- **RenderRequest** — the bytes to draw, the file name that chooses the format (and names the
  document's logical location), the resolver every referenced file is read through (or none, so that no
  file is read), the policy's limits, the requested
  width and page, and whether a description of the picture is wanted. The content is always bytes
  the tool already holds, never a path, so the bytes judged and the bytes drawn are the same and the
  library's messages name the content only by its file name. The relative base of the references is
  the folder of the `PathAccess` the resolver came from, which the calling tool chooses.
- **RenderOutcome** — exactly one of an opaque PNG (with its size, format, page, page count, notes,
  and when asked the features and dominant colors) or a `RenderFailure`. Its lists are private
  copies exposed read-only.
- **RenderFailure** — a code, an optional finer code, the library's message without its framing,
  the library's hint, the location (file, line, column, JSON pointer) and the notes.

### Interfaces

Nothing in the subsystem is public. It is consumed by `ImageViewTool`, which opens the call's `PathAccess`,
draws through `VisualRenderer` with the access's resolver and shapes through `RenderErrorShaper`; by
`DiagramRenderTool`, which does the same for inline source, with the working directory as the base of the
access, naming a help topic through `RenderErrorShaper` and saving through
`RenderDestination`; and by `ImagePack` and `DiagramPack`, each of which creates its own renderer.

| Interface | Direction | Format | Constraints |
| --- | --- | --- | --- |
| `VisualRenderer.RenderAsync` | Outbound | `RenderOutcome` | Throws only the caller's cancellation |
| `VisualRenderer.WarmUpAsync` | Outbound | `Task` | Through the gate and timeout; no resolver |
| `RenderErrorShaper.Shape` | Outbound | `string` | No host path; help topic only when served |
| `RenderDestination.TryResolve`/`TryWriteAsync` | Outbound | Denial or destination; `bool` | Write decision alone |
| `PathAccess.Resources` | Inbound | FileScope `IResourceResolver` | Supplied by the calling tool |
| `PathPolicy`, `ToolLimits` | Inbound | AgentKitCore | Supplied by the calling tool |
| `VisualOptions` | Inbound | Public record | Supplied by the pack |
| CanvasNet Viewer | Inbound | OTS library | Bytes and a logical location in; picture, notes or exception out |

### Design

**The rendering library never judges its input; the calling tool does.** The library applies its
resolver only to the files a document references, never to the file it is asked to draw,
so each tool opens its input through the read access itself and hands the subsystem bytes. That
division is why `RenderRequest` carries bytes and a name rather than a path.

**Lenient rendering with every note reported.** The library can stop at the first construct it does
not draw, or draw without it and say so. The second is chosen: a lenient render's notes carry more
for a model to act on — an unsupported Mermaid diagram type is reported with the list of types that
are supported — and the picture shows the rest. Two outcomes of a lenient render would mislead a
model and are promoted to failures by `VisualRenderer`: a picture whose embedded image the
resolver refused, and a picture that is empty or almost empty.

**Defense in depth around cancellation.** The timeout is first a cancellation token the library
honors. The caller also stops waiting a grace period later, and the pack's render gate keeps an
abandoned render's place until it ends; those two exist so that no render that stopped noticing its
token could hold a caller or accumulate, not because the library is known to ignore it.

**One resolver for every reference kind.** The same resolver governs an SVG's pictures, a
Mermaid node's picture, a Vega-Lite chart's image marks and data file, a PlantUML include and an
OpenSCAD include, at every level of nesting, because the library consults one resolver for all of
them. The subsystem does not inspect documents for references itself, and it keeps no policy of its own:
`PathAccess.Resources` carries the level, the grants, the deny patterns and the wording of a refusal, so the
render path and the read path cannot drift apart. The warm-up render passes no resolver, so no file is
readable during it.

**Opaque white is not optional.** A vision model shown dark text on a transparent picture reads it
as dark on black. The renderer sets white for every render rather than relying on the library's
default, so the background is part of this package's contract and does not change with a library
release, and it flattens again any picture that still carries transparency, so no tool can return a
transparent picture.

**Known limitations of the pinned library** are recorded in the system design; see *AgentKitToolsVisual
System Design*, *Known Limitations*.
