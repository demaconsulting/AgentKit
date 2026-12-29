# AgentKitToolsVisual System Design

This document provides the system-level design for the AgentKit Tools Visual package.

![AgentKit Tools Visual Structure](AgentKitToolsVisualView.svg)

## Architecture

The AgentKit Tools Visual system is an optional capability package: a collection of guarded visual
tool families an application attaches to an agent through the AgentKitCore contract. It supplies no
policy primitives, no guarded construction path and no pack contract of its own — those belong to
Core, and each family this package publishes is composed the same way any other AgentKit pack is
composed: through one `ToolPackBuilder` governed by one access policy.

AgentKitToolsVisual is a **peer** of the other capability packages, not a layer above or beneath
them. It depends on Core alone and never on AgentKitTools, so an application can attach the visual
tools with or without the general-purpose families. The package exists as a separate unit of
distribution for one reason: its families need an imaging library, and keeping that library here
means it reaches only the applications that choose the visual tools, while AgentKitTools carries no
imaging dependency at all.

The system contains three subsystems and one unit:

- The **Image** subsystem is the image tool family, publishing `image_read`, `image_crop`,
  `image_auto_crop` and `image_view` under the `image` family prefix and attached to an application
  as one pack. It is gated on a host capability — it is registered only for a host that declares it
  can present visual content to a model — because its tools return image and PDF content that a
  non-vision host could not use. `image_read` stays a byte-exact pass-through of what a provider
  renders itself; `image_view` draws the documents, drawings and diagram sources a provider cannot
  render. See *Image Subsystem Design*.
- The **Diagram** subsystem is the diagram tool family, publishing `diagram_help` and
  `diagram_render` under the `diagram` family prefix as one pack. `diagram_render` draws Mermaid,
  PlantUML, SVG, Vega-Lite and OpenSCAD source the model writes inline; in image preview it returns
  the picture and requires the Vision capability, and in text preview it saves the picture and
  returns a description of it in words, so a model that cannot see can still draw. `diagram_help`
  serves the rendering library's drawing help for the offered languages a topic at a time. See
  *Diagram Subsystem Design*.
- The **Rendering** subsystem holds the internal pieces every tool that draws shares: the renderer that applies the
  bounds, the opaque background and the promotions (`VisualRenderer`), which reads every file a document references
  through the resolver of the call's access (`PathAccess.Resources`), the shaping of failures into text a model can act
  on (`RenderErrorShaper`), and the saving of a picture under the write grant (`RenderDestination`). Nothing in it is
  public. See *Rendering Subsystem Design*.
- **VisualOptions** is the public record of rendering bounds a host gives a pack: the render
  timeout, the largest render side, the smallest preview side, the triangle limit of a 3D model and
  the number of renders a pack runs at once. See *VisualOptions Unit Design*.

## External Interfaces

The system's public API is the pack type each family publishes, together with the public tool and
media-type classes that name the family's tools and the content types it reads; it defines no
policy primitive, construction path or pack contract of its own. Its families are composed into an
application through the AgentKitCore pack contract:

- **IToolPack** (from AgentKitCore) — each family this package provides implements the Core pack
  contract, publishing its tools as one capability-gated family under a family prefix no other
  pack claims.
- **ToolPackBuilder** (from AgentKitCore) — an application composes this package's families, with
  any other AgentKit packs, into one ordered tool list governed by a single `PathPolicy`.

An application adds `ImagePack` to give a vision-capable agent the image family, optionally with
`VisualOptions` bounding its drawings, and may call `WarmUpAsync` once at start-up so the rendering
library's first-use cost is not paid while a model waits. It adds `DiagramPack` — usually
`DiagramPack.For(host)`, which chooses image preview for a host that declares Vision and text
preview otherwise — to let an agent draw, optionally with `DiagramPackOptions` choosing the
languages and the bounds; the pack's `Instructions` paragraph is offered for the application to
place in its agent's instructions and is never injected. A composition to
which no family has been added remains well defined — an empty `ToolPackBuilder` built with a valid
policy yields an empty tool list — and the image family on a host that has not declared Vision
contributes no tools, because the composition does not ask its pack for them.

