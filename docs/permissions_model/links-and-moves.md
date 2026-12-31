# Links, Hard Links, Moves and Deletes

This section summarizes how links and the operations that touch them behave. It is a summary: the *FileScope Security
Model* holds the exact rules, one for each operation and each level, and wins wherever the two differ. AgentKit
describes what the model and the host see. What follows is the target model: how writes, hard-linked writes, moves and
deletes treat a link is the behavior of step B, and the write tools of step A still write in place and follow links
(section 10, `GAP-3`).

## Three kinds of operation at a link

A path can end at a link, and what happens depends on what the operation does with the entry. FileScope sorts every
operation into one of three groups, and AgentKit inherits the sorting:

- **Content-using operations** read or write the content that the name leads to. They follow the link mode of the level:
  a link is followed, followed only to a target under a root, or refused. Reading and writing a file are in this group.
- **Entry-defining operations** act on the entry the name is, not on what it leads to. Deleting a link removes the link,
  and moving a link moves the link. They never follow it.
- **Exclusive create** never follows anything. It is refused if any entry exists at the name, a link included.

- **PERM-LINK-1** An operation that uses content is governed by the level's link mode, an operation whose meaning is the
  entry acts on the entry, and an exclusive create never follows a link.

## Writing to a link name

When a write names a link, the level decides (`PERM-TOOL-REPLACE-2`):

| Level | A write to a name that is a link |
| --- | --- |
| 3, Block | Refused. A write never replaces a link silently. |
| 2, Within | Written through, only to a target under a writable root of the same scope. The link stays. |
| 1, Follow | The name is replaced by a regular file. The link's target is never written. |

At level 2 the write replaces the **target** atomically, and the link survives, which is the reason the owner gave for
the rule: a link such as `latest` keeps pointing at the file. Where the target is not under a writable root of the write
scope, the write is refused. A link into a read-only grant is such a case.

- **PERM-LINK-2** A write to a link name is refused at level 3, written through to a target under a writable root of the
  same scope at level 2, and replaces the name without writing through at level 1.

## Hard links

A hard link is a second name for one file. It has no path that points outside a root, so it cannot be recognized as an
escape from the name alone, and writing to it would also change the file under the other name.

- **PERM-LINK-3** A hard-linked file is refused for reading, writing, deleting and moving at levels 2 and 3, unless
  `AllowHardLinks`. With the flag, a write replaces the name with a new file, so the other names keep the old content
  and the share is broken. A write never goes in place, at any level, so a hard link is never a way to change a file
  under another name. At level 1 hard-linked files are always allowed, and writes replace the name.

The rule applies at the target of a write-through, too: at level 2 a link whose target is hard-linked is refused unless
the flag is on.

## Moves

A move is a name operation (`PERM-TOOL-MOVE`). It renames an entry and writes no content, so it cannot put content at a
link's target, and it is decided on the names involved and not on what a link leads to. A link is moved as a name at
levels 1 and 2 and refused at level 3. A file overwrites a file only when the caller asked, and then it replaces the
entry as a name; a folder never replaces anything. A move across file systems is refused instead of being turned into a
copy. A move does not re-examine what lies inside a moved folder, because the level decides again when each entry is
used.

- **PERM-LINK-4** A move is a name operation. It never follows a link, never copies, and never writes through.

## Deletes

Deleting names an entry and removes that entry. It never follows a link, so a link is removed as a link and its target
is untouched. A tree delete walks the tree and never follows a link inside it. What it does with the link follows the
level, and is the same as for a link named directly:

| Level | A link named directly | A link inside a tree that is deleted |
| --- | --- | --- |
| 3, Block | Refused. | The delete is refused: the tree contains a link. |
| 2, Within | The link is removed as a name. | The link is removed as a name, never followed. |
| 1, Follow | The link is removed as a name. | The link is removed as a name, never followed. |

At level 3 this follows the owner decision that Block refuses a link for a delete, named directly or met in a tree. A
hard-linked name is refused at levels 2 and 3 unless `AllowHardLinks`.

- **PERM-LINK-5** A delete never follows a link. A link, named directly or met inside a tree, is removed as a name at
  levels 1 and 2 and refused at level 3.

## Roots are never destroyed or moved

A scope never destroys or moves a root (FileScope rule C16). A root, and any folder that holds a root, cannot be deleted
or moved through the scope, and the file of a file root cannot be changed through its own grant. This is why step B
refuses a read-write single-file grant until FileScope supports in-place writes (section 10).

- **PERM-LINK-6** No tool deletes or moves a root or a folder holding one, and no tool changes the file of a file root.

## Which fault wins

An operation can fail in several ways at once: the path walk meets a link, the final name is a hard-linked file, the
file system is a network share. FileScope fixes the order in which it looks, so the model gets one reason and the reason
is the same on every run. The order is: the scope's own gates (for example, a read-only scope), then the walk of the
path, and the first fault of the walk wins, then the final name, then the checks of the operation. A read-only scope
refuses a change before anything about links is examined, so a refusal for the access never leaks what lies behind it.

- **PERM-LINK-7** The fault order of FileScope applies and AgentKit adds none: gates, then the path walk (its first
  fault), then the final name, then the checks of the operation.

## What the model reads

AgentKit turns each FileScope fault into one message in its own words. In the specified behavior the message never
contains a host absolute path or a link target (`PERM-REFUSE-3`); step A still shows the host path of a grant on another
volume (`GAP-14`).

| FileScope fault | What the refusal tells the model |
| --- | --- |
| A link was refused | The link, as written. Level 3 refuses links; use level 2 and grant the target, or level 1. |
| Outside the roots | The path, or a link on it, leads outside every permitted location. |
| A hard link was refused | Levels 2 and 3: the file has several names; set `AllowHardLinks`, or choose level 1. |
| Network or reduced refused | The granted root, the reason, and `AcceptReducedGuarantees` (step B, `GAP-12`). |
| Denied by a pattern | The name is withheld by a pattern; choose another file, or ask to narrow it. |
| Exists | Something is already at the name; choose a new name, or ask for overwrite where it exists. |
| Not found | The path does not exist, or the granted location it is under does not yet exist. |

- **PERM-LINK-8** AgentKit has no link rule of its own. No tool carries a link check, a link pre-flight, a hand-written
  temporary file or a hand-written move; FileScope decides, and AgentKit words the result.

The last rule is a statement about the target. The released read side already obeys it. The write tools of the current
release still carry link pre-flight checks and in-place writes, which step B removes (section 10).
