# Concepts

This section defines the vocabulary of the model. Each concept has a short definition, the reason it exists and a small
example. The rules at the end of each concept carry identifiers that the rest of the document and section 10 refer to.

## Policy

A **policy** (`PathPolicy`) is what a host hands to a tool pack. It holds four things:

- a **working directory**, the anchor a relative path is resolved against; it carries no permission of its own;
- zero or more **grants**, each a location with its own access;
- exactly one **security level**;
- the resource **limits** every tool under the policy observes.

A policy is immutable. Once a host has built it, nothing can loosen it, and it is safe to share between threads and
agents.

The working directory and the grants are kept apart on purpose. A host can anchor relative paths in a folder it grants
nothing, and a model that asks for `notes.txt` then gets a clear refusal that names what is permitted, instead of a
silent success. A policy with no grants is valid: it permits nothing.

For example, a host that wants an agent to work in one folder writes the grant explicitly:

```csharp
var policy = new PathPolicy("/workspace", [PathRule.ReadWrite("/workspace")]);
```

## Security level

The **security level** says what a link may do, and it is a property of the whole policy, not of a grant. AgentKit
offers exactly FileScope's three levels (type `PathSecurity`, setting `LinkMode`):

| Level | Name | `LinkMode` | What it means |
| --- | --- | --- | --- |
| 1 | Trusted | `Follow` | No roots. The host trusts the whole file system. Links are followed. |
| 2 | Within | `Within` | Roots. A link is followed only when it leads to a target under a root. |
| 3 | Block | `Block` | Roots. Any link is refused. This is the default. |

Level 1 comes in two forms, read-write and read-only ("read anything, write nothing"), chosen when the policy is built
(`PathPolicy.Unrestricted`). Because level 1 has no roots, a policy cannot mix "may read anything" with rooted grants.
Anything a host means by "anywhere" is level 1, and nothing else: there is no grant that means "everywhere".

Two flags apply at levels 2 and 3 and are off by default. `AllowHardLinks` admits a file that has more than one name,
which has no path that points outside a root and so cannot be recognized as an escape. `AcceptReducedGuarantees` admits
a location the file system cannot be checked as strictly on (section 7). A host can switch each on, and each switch is
an explicit act in its code. No further flag exists, and none is added unless a real consumer needs it and gives the
evidence.

Why exactly three levels, and why one per policy? A level is a promise the host can state in a sentence, and a promise
that varies per grant or per tool cannot be stated at all. Keeping the level on the policy also means a host that wants
links followed does not have to restate its grants, and a grant cannot carry a looser rule than the policy around it.

- **PERM-LEVEL-1** A policy has exactly one security level. The default is level 3 (`Block`), with both flags off.
- **PERM-LEVEL-2** Level 1 has no roots and exists only as an unrestricted policy, read-write or read-only. A level-1
  policy has no rooted grants, and a policy with rooted grants is never level 1. (Internally an unrestricted policy
  holds one rule that has no root; that rule is not public and cannot be written by a host.)
- **PERM-LEVEL-3** No grant means "anywhere". A host that wants an agent to reach any file the process can reach uses
  level 1, and accepts that level 1 is no boundary.
- **PERM-LEVEL-4** Hard-linked files, and locations that cannot be checked as strictly, are refused at levels 2 and 3
  unless the host switched the matching flag on.

## Grant and access

A **grant** (`PathRule`) is one location plus the **access** that location carries: read-only or read-write.
Read-write implies read, and a read-only grant never authorizes a write. "Read here, write there" is two grants.

Each grant also carries its own **deny patterns** (see below). The access belongs to the grant, not to the policy, so a
single policy can read a source folder and write an output folder:

```csharp
PathRule.ReadOnly("/workspace/src")
PathRule.ReadWrite("/workspace/out")
```

A grant whose location is a single **file** is read-only. FileScope admits one name through such a root and does not
let a scope change it, and FileScope has no in-place write that would make a writable file root meaningful. Step B
therefore refuses a read-write grant on a single file **with a clear message** until FileScope supports in-place
writes, and a host that wants an agent to edit one file grants its folder instead. Step A does not yet refuse such a
grant (section 10, `GAP-10`).