| Interface | Direction | Format | Constraints |
| --- | --- | --- | --- |
| `IToolPack` | Outbound | AgentKitCore pack contract | Implemented by each family |
| `ToolPackBuilder` | Inbound/Outbound | AgentKitCore composition | Governed by one `PathPolicy` |
| `ImagePack` | Outbound | AgentKitCore pack contract | Prefix `image`; requires Vision |
| `ImagePack(VisualOptions?)` | Inbound | `VisualOptions` record | Each value range-checked where set |
| `ImagePack.WarmUpAsync` | Inbound | `Task` | Optional; host-initiated only |
| `DiagramPack` | Outbound | AgentKitCore pack contract | Prefix `diagram`; Vision for image preview |
| `DiagramPack(...)`, `DiagramPack.For` | Inbound | Preview mode, options record | Each value checked where set |
| `DiagramPack.Instructions` | Outbound | `string` | Offered to the host, never injected |
| `DiagramPack.WarmUpAsync` | Inbound | `Task` | Optional; host-initiated only |

## Dependencies

The package takes exactly one project dependency, `DemaConsulting.AgentKit.Core`, and one runtime
NuGet dependency of its own. Core supplies the policy primitives, the guarded construction path, the
result constructors and the pack contract each family in this package is built on.
`Microsoft.Extensions.AI.Abstractions` — the package that defines the `AIFunction` a tool is —
reaches this package transitively through Core rather than as a direct dependency; see *OTS
Integration Design* (`docs/design/ots.md`) and *Microsoft.Extensions.AI.Abstractions Design*.
`DemaConsulting.FileScope`, the library whose file scope confines every read, reaches it the same way,
transitively through Core: each input is opened through Core's `PathAccess`, and the one type this package
names from it is `IResourceResolver`, the resolver `PathAccess.Resources` hands the renderer. The Viewer
below is driven through that resolver and reads no file of its own; see *FileScope Design* and *CanvasNet
Design*.

The one direct runtime NuGet dependency is `CanvasNet.Viewer`, which brings the CanvasNet core and
its format libraries (SVG, PDF, PPTX, VSDX, Mermaid, PlantUML, Vega-Lite, OpenSCAD, MathML) transitively at
the same version. The region tools use the core to read what an image declares about itself and to
extract and re-encode a region of one; the Rendering subsystem uses the Viewer to draw documents and
diagrams. It also brings `DemaConsulting.HelpCards`, the help-card engine of the Viewer's drawing
help, which the Diagram subsystem uses to filter, find and render that help; see *HelpCards
Design*. It is taken **without** `PrivateAssets` because it is needed at run time by any
application that attaches the family. It was chosen on the property that its decoders are safe
managed code and its packages carry no native binaries, which is what makes parsing hostile input
consistent with this library's thesis. See *CanvasNet Design*.

The package does **not** depend on AgentKitTools. The image family's refusal for an `.svg` file
names `image_view`, a tool of this same family, so no tool of the text family is named and no
project reference to AgentKitTools is needed.

The dependency runs in exactly one direction: Tools Visual depends on Core, never the reverse, and
no other capability package depends on Tools Visual.

The build, test, documentation, and compliance tools are not dependencies of this system: none is
consumed at run time, and they are modeled as the parts of the repository's Toolchain in *OTS
Integration Design* (`docs/design/ots.md`).

## Risk Control Measures

This system relies on the path-containment controls AgentKitCore provides — path normalization,
the working directory paired with read-only or read-write grants, the lexical decision, the file system's
confinement of each file opened at the policy's security level (`PathAccess`) and the disclosing returned
denial — and composes through them unchanged by constructing its tools
through Core's guarded construction path and governing them with the one access policy the
composing application supplies.

