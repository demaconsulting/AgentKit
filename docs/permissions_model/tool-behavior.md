# Per-Tool Behavior

This section states what each built-in file tool may do at each security level. The tools fall into a handful of
operation classes, and every tool in a class behaves the same way, so the section gives the tools and their classes
first and then the behavior of each class.

A tool never decides a path question itself. It asks the policy, receives either an opened file or a refusal, and
reports the result; the confinement lives in one place.

- **PERM-TOOL-1** A tool makes no path decision of its own. It asks the policy's access for the file, the listing or the
  write, and relays the result or the refusal.
- **PERM-TOOL-2** A tool that can only write is not published when no grant of the policy, and of every ancestor, is
  read-write. The model is not offered a tool whose every call would be refused.

## The tools and their classes

The tool names are the names the model sees. The last column says which step of issue 45 delivers the behavior described
below: step A (read side, already merged) or step B (write side, specified here and not yet implemented).

| Tool | Class | Needs | Step |
| --- | --- | --- | --- |
| `text_file_read` | Read | read | A |
| `text_file_search` | Read, List | read | A |
| `text_file_copy_lines` | Read | read | A |
| `markdown_outline` | Read | read | A |
| `image_read` | Read | read | A |
| `image_view` | Read, References | read | A |
| `file_list` | List | read | A |
| `diagram_render`, input and references | Read, References | read | A |
| `diagram_render`, `save_as` | Replace | read-write | B |
| `image_crop`, `image_auto_crop`, input | Read | read | A |
| `image_crop`, `image_auto_crop`, output | Create | read-write | B |
| `file_copy`, source | Read | read | A |
| `file_copy`, destination | Create, or Replace | read-write | B |
| `text_file_create` | Create | read-write | B |
| `text_file_write`, `text_file_replace` | Replace | read-write | B |
| `text_file_cut_lines`, `text_file_paste_lines` | Replace | read-write | B |
| `file_delete`, `file_delete_directory` | Delete | read-write | B |
| `file_move`, `file_move_directory` | Move | read-write | B |
| `file_create_directory` | Create folder | read-write | B |
| `agent_run` | Compose | none of its own | A |

The classes Create, Replace, Delete, Move and Create folder below, and the rules of the same names, specify step B. The
write tools of step A still decide lexically and write in place, through links (section 10, `GAP-2` and `GAP-3`), so
what those classes say about links, atomic replacement and exclusive creation is the target and not today's behavior.

The remaining tools do no path I/O and are outside this section: `diagram_help`, the `memory_*` tools, the `todo_*`
tools and the `tool_output_*` tools work on memory, on help text or on output the host already holds.

## Read

Used by every tool that opens a file to read it, including the source of a copy.

- **PERM-TOOL-READ** At level 1, links are followed and a hard-linked file is readable. At level 2, a link is followed
  only to a target under a root of the read scope, and a hard-linked file is refused unless `AllowHardLinks`. At level
  3, every link is refused, and a hard-linked file is refused unless `AllowHardLinks`.

In every case the file must lie under a grant, must not match a deny pattern, and, at levels 2 and 3, must be on a file
system the scope can check strictly unless `AcceptReducedGuarantees` is set. A location that does not exist is not
granted, and the refusal says so. Read-modify-write tools read through this same rule before they write.

## List

Used by `file_list` and by the walk of `text_file_search`.

- **PERM-TOOL-LIST** A listing never enters a link, at any level. A link to a file is listed only when the level follows
  it and every ancestor of a sub-agent confirms the file it leads to. A hard-linked file is listed as a file at every
  level. At levels 2 and 3 it is refused when it is read, unless `AllowHardLinks`, and at level 1 it is readable,
  because opening each entry to count its names would cost far more than the listing.

A name that a deny pattern withholds is not offered to the model as a file it can read. A listing is a snapshot: each
file is decided again when it is opened.

## Create

Used where a tool must not replace anything: `text_file_create`, the output of `image_crop` and `image_auto_crop`, and
the destination of `file_copy` when overwrite is not requested.

- **PERM-TOOL-CREATE** A create is exclusive. It is refused if anything exists at the name, a link or a folder included,
  and it never follows a link at the name, at any level. A link or hard link on the way is judged by the level exactly
  as for a write (see Replace).

At level 1, a link among the folders on the way is followed and the new file lands where the link leads. That is the
documented weakness of level 1, which is a trusted mode and no boundary. At level 2 the target folder must lie under a
writable root of the write scope. At level 3 a link on the way is refused.

## Replace

Used where a tool writes to a name that may already exist: `text_file_write`, `text_file_replace`,
`text_file_cut_lines`, `text_file_paste_lines`, the `save_as` of `diagram_render`, and `file_copy` with overwrite. This
class holds the one decision the owner took on writing through links.

