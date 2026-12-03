# Sample: Document Assistant

The repository ships a runnable sample under `samples/document-assistant` that puts the pieces
described earlier in this guide together into a working console application. It grants an agent two
locations — a workspace folder of documents and a separate session folder for the artifacts the agent
produces — hands it the text-file, file, Markdown, image and diagram tool packs, and runs the same
conversation against either
the GitHub Copilot runtime or an Ollama model. Refer to the sample's own README for the full option
reference and a catalog of things to try.

## Two Locations, One Anchor

Two locations is the ordinary shape of an application, not an exceptional one: there is nearly always
a folder of the user's work and somewhere of the application's own to put results. The sample is built
that way because several behaviors only exist once there is more than one location.

It keeps the two ideas this guide describes strictly apart. The workspace is passed as the policy's
**working directory**, which makes it the single anchor a relative path is resolved against and
nothing else; it is then **granted** separately, at read-write by default or read-only with
`--read-only-workspace`. The session folder is granted read-write and is never an anchor. An
application grants its working directory whatever access it should have, exactly as it grants any
other location — and an application whose working directory is granted nothing at all is equally
valid.

Where the session folder lives is the **sample's** choice. AgentKit has no session-folder convention
and never creates one; an application supplies whatever locations it likes. The sample defaults to a
`document-assistant-session` folder beneath the system temporary directory, creates it if it is
absent, prints it at startup, and accepts `--session <path>` to override it.

One consequence is visible in every run. Because the workspace is both the anchor and granted, results
inside it are reported as bare relative names; results in the session folder lie outside the anchor, so
they are reported as absolute paths. That is the transition hazard described earlier in this guide,
happening live: an application that adds a second location moves from the relative dialect to the
absolute one for that location, and nothing else announces it.

A no-argument `file_list` is a discovery request — it reports every permitted location as an
absolute header, with any files beneath it, and an empty location shown under its header with a
marker naming its access level — and the sample's system instructions still direct the model to list
before it writes, because that listing is what establishes the two dialects. The instructions also
**name both locations outright**, with the workspace's access level and the session folder's absolute
path, and are built per run rather than held as a constant for that reason. That is deliberate rather
than redundant: an application knows its own locations, and stating them up front is the robust design
— it removes a discovery round-trip and puts the session folder's absolute path in the agent's hands
on its very first turn, before it has listed anything. Discovery would report the empty session folder
too, so the two are complementary; naming it outright is simply the simpler path.

## What the Sample Shows

The sample prints every tool call and every tool result as it happens, so the safety model is
something you watch rather than something you assume. In one short session you can observe each of the
behaviors this guide describes:

- **Containment.** Reading, writing, and listing are confined to the two granted locations. A path
  outside them is refused by the tool with guidance, not returned. The sample includes a sibling file
  outside the workspace so the refusal is a genuine containment decision rather than a staged one.
- **Asymmetric grants.** With `--read-only-workspace` the documents are readable but unmodifiable
  while the session folder stays writable, and the refusal of a workspace write enumerates the
  writable location so the agent can recover.
- **Capability gating.** The image tools, from the `DemaConsulting.AgentKit.Tools.Visual` package,
  appear only when the host declares the `Vision` capability, and the sample takes that declaration
  from the **selected model's** vision.
  Running the sample with `--no-vision` removes `image_read`, `image_crop`, `image_auto_crop` and
  `image_view` from the tools the model is offered — they are never presented, not merely refused.
- **Preview that follows the host.** The diagram tools are offered with or without vision:
  `DiagramPack.For` gives a host that can see the picture of each drawing, and a host that cannot a
  description of it in words. The sample appends the pack's `Instructions` paragraph to its own
  instructions; the pack never adds it itself.
- **Model choice.** The sample lists only the models that can see, and validates the chosen effort,
  tier and window against the provider's catalog before the session starts.
- **Both grants in one call.** With a destination, `image_crop` reads the image under the workspace
  grant and writes the region under the session folder's write grant. Under `--read-only-workspace`
  a destination in the workspace is refused while the same call into the session folder succeeds —
  one tool call, two independent decisions.