For the Image family, the containment control is the read access applied to each input — the lexical
decision, then the file system's confinement of the file actually opened, so a link or hard link the
policy's security level refuses is refused with a message that says how to resolve it — and the
write decision applied to each destination a crop names, judged independently of one
another. The write side is not yet confined by the file system: a crop destination and a `save_as` destination
are still judged lexically until a following release. The family adds two controls of its own:

- **Vision capability gate** — the family is withheld from a host that has not declared it can
  present visual content, by not asking the pack for its tools, so a model that cannot see an image
  is not offered a tool that returns one it could only fabricate a description of.
- **Decode budget from the header** — an image's decode cost is judged from the dimensions its
  header declares, against the policy's `ToolLimits.MaxImagePixels`, before any pixel data is
  allocated, so a small file cannot provoke a large allocation.

Drawing a document or a diagram adds controls of its own, all held in the Rendering subsystem:

- **The input is judged first** — the rendering library never judges the file it is asked to draw,
  so `image_view` opens it through the call's read access before anything is learned about it, and draws
  the bytes it read rather than handing the library a path. `diagram_render` takes no path at all:
  its source is given inline, bounded by the read ceiling, and its relative references resolve
  against the working directory, each judged by the same access.
- **Referenced files are confined** — every picture, include and data file a document references
  is read through `PathAccess.Resources`, the file scope the access owns behind a decorator: it holds
  each reference to the policy's security level and grants (a link is refused at level 3, followed only to a granted
  location at level 2, and a reference outside every grant is refused at any level that has roots), applies the
  deny patterns as written and on the real path, and rewrites a refusal into AgentKit's words that name no host path.
  The library's allow-everything default is never used, and nothing is
  fetched from the network.
- **Every render is bounded** — by the pixel budget, the binary ceiling, the largest render side,
  the triangle limit and the render timeout, which counts the wait for the render gate. The timeout
  is a cancellation the library honors; as defense in depth, the caller also stops waiting a short
  grace period later, and the gate keeps an abandoned render's place until it ends, so abandoned
  renders cannot accumulate.
- **Nothing misleading reaches the model** — pictures are drawn on opaque white, an empty picture
  or one whose embedded image was refused is reported as a failure, and failures are shaped into
  text with a code, a location, a caret, model-facing advice and every note, with host paths
  removed.

## Data Flow

**Composition path:**

1. **Input**: An access policy at builder construction, and the visual families the application
   wishes to attach from this package
2. **Registration check**: Each family is registered only when the host provides each capability
   it requires, as Core's composition dictates
3. **Creation**: Only a registered family is asked for its tools, and it is handed the one policy
   the builder holds
4. **Output**: One ordered tool list, governed by the single policy — the tools of each family the
   application attached, in the order it attached them

**Drawing path:**

1. **Input**: A path the model names, and optionally a page and a width
2. **Read decision**: The call's read access opens the file under the policy's level, or its refusal is
   returned
3. **Read**: The opened file is read once, within the binary ceiling
4. **Render**: The renderer draws those bytes through the access's resolver, with the file's
   own folder as the base its references resolve against, within every bound
5. **Output**: An opaque PNG with a caption, or the shaped failure text, or a denial

**Diagram path:**

1. **Input**: A language, inline source, and optionally a destination and a width
2. **Request checks**: The language must be offered, the source within the read ceiling, and a
   destination — required in text preview — permitted by the write decision, before anything is
   drawn
3. **Render**: The renderer draws the source through the access's resolver, with the working
   directory as the base its references resolve against, within every bound
4. **Save**: A destination is written atomically, replacing an earlier picture
5. **Output**: In image preview an opaque PNG with a caption; in text preview a description of the
   picture; otherwise the shaped failure text naming a help topic, or a denial

### Policy-derived publication

