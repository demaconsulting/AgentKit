### ImageViewTool

![AgentKit Tools Visual Image Structure](ImageView.svg)

The `ImageViewTool` class publishes the `image_view` tool: it draws one document, drawing or diagram
file the access policy permits the agent to read as a PNG picture the model can look at.

#### Purpose

A provider renders a few raster types and PDF, which `image_read` hands it byte for byte. An agent's
workspace also holds vector drawings, slide decks, VSDX drawings and diagram sources a provider
cannot render. This tool draws such a file and returns the drawing, so the two meanings of "look at
this file" — pass the bytes through, or draw them — each have their own tool and never disagree.

#### Data Model

The class is static. A constructed tool captures only the immutable policy and the pack's renderer,
which is itself safe for concurrent use.

| Member | Type | Value |
| --- | --- | --- |
| `ToolName` (constant) | `string` | `image_view` |
| Parameters | `path`, `page`, `width` | `page` defaults to 1; `width` is optional |

#### Key Methods

##### Create(PathPolicy policy, VisualRenderer renderer)

Builds the tool through `GuardedToolFactory`, so the picture reaches the caller as image content
rather than a serialized copy of it. Internal: an application obtains the tool by attaching
`ImagePack`, which supplies the renderer whose gate every drawing of the pack shares.

##### IsViewable(string path)

True when the file's name ends in one of `CanvasNetViewer.Extensions` (case-insensitive) — matched
on the end of the name because one supported extension, `.vl.json`, has two parts.

##### The view, in order

1. A missing path, a page below 1 or a width below 1 is refused as `InvalidRequest`.
2. `PathPolicy.TryResolveRead(path)`: the lexical decision, taken first so the file's own folder can
   anchor the references it makes, and before anything is learned about the file. Its refusal is
   returned unchanged as `PathNotPermitted`, identical whether or not the file exists. The rendering
   library never judges the file it is asked to draw, so this and the open below are the input's
   judgment.
3. `policy.Open(folder)` creates the call's `PathAccess` with the file's own folder as its base, and
   `ImageAdmission.TryOpenInput` opens the input through it, so the file system confines the file
   actually opened at the policy's security level: a link or hard link the level refuses is
   `PathNotPermitted` with a message that says how to resolve it. A directory is refused as `InvalidRequest`
   and a missing file as `TargetNotFound`, with the family's plain wording.
4. A name `IsViewable` rejects is refused through `ImageMediaTypes.DenyUnsupportedType`, so the
   family answers "what is this file" in one voice; the type is judged from the name, so a missing file
   of an unsupported type is reported as the type, as it always was.
5. The file's length, taken from the open handle, must not exceed the lower of the
   binary ceiling and the largest content the library accepts (16 MiB), or it is refused as
   `ResourceTooLarge` naming the ceiling; then exactly that many bytes are read from the same handle. An
   unreadable file is `InvalidRequest`.
6. Those bytes, never the path, are drawn by `VisualRenderer` with the file's name, the access's resolver
   (`PathAccess.Resources`) through which every file the document references is read at the same level
   and grants, the policy's limits, the requested width and the requested page. Giving the library
   bytes keeps the bytes judged and the bytes drawn the same, and keeps the input's absolute path
   out of every message the library composes. Relative references resolve against the input's own
   folder, and a reference outside the grants, or through a link the level refuses, is refused.
7. A failure is returned as `ToolResult.Text` of the text `RenderErrorShaper` composes, quoting the
   offending line when the file is a text format no larger than the read ceiling, and naming no help
   topic — this family has no help catalog. A failure is text rather than a denial because the model
   can fix what it wrote; path, permission and size problems remain denials.
8. A drawn picture larger than the binary ceiling is refused as `ResourceTooLarge`: it is content
   returned to the provider, and the guarded construction path does not enforce that ceiling.
9. Otherwise `ToolResult.Image(png, "image/png", caption)`, the caption being
   `Rendered <format>[ page P of N] as PNG, WxH pixels.[ Notes: …]` — the page part only for a
   document with more than one page — with host paths scrubbed, and ending with the fixed
   reduced-guarantees note when the input was read with reduced guarantees.

#### Error Handling

`ArgumentNullException` from `Create` for a null policy or renderer. Every condition a model can
provoke is a returned result; only the caller's own cancellation is thrown.

#### Dependencies

`PathPolicy` (through its per-call `PathAccess`, `PathFile` and `Resources`), `GuardedToolFactory` and `ToolResult` from
AgentKitCore; `ImageMediaTypes` for the unsupported-type refusal; `ImageAdmission` for the shared input open; the
Rendering subsystem's `VisualRenderer` and `RenderErrorShaper`; `CanvasNetViewer.Extensions` from the CanvasNet Viewer.

#### Callers

`ImagePack.CreateTools` creates the tool; a model calls it.