- **PERM-ACCESS-1** Each grant carries its own access. Read-write implies read; read-only never permits a write.
- **PERM-ACCESS-2** A read-write grant on a single file is refused with a clear message that says to grant the folder.
  Until FileScope supports in-place writes, no policy can write through a file root. Where the refusal is raised, at
  construction or at the first write, is left to step B.

## Scope pair

In the target model, every tool call builds two FileScope scopes, because a FileScope scope is either read-only or
writable as a whole and cannot give one root a different access from another:

- the **read scope** covers every grant, read-write grants included, and is read-only;
- the **write scope** covers only the read-write folder grants, and is writable.

A read goes through the read scope. A write goes through the write scope. A tool that reads one file and writes another,
such as a copy, uses one of each. Step A builds the read scope only, and the released write tools decide on the written
path (section 10, `GAP-2`); the write scope is part of step B.

The pair has a consequence that matters at level 2. A link is followed only when its target lies under a root **of the
scope doing the operation**. A link from one grant into another is followed by a read when the target is in any grant,
but followed by a write only when the target is in a read-write grant. Once step B lands, a write through a link into a
read-only grant is therefore refused, even though a read through the same link works.

Both scopes are created and released inside the call (`PathPolicy.Open`, which returns a `PathAccess`; today it holds
the read scope). Nothing is
pinned or remembered between calls, so a host can create, replace or remove a granted folder between calls and the next
call sees the folder as it then is. The price is stated plainly: a scope trusts a root and the folders above it at the
moment it is created. A host must therefore not nest one grant inside another through a link, because content under the
outer grant could redirect the inner one. Handling nested roots belongs to FileScope.

- **PERM-SCOPE-1** Each call has a read scope over every grant (read-only) and a write scope over the read-write folder
  grants. A write is never decided by the read scope.
- **PERM-SCOPE-2** Scopes live for one call. AgentKit pins nothing between calls.
- **PERM-SCOPE-3** At level 2, a link is followed only to a target under a root of the scope that performs the
  operation.

## Deny patterns

A **deny pattern** withholds names inside a granted location, for example `**/*.pem`, `**/.env*` or `**/.git`. A pattern
uses FileScope's glob syntax, and it is matched **ignoring case, against the real path of the entry that was opened**,
never against the spelling the model wrote. A differently spelled request, a link, or an upper-case name on a
case-sensitive file system therefore cannot dodge it: `**/*.pem` withholds `KEY.PEM` on Linux too. A pattern that is not
a valid glob is refused when the grant is created.

A pattern is **anchored at the deepest root**, which is the decision of this document; the filter of step A does not yet
follow it, as the end of this section says. The deepest root is the grant root that contains the entry's real path most
deeply. It is
matched against the path of the entry below that root, so the names above the root, and the root itself, take no part,
and a pattern that names a folder withholds everything inside it. Because the pattern starts at the root, a pattern
written without a leading `**/` matches only at the top of the root, and a name at any depth is written with
`**/`. When grants overlap, the deepest one is the anchor, so an entry is anchored once.

For example, a grant of `/work` with the patterns `secrets` and `**/.git` withholds `/work/secrets/a.txt` (below the
folder `secrets` at the top of the root), `/work/.git/config` and `/work/app/.git/config` (the `.git` folder at any
depth). It does not withhold `/work/app/secrets/a.txt`, because `secrets` is anchored at the root and the folder is not
at its top. A host that wants that file withheld too writes `**/secrets`.

Deny patterns only narrow. They can refuse what the level allows and can never permit what the level refuses. A refusal
caused by a pattern says so, and tells the model to choose another file or to ask the host to narrow the pattern; it
names no host path and no pattern.

Where the work is done changes over time. Today a filter inside AgentKit applies the patterns, to the written path and
to the real path of the opened file. The target is FileScope's own deny patterns, which FileScope applies on the real
path at levels 2 and 3 and refuses to accept at level 1, where no boundary exists. Level 1 therefore keeps an AgentKit
filter permanently. The anchoring above is the decision for both. The filter of step A does not yet follow it, because
it matches a name at any depth (section 10, `GAP-6`), so a host's patterns are written for the anchored meaning and
re-checked when step B lands.