The AgentKit packs follow one rule: a pack withholds a tool whose writes the path policy governs
when the policy permits no writing anywhere, and publishes everything else.

| Family | Filters? | Needs a write grant | Read-only total |
| --- | --- | ---: | ---: |
| Image | No | none | 4 → **4** |
| Diagram (image preview) | No | none | 2 → **2** |
| Diagram (text preview) | Yes | `diagram_render` | 2 → **1** |

All four image tools succeed under a read-only policy. Reading or drawing a file is a read, and
taking a region without a destination returns image content rather than writing a file. The optional
`destination` that `image_crop` and `image_auto_crop` both carry does need a write grant, but the
rule gates a tool on the writes it can only perform, not on whether each argument can be used; see
*Image Pack Design*, *Image Crop Tool Design* and *Image Auto Crop Tool Design*.

`diagram_help` touches no file, and image-preview `diagram_render` returns its picture without
writing, so both are published under every policy. Text-preview `diagram_render` requires
`save_as`, so under a policy that permits no writing anywhere its only outcome would be a refusal,
and it is withheld; see *DiagramPack Unit Design*.

## Design Constraints

- **Peer, not a layer**: The package depends on AgentKitCore, the Base Class Library and the one
  runtime imaging dependency its families take; it does not depend on AgentKitTools, and no other
  capability package depends on it
- **Composed through Core**: Each family is published through Core's `IToolPack` contract and
  composed through `ToolPackBuilder`, so an application attaches this package's families the same
  way it attaches any other AgentKit pack
- **Compliance**: All functionality must be traceable to requirements
- **Quality**: Zero warnings, full test coverage, complete documentation
- **Portability**: Compatible across supported .NET platforms

### Known Limitations

The following limitations of the pinned version and of how
this package uses it apply to `image_view` and `diagram_render` alike:

- **Only the OpenSCAD limit is configurable here.** The library accepts its own resource limits for
  Vega-Lite, Mermaid and PlantUML through the render options, but `VisualOptions` exposes only
  `ScadMaxTriangles`, so those formats are drawn under the library's default limits (for example at
  most 2,000 Mermaid nodes), reported as `budget-exceeded` when exceeded; the pixel budget, the
  binary ceiling, the largest side and the timeout still bound every render.
Apart from the library, one limitation of the access policy applies to the destinations. The write side is
still judged lexically, on a path as it is spelled, so a symbolic link or junction inside a
grant can lead the `save_as` destination of `diagram_render`, or the `destination` of `image_crop` and
`image_auto_crop`, outside the grants; the same holds for `text_file_write`. The input of `image_view`, `image_read`,
`image_crop` and `image_auto_crop`, and every file referenced from inside a picture, is confined by the policy's
security level (links are refused at level 3 and followed only to a granted location at level 2). Link-following
confinement for the write paths is tracked as a follow-up change.

### Platform Support

The library targets the following frameworks:

| Target Framework | Runtime / Environment |
| --- | --- |
| `net10.0` | .NET 10 LTS |
| `net11.0` | .NET 11 |

The library is supported on the following operating systems:

- **Windows** — primary developer and CI platform
- **Linux** — CI/CD and containerized environments
- **macOS** — developer workstations using Apple platforms

Portability is achieved by restricting the implementation to Base Class Library (BCL) APIs
available across the target frameworks, to the provider-neutral
`Microsoft.Extensions.AI.Abstractions` surface reached through AgentKitCore, and to one runtime
imaging dependency whose package carries no native binaries, whose decoders are safe managed code
and that targets each framework listed above; see *CanvasNet Design*.

### Integration Patterns

- **NuGet Packaging**: Standard .NET library packaging and distribution, packed with the
  repository README and icon like the other AgentKit packages
- **CI/CD Integration**: Automated build, test, and quality validation
- **Requirements Traceability**: All features linked to passing tests
- **Review Management**: Systematic file review using ReviewMark patterns
