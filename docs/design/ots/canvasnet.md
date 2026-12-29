## CanvasNet

### Purpose

`DemaConsulting.CanvasNet` is used because the image family must read what an image declares about itself and must
produce a region of one, and neither is expressible without a raster imaging library. Its
`DemaConsulting.CanvasNet.Viewer` package, which brings the core and the format libraries at the same version, is used
because the image family must also draw the documents, drawings and diagram sources a provider cannot render — SVG, PDF,
PPTX, VSDX, Mermaid, PlantUML, Vega-Lite and OpenSCAD — and drawing those is format work of a far larger kind. Reporting
an image's pixel dimensions is what gives a model a coordinate space to name a region in; extracting and re-encoding
that region is what returns it. Both are format work, and format work written by hand inside a safety library would be
the largest and least reviewable part of it.

It was chosen over the established alternatives on the property that matters most here: **the
library's decoders are safe managed code, and the package ships no native binaries at all.**
AgentKit's tools exist to confine what an agent can do to what the application grants, and a tool
family whose decoder parses hostile input inside native memory would undermine that at the
foundation. SkiaSharp and Magick.NET both ship native binaries, which
additionally bind the package to a runtime-identifier matrix AgentKit does not otherwise have.
ImageSharp's license is not compatible with this library's terms. StbImageSharp is a translation of
a C library and carries no encoder, so it could read an image but not return a region of one.
CanvasNet is MIT licensed, targets `net10.0` and `net11.0` — the frameworks AgentKit targets — and brings no
native component. Its further dependencies are `System.Numerics.Tensors`, `DemaConsulting.FileScope` (the
operating-system file access layer, see below) and `DemaConsulting.Fonts` with the `DemaConsulting.Fonts.*`
font packages, which carry the fonts as embedded resources under their own OFL licenses.

The version pinned in the project file was inspected for that property rather than assumed to keep it. The package
carries managed assemblies only — no `runtimes/` folder and no native asset of any kind — and the core assembly is
compiled without unsafe code and declares no platform invoke calls. The file-reference resolver of the Viewer
establishes where an opened file really is through `DemaConsulting.FileScope`, which calls the operating system's own
path and handle functions (the Windows system libraries and the Unix C library) and is the one
dependency compiled with unsafe code; `DemaConsulting.Fonts` declares four such calls (to the same kinds of
library). Those calls are not image parsing. The region tools use none of the APIs they serve — they give the library
only bytes already in memory — but the Viewer uses them when a drawn document references another file, and that is
exactly what makes the confinement of referenced files sound. Since the file-scope library became AgentKit's own
direct dependency, that confinement is no longer the Viewer's file-access policy: the Viewer is given a resolver
(`ViewerRenderOptions.Resources`), which is the file scope of AgentKit's per-call `PathAccess`, so every reference is
opened by the file system under the policy's security level and a link swapped in after a check cannot slip through; see
*FileScope Design*. The Viewer packages were inspected the same way:
no `runtimes/` folder, no unsafe code, and no platform invoke in any of them. That includes the two further packages the
Viewer brings: the MathML library, and `DemaConsulting.HelpCards`, the engine of the Viewer's help cards, which depends
on nothing further (see *HelpCards Design*). The decoders that see hostile input remain entirely managed, and no
assembly references a network stack.

It is one of the two runtime NuGet dependencies the AgentKit packages carry outside the
provider-specific adapters, and the only one outside Core. It is carried by the optional
`AgentKitToolsVisual` package, so an application that does not attach the visual tools does not
receive it; `AgentKitTools` references no imaging library.

### Features Used

- Header inspection for PNG and JPEG — reports the dimensions a file declares, reading only a
  signature and a header chunk (PNG) or a bounded scan of leading marker segments (JPEG).
  Deliberately reports a file's declared dimensions without enforcing what it will decode, which
  is what makes it usable for deciding whether a decode is affordable. The same report states
  whether the library expects a full decode of those bytes to succeed
- PNG decoding — every color type the specification defines, at every bit depth that specification permits for that
  color type, including palette-indexed and grayscale files, with palette indices resolved through the file's own
  palette. Decompression is bounded by the size the header declares: pixel data that would inflate beyond it is rejected
  without being inflated, which is what makes the family's header-based decode budget a bound on what decoding actually
  allocates rather than only on the decoded buffer. This bound arrived in the pinned release; the earlier stable
  release inflated the whole stream before checking its length, so a file inside the binary ceiling could
  allocate gigabytes before being refused
- JPEG decoding — baseline and progressive frames, one-component and three-component, with the
  common chroma-subsampling factors
- The pixel buffer type and its rectangular sub-region copy — a 32-bit RGBA buffer, read a row at
  a time when the content is measured, and a region operation that produces an independent copy
  validating its own bounds
- The published bound on how large a single axis of a pixel buffer may be — read rather than
  restated, so the family's own triage cannot drift from what the decoder will actually accept
- PNG encoding — writes a pixel buffer back out losslessly, so a region returned to a model
  carries the source's pixels rather than a re-compressed approximation of them