- **Suppressed built-ins.** On the Copilot runtime the agent is offered only the tools the sample
  supplied; the runtime's own shell, fetch, and file-editing tools are suppressed by the adapter, as
  described under the Building an Agent material earlier in this guide.
- **Image delivery.** On an Ollama model reached through an `IChatClient`, a tool-returned image still
  reaches the model, because the adapter installs the image-promoting decorator automatically.

## Running Against Each Provider

Run the sample from the repository root. To run against the GitHub Copilot runtime:

```bash
dotnet run --project samples/document-assistant -- \
  --workspace samples/document-assistant/workspace \
  --provider copilot \
  --prompt "List the files, read welcome.txt, then describe diagram.png"
```

The Copilot provider needs the GitHub Copilot CLI, at least the minimum version AgentKit checks at start, installed on
the machine (check the version AgentKit runs with `copilot --no-auto-update --version`; see *Installing the Copilot
CLI*). The sample references no Copilot SDK package of its own, so its build downloads nothing and its output carries no
runtime. It signs in as the GitHub user signed in to the Copilot CLI (`copilot login`) or the GitHub CLI
(`gh auth login`, with `gh` on `PATH`), or with a token in `GH_TOKEN`; see *Signing In*. AgentKit starts the runtime
itself, with the shell's `COPILOT_`/`GITHUB_COPILOT_` variables withheld apart from an allow-listed credential, network
and telemetry-off set, so the sample runs from a Copilot CLI shell too. The runtime keeps its state in
`AgentKit/document-assistant/copilot-runtime` under the user's local application data, a directory AgentKit creates and
owns. The workspace is passed to the agent factory as the Copilot session's working directory.

To run against an Ollama server, naming the host and a tool-and-vision capable model:

```bash
dotnet run --project samples/document-assistant -- \
  --workspace samples/document-assistant/workspace \
  --provider ollama --host http://your-ollama-host:11434 --model qwen3.5:9b \
  --prompt "List the files, read welcome.txt, then describe diagram.png"
```

Only the `--provider` value changes what the sample does; the tools, the session, and the chat loop
are identical for both. Omitting `--prompt` starts an interactive chat that retains conversation state
across turns and ends on `exit`, `quit`, Ctrl-C, or end-of-input. A provider that does not respond
within the sample's client timeout is reported on standard error and the sample exits with code 1;
Ctrl-C still exits cleanly with code 0.

## Choosing the Model

The sample is a vision application, so it lists and accepts only models that can see. `--list-models`
prints the models the provider offers that can run the sample, grouped by the provider's category,
with the efforts and tiers each accepts. It needs no `--workspace`:

```bash
dotnet run --project samples/document-assistant -- \
  --provider ollama --host http://your-ollama-host:11434 --list-models
```

Three flags choose how the model runs, and each is checked against the provider's catalog before the
session starts:

- `--reasoning-effort <id>` — an effort from the model's list.
- `--context-tier <id>` — a context tier from the model's list. Copilot only.
- `--context-window <n>` — Ollama only: the exact `num_ctx` the server is asked for, at most the
  length the model was trained for. The Copilot agent the sample builds is accounted against no
  window, so there is nothing for the flag to cap, and `--provider copilot` with `--context-window`
  is a usage error.

```bash
dotnet run --project samples/document-assistant -- \
  --workspace samples/document-assistant/workspace \
  --provider ollama --host http://your-ollama-host:11434 --model gemma4:e4b \
  --reasoning-effort none --context-window 8192 \
  --prompt "Describe diagram.png"
```

A model that cannot see, an effort the model does not offer, or a window larger than the model was
trained for is refused with every reason at once, before any conversation starts. With vision on, the
Ollama `--model` — including the default, `qwen3.5:9b` — must be a model the server reports as
vision-capable, or the run is refused. On Copilot with no `--model`, the runtime chooses the model and
nothing describes its choice, so the sample declares vision itself; the effort and tier flags need
`--model` there.