- **PERM-DENY-1** Patterns use FileScope glob syntax and ignore case on every platform.
- **PERM-DENY-2** A pattern is decided on the real path of the opened entry. The written path may refine the message and
  never grants anything.
- **PERM-DENY-3** Patterns only narrow: a pattern never permits what the level, the roots or the access refuse.
- **PERM-DENY-4** At levels 2 and 3 FileScope applies the patterns. At level 1, where FileScope refuses them, AgentKit
  applies them.
- **PERM-DENY-5** A pattern is anchored at the deepest root that contains the real path of the entry, as FileScope's
  deny patterns are, and is matched against the path below that root. The names above the root and the root itself take
  no part, and a name at any depth is written with a leading `**/`. Level 1 has no roots: the filter AgentKit keeps
  there matches the whole real path from the file system root, so a name at any depth is written with `**/` there too.

## Profile and sub-agent

An agent can delegate work to a **sub-agent**, and a **profile** (`AgentProfile`) describes it: its name, its
instructions, which tools it gets, and optionally its own grants, a security level and an access cap. The sub-agent runs
under a **narrowed policy** (`PathPolicy.Narrowed`), derived from its parent's. A narrowed policy can only be as strict
as its parent's or stricter, in every respect. Section 3 states the order; section 4 explains how the narrowed policy is
composed with its parent's.

## Refusal

A **refusal** is a returned value, never an exception. An exception while a model calls a tool ends the agent's turn and
leaves it with no way forward, whereas a returned refusal lets the model read the reason and pick a permitted path.
A refusal states what was asked for, why it was refused, and how to resolve it, which means which level or flag the host
could change, or that an unrestricted policy exists. It never contains a host absolute path or the location a link leads
to. It is worded by AgentKit, because FileScope's own messages embed the path as AgentKit passed it.

The same is specified for the grants a refusal lists. A grant is named by its location relative to the working
directory. A grant that has no relative form, because it lies on another volume, is named by a stand-in that carries its
access, such as `a location on another volume (read-write)`, since naming it would show the model the host's layout.
Step A still names such a grant by its absolute path (section 10, `GAP-14`); step B removes that fallback. The host
already holds every path it granted, and text meant for the host's own developer, such as the exception for a policy
built wrongly, may carry full paths; none of that is returned to the model.

- **PERM-REFUSE-1** Every refusal is a returned value. Only programming errors, such as a missing grant list, are
  exceptions.
- **PERM-REFUSE-2** A refusal names the request as the model wrote it or a location relative to the working directory,
  never a host absolute path and never a link target, and says how to resolve it.
- **PERM-REFUSE-3** No text returned to the model contains a host absolute path, whichever grant it names. A grant, a
  missing or unreadable root, or a location in a result that has no relative form to the working directory is redacted
  to a stand-in, never written out. A path the model wrote itself is echoed as it wrote it.

## Two decision principles

Two principles run through every rule below.

**Security decisions never compare path text.** Whether one path is the same as, or inside, another is decided by the
file system on the entry itself: by file identity, or by the real path of an opened handle. The text a model wrote is
the source of a message and a quick first check that can only refuse, and never the reason something is permitted. Prior
art shows what happens otherwise (section 9).

**The file system has the last word on a read, and the write follows the same rule.** A path that AgentKit's first,
written-path check accepts is still judged by FileScope on the file actually opened. The second check can only narrow.
Step A does this for reads; the writes follow with step B.

- **PERM-DECIDE-1** A security decision never rests on comparing path text. Identity, or the real path of an opened
  entry, decides.
- **PERM-DECIDE-2** The check on the path as written can refuse and can never permit by itself; FileScope decides on the
  entry.

## Terms in both documents

| AgentKit term | FileScope term |
| --- | --- |
| Level 1, Level 2, Level 3 | `Follow`, `Within`, `Block` |
| Grant, root | Root (a folder root, or a file root for a single file) |
| Read scope, write scope | A `Scope` created read-only, and a writable `Scope` |
| Hard links allowed | `AllowHardLinks` |
| Reduced guarantees accepted | `AcceptReducedGuarantees` |
| Deny pattern | Deny pattern (glob), matched on the real path |
