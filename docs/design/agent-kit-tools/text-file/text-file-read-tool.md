### TextFileReadTool

![AgentKit Tools TextFile Structure](TextFileView.svg)

The `TextFileReadTool` class publishes the `text_file_read` tool.

#### Purpose

To return a ranged, line-numbered window of one text file the access policy permits the agent to
read, and to refuse — in a way the agent can act on — every request it cannot honor. The window
opens with a `path lines A-B of N` header, where `N` is the file's true line count, so a model can
page through a large file without guessing how far it extends.

The unit does no containment reasoning of its own. It opens the file through the policy's per-call
`PathAccess`, which has the policy's lexical decision and then the file system (at the policy's security
level) confine the file actually opened, checks the file is text, and shapes the answer into a display form that
composes with the search, replace and cut tools. A link, a hard link or a protected name is refused by that
access with a message that says how to resolve it, and a file read under reduced guarantees says so in one fixed
note line at the end of the result.

#### Data Model

The class is static and holds no state. A constructed tool holds exactly one captured value — the
`PathPolicy` supplied at construction — and that value is immutable.

| Member | Type | Invariant |
| --------------------- | -------- | ------------------------------------------------------------ |
| `ToolName` | `string` | `text_file_read`; public constant; carries the family prefix |
| `ToolDescription` | `string` | Non-empty; the basis on which a model chooses this tool |
| `LineNumberDelimiter` | `string` | `\|`; display delimiter, never part of file content |
| `StreamBufferSize` | `int` | Byte buffer used while streaming a file's lines |
| Denial messages | `string` | Constants for a directory, a missing file; the rest come from the access |

Two ceilings from `PathPolicy.Limits` bound the operation. `MaxReadBytes` bounds the bytes
materialized to satisfy the requested read window — not the size of the file, which is streamed so
only the window is held in memory — and `MaxResultCharacters` is the budget for the rendered numbered
result. Both are inclusive — a window or result exactly at a ceiling is returned. Binary detection is
delegated to `TextFileBinaryGuard`, which sniffs only a leading window, so a file far larger than
`MaxReadBytes` is still classified and paged.

#### Key Methods

##### Create(PathPolicy policy)

Creates the tool. `internal` rather than public, because the pack is the unit of attachment and
`TextFilePack` is the only place the `text_file` family prefix is claimed.

**Preconditions:** `policy` is non-null; it is the policy the composition was built with.

**Algorithm:** validates `policy`, then returns
`GuardedToolFactory.Create(delegate, ToolName, ToolDescription)`. The delegate accepts `path`,
optional `startLine`, optional `lineCount`, and a cancellation token. The delegate is declared
`Task<object>` deliberately, because the tool returns a union of refusal or text.

**Postconditions:** the returned tool carries `ToolName`, carries a non-empty description, and is
governed by the supplied policy for the rest of its life.

##### The tool delegate: `(string? path = null, int? startLine = null, int? lineCount = null, ...)`

**Algorithm**, in this order, because the order is itself the contract:

1. An absent, empty or whitespace `path` is refused as `InvalidRequest`, naming the form a request
   should take.
2. A `startLine` less than one, or a `lineCount` less than zero, is refused as `InvalidRequest`.
3. `policy.Open()` creates the call's `PathAccess`, and `TryOpenRead(path, …)` runs the policy's lexical
   decision and then opens the file through the file system under the policy's security level. A
   refusal is returned as the access words it, with the tool's own text kept for the two plain cases
   below: a path that is a directory is refused as `InvalidRequest` with a plain statement of what was
   wrong, naming no other tool, and a non-existent file is refused as `TargetNotFound` with the same
   plain statement. Every other refusal (outside the grants, a protected pattern, a link, a hard link, a
   location with reduced guarantees) is `PathNotPermitted` carrying the access's message, which states how
   to resolve it and discloses no host absolute path.
4. A file whose leading bytes indicate binary content is refused as `UnsupportedMediaType` before
   decode. The sniff reads only a leading window of the already-open stream and seeks back to its start,
   so it never materializes a large file. When the
   extension is one the image family recognizes, the refusal redirects to `image_read`.
5. The file is streamed line by line from the open stream. Every line is counted so the header's `N` is
   the file's true
   total, but only the lines of the requested window are materialized, and their accumulated UTF-8
   bytes are bounded by `MaxReadBytes`.