- **PERM-TOOL-REPLACE-1** The write replaces its destination by writing a new file and renaming it into place. Nothing
  is written in place and nothing is truncated, so a reader never sees a half-written file.
- **PERM-TOOL-REPLACE-2** Level 3 refuses a write whose name is a link. Level 2 writes through a link only to a target
  under a writable root of the same write scope: the link stays and its **target** is atomically replaced, and any other
  link is refused. Level 1 replaces the name: the link is replaced by a regular file and its target is never written.
- **PERM-TOOL-REPLACE-3** A write whose target is a hard-linked file is refused at levels 2 and 3 unless
  `AllowHardLinks`. With the flag, and at level 1, the name is replaced and the other names of the file keep the old
  content. A write is never done in place, so the share is broken and never written through.

Three consequences are worth stating. First, "never silently replace a user's link": at levels 2 and 3 the link survives
a write, or the write is refused. Second, a host at level 1 that wants to edit the file a link points to must name the
real path explicitly. Third, an edit that reads, changes and writes (`text_file_replace`, `text_file_cut_lines`,
`text_file_paste_lines`) is an atomic replacement of the name or target, so another writer's change made in between is a
lost update; this is a documented residual until FileScope has an in-place rewrite with change detection.

With step B, a new file keeps the permission bits of the file it replaces, without the setuid, setgid and sticky bits.
Ownership, access control lists and extended attributes are not preserved, because the file is a new one. A write or a
create at or below a name that a deny pattern withholds is refused, whatever the level.

## Delete

Used by `file_delete` and `file_delete_directory`.

- **PERM-TOOL-DELETE** A delete acts on the entry it names and never follows a link. Naming a link removes the link, and
  never its target, at levels 1 and 2, and is refused at level 3. Naming a hard-linked file is refused at levels 2 and 3
  unless `AllowHardLinks`. A root, or a folder that holds a root, is never deleted, and a file root cannot be deleted
  through its own grant. A tree delete treats a link inside the tree the same way: at levels 1 and 2 it is removed as a
  name and never followed, and at level 3 the delete is refused when the tree contains a link.

`file_delete_directory` removes a tree. The tree walk never follows a link. At level 3 a tree that contains a link is
refused, consistent with refusing a link named directly (`PERM-LINK-5`); the refusal names the link as written, and the
tool's counts and partial-progress report say what, if anything, was removed before the link was met. The tool keeps its
own entry limit, its counts and its partial-progress report. A deny pattern is checked for each entry, and the tree is
not removed if any entry in it is withheld.

## Move

Used by `file_move` and `file_move_directory`. A move is a **name** operation, and the difference from a write matters.

- **PERM-TOOL-MOVE** A move renames an entry and writes no content. Level 3 refuses a link as source or destination.
  Levels 1 and 2 move a link as a name. A destination is replaced only when the caller asked for overwrite, and a file
  replaces a file as a name, so a link at the destination is replaced and never followed. A folder never replaces
  anything. A move is refused across file systems (nothing is copied), for a root or a folder holding a root, into or
  out of a read-only root, onto itself, and for a folder into its own subtree. At levels 2 and 3 a move is also refused
  for a hard-linked name, unless `AllowHardLinks`; at level 1 a hard-linked name is moved like any other file.

Because a move changes names and never puts content at a link's target, it cannot become a write-through. A deny pattern
is checked on both ends: a move of a withheld entry, or into a withheld area, is refused.

## Create folder

Used by `file_create_directory`.

- **PERM-TOOL-MKDIR** Creating a folder is idempotent: the folder and its missing parents are created, and an existing
  folder is success. Nothing is ever created along the target of a link, and only the folders of the path the caller
  wrote are created. A file at the name is refused as existing. Level 3 refuses a link at the name. A root named
  directly is a success that does nothing, and a file root or a read-only policy is refused.

## References inside rendered documents

`image_view` and `diagram_render` draw documents that refer to other files: an image inside an SVG, a PlantUML include,
a Vega-Lite `data.url`, an OpenSCAD include or use. Each referenced file is a read.

- **PERM-TOOL-REF** A reference is read through the read scope's resolver with the policy's level, grants and deny
  patterns, and a sub-agent's ancestors confirm it. A reference may not reach anything a direct read of the same path
  would be refused.

At level 3 nothing changes from a direct read; at level 2 a reference may follow a link whose target is under a root.

## Compose

`agent_run` starts a sub-agent. Its path behavior is composition (section 4): the sub-agent's tools run under the
narrowed policy, so every class above applies to them with the ancestors asked as well.

## What the model sees

A refusal names the request as written, the reason and how to resolve it, and never a host absolute path or the target
of a link (`PERM-REFUSE-2`, `PERM-REFUSE-3`). A grant that has no relative form is named by a stand-in (step A still
shows its host path, `GAP-14`). The messages are
AgentKit's own and keep the wording the model already knows for a missing file or a directory. A result read with
reduced guarantees says so in one fixed line.