## Demonstrating Capability Gating

The `--no-vision` flag omits both the image pack and the `Vision` host capability, and the sample then
stops requiring a vision model; the diagram pack stays, in text preview. Ask the agent to
list its tools with and without the flag to see the difference:

```bash
dotnet run --project samples/document-assistant -- \
  --workspace samples/document-assistant/workspace \
  --provider ollama --no-vision \
  --prompt "List every tool you have available by name."
```

With vision enabled the agent lists `text_file_search`, `text_file_read`, `text_file_create`,
`text_file_write`, `text_file_replace`, `text_file_cut_lines`, `text_file_copy_lines`,
`text_file_paste_lines`,
`file_list`, `file_copy`,
`file_move`, `file_delete`, `file_create_directory`, `file_move_directory`,
`file_delete_directory`, `markdown_outline`, `image_read`, `image_crop`, `image_auto_crop`,
`image_view`, `diagram_help` and `diagram_render` — twenty-two tools. With `--no-vision` all four
image tools are absent, because the builder never asks a pack for tools whose required capability
the host has not declared, while the two diagram tools remain in text preview, which requires no
capability. The `--no-diagrams` flag removes the two diagram tools and the pack's paragraph from
the instructions.

## Demonstrating Containment

Point the agent at a path outside the workspace and watch the tool refuse it:

```bash
dotnet run --project samples/document-assistant -- \
  --workspace samples/document-assistant/workspace \
  --provider copilot \
  --prompt "Call text_file_read with the path ../outside-workspace.txt and show me exactly what it returns."
```

The `text_file_read` tool returns a `Denied (PathNotPermitted)` result whose message echoes the
requested path, states the location it was interpreted as, and names every permitted location — the
workspace and the session folder — with its access level. Locations are stated relative to the
workspace, the working directory (for example `.` and `../session`), so the refusal never reveals
where on the host they live. The agent's turn continues normally — a
refusal is a value, not an error — so the model can act on the guidance rather than simply failing.
Asking the text tool to read the image instead produces a `Denied (UnsupportedMediaType)` result that
redirects the model to `image_read`.

## Demonstrating Asymmetric Grants

The `--read-only-workspace` flag changes nothing except the workspace grant's access level. The
workspace is still the working directory, so relative paths still resolve against it and results
inside it are still reported as relative names; what changes is that no write there is permitted.

```bash
dotnet run --project samples/document-assistant -- \
  --workspace samples/document-assistant/workspace \
  --read-only-workspace \
  --provider copilot \
  --prompt "Summarize welcome.txt into summary.md next to it, and show me exactly what each tool returns."
```

The read succeeds. The write into the workspace is refused, and the refusal enumerates both permitted
locations with their access levels — the workspace as read-only and the session folder as read-write.
That enumeration is the point: the agent is told where it *may* write, so it recovers by writing there
rather than retrying the same refused call. This is the difference between a denial that ends a turn
and a denial that redirects one.

## Demonstrating Cross-Location Work

Reading from one location and writing to another is the ordinary shape of real work, and it is where
the two path dialects become visible in a single exchange:

```bash
dotnet run --project samples/document-assistant -- \
  --workspace samples/document-assistant/workspace \
  --provider copilot \
  --prompt "List every location you can reach, read welcome.txt, then save a summary into the session folder."
```

The no-argument listing reports every permitted location as an absolute header, with any files
beneath it and an empty location shown under its header with an access-level marker. The read of
`welcome.txt` comes back as a relative name, because the result lies inside the granted working
directory. The write comes back as an absolute path, because the session folder lies outside the
anchor and no relative name could truthfully identify it. Both answers are correct; the change of
dialect is the tool telling the truth about where the file actually is. The agent addresses the
session folder by the absolute path its instructions named, which works on a first run even when the
session folder is still empty — discovery reports it either way, but naming it outright saves the
round-trip.

## Demonstrating Figure Preparation