6. If the window's bytes exceed `MaxReadBytes` — which an unranged read of a large file always does,
   because its window is the whole file — the request is refused as `ResourceTooLarge`. The refusal
   names the byte ceiling **and** the file's true total line count **and** directs the model to page
   with `startLine` and `lineCount`, so a large file is never a dead end.
7. Otherwise the window is rendered as a numbered listing. A rendered result longer than
   `MaxResultCharacters` is refused as `ResourceTooLarge`, naming the character ceiling.
8. Otherwise the rendered text is returned, followed by the fixed reduced-guarantees note line when the
   file was opened with reduced guarantees under `PathSecurity.AcceptReducedGuarantees`.

The policy and file system decisions precede every observation of the file's content, so a refused path never
discloses whether it exists beyond the plain not-found and directory cases the tool states. The reported path is
the one the policy resolved (as spelled), never the real location a link leads to.

##### RenderWindow(...)

Renders the materialized window into the model-facing form. The header is `path lines A-B of N`,
where `N` is the true total streamed to the end of the file. Each body line is the right-aligned
1-based number, the `|` delimiter, and the line's content without the line terminator. The reported
path mirrors the caller's dialect: relative when the caller addressed a working-directory file
relatively and the policy permits, otherwise absolute. The header's range and the line numbers are
computed as 64-bit values from the `int` start line, so a window that begins near the largest
`startLine` in a longer file is numbered without overflow; the path-independent part is
`RenderListing`, which the unit tests exercise directly.

A range beyond the end of the file is an honest empty window, not a refusal. For a file with ten
lines, `startLine` eleven renders `lines 11-10 of 10`. A zero `lineCount` also renders an empty
window. An empty file renders `lines 0-0 of 0`.

##### Streaming and binary detection

Lines are streamed through `TextLines.EnumerateLines`, which splits only on `\n` so a line the reader
numbers is the same line `TextLines.Split` numbers and the cut and paste tools address. Binary
detection is delegated to `TextFileBinaryGuard`, which sniffs a leading byte window before decode: a
recognized UTF byte-order mark means text; without a mark, a NUL byte means binary, and otherwise the
window must pass strict UTF-8 validation. Because both the sniff and the window stream read only what
they need, a file far larger than `MaxReadBytes` is still classified and paged.

#### Error Handling

Everything a model controls produces a returned refusal, never an exception. The only exception the
unit raises is `ArgumentNullException` for a null policy at construction, which is a programming
error in the composing application rather than anything a model can provoke.

File system failures are caught by an explicit classification — `IOException`,
`UnauthorizedAccessException`, `NotSupportedException`, `SecurityException` — and reported as an
`InvalidRequest` refusal. Cancellation is not classified, so a canceled read propagates as the
runtime expects.

**A large file is paged, and only an oversized result or an unranged large read is refused — always
with recourse.** `MaxReadBytes` bounds the bytes materialized for a window rather than gating the
file, so a model can page to any line of a file far larger than the read ceiling. A truncated window
would be an omission the model cannot detect, so an unranged read of a large file is refused instead,
naming the total line count and the paging arguments; a rendered window past `MaxResultCharacters` is
likewise refused, naming the character ceiling.

**A binary file is refused, never decoded into garbled text.** The binary sniff is subject to the
same access-failure classification as the decode, so a read failure during sniff becomes the ordinary
unreadable-file refusal rather than a thrown exception.

#### Dependencies

`PathPolicy` (through its per-call `PathAccess`, `PathFile` and `PathRefusal`) and `ToolLimits` for the decision and the
ceilings, `ToolResult` for every result it returns, and `GuardedToolFactory` for construction. It streams lines through
`TextLines` and detects binary content through `TextFileBinaryGuard`. For the binary image redirect — the one redirect
it still offers, because it states what the file is — it holds the name `image_read` and the extensions that tool reads
(`.png`, `.jpg`, `.jpeg`, `.gif`, `.webp`, `.pdf`, compared without regard to case) as private literals, because the
image family ships in the separate AgentKitToolsVisual package and this package references no imaging library. From the
Base Class Library: `StreamReader`, `StringBuilder`, and `Encoding` from `System.Text`; it probes the file system
through nothing but the access. `AIFunction`, from `Microsoft.Extensions.AI.Abstractions`, is the form the constructed
tool takes.

#### Callers

`TextFilePack.CreateTools` is the only caller of `Create`, and the constructed tool is invoked by the
agent runtime an application composed it into. Nothing else in this package calls the unit.