The library reports decode feasibility from the header itself, so the image family holds no format knowledge of its own
and refuses a well-formed file the decoder declines in its own words rather than surfacing the library's. The pinned
release decodes every well-formed PNG and JPEG, Adam7-interlaced included, and reports each as decodable, so the file
kinds this family admits never reach that refusal today; because the family reads the report rather than the format, a
decoder that later gains or loses a capability is
reflected without a change here.

The Viewer features used by the Rendering subsystem:

- `CanvasNetViewer.Render(Stream, ContentLocation, ViewerRenderOptions)` — draws content given as bytes and a
  logical location whose file name's extension chooses the format, at a requested width or height, on a requested
  background (always opaque white here), for a requested page, and reports the page count, the
  notes of the render with their codes and locations, and for Mermaid and Vega-Lite the positions of
  the features drawn
- `ViewerRenderOptions.Resources` with an `IResourceResolver` — the resolver every file a drawn document references
  is read through, which here is `PathAccess.Resources` (a FileScope read-only scope behind AgentKit's decorators);
  a render given no resolver reads no file, and the library's allow-everything default is never used
- `ViewerRenderOptions.MaxDecodedPixels`, `ScadViewOptions.MaxTriangles` and
  `ViewerRenderOptions.CancellationToken` — the pixel budget, the triangle limit and the
  cancellation every render observes
- `ViewerRenderOptions.ThrowOnUnsupportedFeature = false` — lenient drawing, with what was not drawn
  reported as notes
- `CanvasNetViewer.Extensions` — the file names the view tool accepts
- The format libraries' typed exceptions and their locations, which the error shaper classifies by
  type, and the Viewer's `ViewerException`, whose code the shaper takes as given and whose message leads
  the format library's located message with a short summary (`Mermaid syntax error: `) the shaper
  drops; a model over the triangle limit is reported by the Viewer as `budget-exceeded`
- `PngCodec.Save` and `Surface.Analyze` — encoding the drawn picture and naming its dominant colors

The Viewer features used by the Diagram subsystem:

- `CanvasNetHelp.Catalog` — the library's own drawing help, a catalog of help cards per format,
  diagram type and subject with their example sources, served by `diagram_help` a topic at a time
- `HelpTags.FormatTags`, `HelpTags.Hosting`, `HelpTags.FileAccess` and `HelpTags.Limits` — the closed
  tag vocabulary of the cards, by which the help is filtered to the offered languages and to the
  cards written for a model

Filtering, finding and rendering those cards are features of the help-card engine they are written
for, `DemaConsulting.HelpCards`; see *HelpCards Design*.

No type from the library appears in any public AgentKit signature.

**The header report also carries a channel count and an alpha flag, and this family deliberately
consumes neither.** Both describe the encoding the *file* uses — a palette-indexed PNG declares one
channel per pixel — while a decoded pixel buffer is always 32-bit RGBA. A decode budget computed
from the declared channel count would therefore under-count exactly the format a hostile caller
would choose, by a factor of four, so the budget uses a fixed four bytes per pixel instead and
neither field is read anywhere in this package.

### Integration Pattern

`DemaConsulting.CanvasNet.Viewer` is consumed by `AgentKitToolsVisual` as a **direct**
`PackageReference`, deliberately **without** `PrivateAssets`: it is a runtime dependency, so an
application that attaches the image family needs it present at run time and must receive it
transitively. The core arrives through it at the same version. The core is reached from four places
in the Image subsystem — the shared header-probe helper, the shared admission helper that triages
and decodes, and the two tools that cut a region — and the Viewer from the Rendering subsystem —
`VisualRenderer` and `RenderErrorShaper` — and, for its help cards only, from the
Diagram subsystem's `DiagramHelpTool`. The view tool itself
reaches the library only for its list of drawable extensions.

There is no initialization and no configuration object. The pixel buffer type is disposable, and
every buffer the family creates is governed by a `using`: a decoded image is released as soon as
the region has been copied out of it, and the region once it has been encoded. The library
documents that disposal releases nothing in this release — the buffer is a plain managed array
rather than a rented one — so honoring the contract now is what keeps the family correct when a
future release backs that buffer with a pooled array. Every entry point the family uses is static,
and every one is called on bytes already read and already inside the policy's binary ceiling, so
the region tools never give the library a path and it never opens a file for them. The Viewer is
given bytes too, never the input's path, but it opens the files a drawn document references, and
only through the resolver of the call's `PathAccess`, which holds each to the policy's security level and
grants; see *PathAccess Unit Design* and *FileScope Design*.

**Version floor.** The version pinned in the project file is a stable release. The library's
earlier stable release is the one this package depended on before, and it is superseded here
because it inflates PNG pixel data without bound. Falling back to that release
would reopen the unbounded inflation, which the requirement on bounded decompression and its test would then
report. The risk the dependency carries is
small: the library is produced by the same organization under the same template and quality gates,
is MIT licensed, ships no native binaries and its decoders contain no unsafe code. The pinned release also
moved the drawing and font API, which this package does not use beyond the pixel buffer, the codecs and the Viewer, so
moving to it from the previous pin needed no source change.