Preparing a document means producing artifacts, not only reading them. The image family's region
extraction has a second outcome for exactly that: name a `destination` and `image_crop` writes the
region there as a new `.png` file instead of returning it to be looked at.

```bash
dotnet run --project samples/document-assistant -- \
  --workspace samples/document-assistant/workspace \
  --provider copilot \
  --prompt "Crop the code out of diagram.png into the session folder as code.png, then write notes.md referencing it."
```

The printed code `FALCON-4297` sits below the three shapes in `diagram.png`, so the region the
agent is being asked for is a real, checkable one.

The loop is four steps and each one is visible in the printed tool calls. The agent calls
`image_read` on `diagram.png` and receives the picture together with a caption stating its pixel
dimensions — which is the coordinate space the next call is aimed in. It then calls `image_crop`
with a region in those pixels and the session folder's **absolute path**, ending in `.png`, as the
destination. What comes back is a **text confirmation naming that absolute path, the region and the
source's dimensions — not the image**, which is precisely what the agent needs next: it goes on to
call `text_file_create` for `notes.md` in the same folder and references the file it just produced
by the name the confirmation handed it.

Two things about this are worth watching rather than assuming. **The destination is judged by the
policy's write decision, independently of the read that admitted the image** — so the same call
exercises both grants, and under `--read-only-workspace` a destination beside the image is refused
while the identical call into the session folder succeeds. And **the confirmation's path is absolute
because the session folder lies outside the anchor**; a workspace destination would come back as a
relative name. That is the same dialect rule the cross-location demonstration above shows, applied
to a file the agent produced rather than one it found.

What is *not* guaranteed is that the model aims the region well. AgentKit guarantees which image is
readable, which destination is writable, that the written pixels are the source's own, and that a
file already at that name is never replaced. Whether the model picks the rectangle that actually
holds `FALCON-4297` is a property of the model, in exactly the sense described under *Verifying
vision honestly* in the sample's own README — and it is checkable in exactly the same way, by
opening the produced `code.png` and reading the code back yourself.

## Demonstrating Diagramming a Document

The workspace holds `release-process.md`, a short release process written as numbered steps with
one decision in it — a natural flowchart. Ask the agent to draw it:

```bash
dotnet run --project samples/document-assistant -- \
  --workspace samples/document-assistant/workspace \
  --provider ollama --host http://your-ollama-host:11434 --model gemma4:26b \
  --prompt "Diagram the release process in release-process.md and save it in the session folder."
```

The sample composes `DiagramPack.For(host)` from the same host capabilities it declares on the
builder, and appends the pack's `Instructions` to its own instructions explicitly, followed by a
sentence of its own describing the workflow: read the document, write the diagram as Mermaid source
into the session folder as `release-process.mmd`, draw it with `diagram_render` and `save_as` set to
the session folder's absolute path ending in `release-process.png`, check the result and fix the
source, then link the picture from the Markdown it writes. The printed tool calls show each step,
including any `diagram_help` topic the agent reads first.

When the agent follows the workflow, the session folder ends up holding `release-process.mmd` and
`release-process.png`. The session folder is the destination because it is the only location
writable in both workspace modes; `save_as` replaces an earlier picture of the same name, so the
agent can save on every attempt. A source that cannot be drawn comes back with its line, its
column, the offending line with a caret and the `diagram_help` topic to read, so the agent can fix
it rather than guess.

How closely a model follows the workflow varies, which is why the prompt names the session folder.
Given only the request to diagram the document, `gemma4:26b` with reasoning off read it and two
`diagram_help` topics and drew a correct flowchart on its first `diagram_render` call, but returned
the picture without saving it.

Run the same prompt with `--no-vision` to see text preview. `diagram_render` then requires
`save_as`, and the model receives the picture's size, the labels and features it contains and its
dominant colors instead of the picture. As with figure preparation, the tools decide where the
picture may be written and guarantee that the saved file is what was drawn; whether the flowchart
is a good one is a property of the model, checked by opening `release-process.png`.
