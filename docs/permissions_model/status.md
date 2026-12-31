# Status

The permissions model is delivered in two steps of AgentKit issue 45. Step A has been merged and covers the read side.
Step B adds the write side on FileScope. The other sections specify the target model, so this section is the one that
says what is implemented: what each step delivers, where the code of step A differs from this specification, and the
open items. It describes the differences and does not fix them.

## Implemented by step A

| Area | What step A delivers |
| --- | --- |
| Levels | `PathSecurity`; default level 3; level 1 only as `PathPolicy.Unrestricted`, read-write or read-only |
| Flags | `AllowHardLinks` and `AcceptReducedGuarantees`, both off by default, applied through the file scope |
| Read scope | A read-only scope per call over every grant, at the policy's level, with no pin between calls |
| Read tools | Text read, search and copy-lines, markdown outline, `file_list`, image view and read, crop inputs |
| References | Files named inside a rendered document are read through the scope's resolver, at the level |
| Narrowing | `PathPolicy.Narrowed` and `AgentProfile.Access`; composition with an ancestor re-check; creation probe |
| Deny patterns | An AgentKit filter: FileScope glob syntax, ignoring case, a name matching at any depth (`GAP-6`) |
| Environment | Network and FAT refused unless opted in; `COPILOT_HOME` compared by identity |
| Refusals | AgentKit's own words, with how to resolve; another volume's grant shows its host path (`GAP-14`) |
| Removed | The file-access policy that always refused links in rendered documents (`VisualAccess`) |

## Added by step B

Step B depends on the FileScope release that adds link-aware writes, folder creation, move and deny patterns. The
minimum release is the one in the package reference of `DemaConsulting.AgentKit.Core`, which step B raises.

| Area | What step B adds |
| --- | --- |
| Write scope | A writable scope per call over the read-write folder grants; writes decided by it (`PERM-SCOPE-1`) |
| Writes at a link | Block refuses, Within writes through to a writable target, Follow replaces the name |
| Hard links | Levels 2 and 3 refuse a hard-linked target unless `AllowHardLinks`: copy-on-write (`PERM-LINK-3`) |
| Moves | A move is a name operation, through FileScope (`PERM-TOOL-MOVE`, `PERM-LINK-4`) |
| Create folder | `file_create_directory` through FileScope's folder creation (`PERM-TOOL-MKDIR`) |
| Removed code | The link pre-flights and hand-written temporary-file and move code of the write tools (`PERM-LINK-8`) |
| Deny patterns | FileScope applies them at levels 2 and 3, anchored at the deepest root (`PERM-DENY-5`) |
| File grants | A read-write single-file grant is refused with a clear message (`PERM-ACCESS-2`) |
| Tree delete | Block refuses a tree holding a link; Within and Follow remove it as a name (`PERM-TOOL-DELETE`) |
| Refusal text | No host absolute path reaches the model; another volume's grant is redacted (`PERM-REFUSE-3`) |
| Network refusal | The message names the granted root, the reason and the opt-in (`PERM-ENV-1`) |
| Documents | The user guide migration table and the release notes for the behavior changes |

The rules by step:

- Step A delivers in full: `PERM-LEVEL-1` to `PERM-LEVEL-4`, `PERM-ACCESS-1`, `PERM-SCOPE-2`, `PERM-DENY-1` to
  `PERM-DENY-3`, `PERM-NARROW-1` to `PERM-NARROW-5`, `PERM-NARROW-7`, `PERM-NARROW-9`, `PERM-REFUSE-1`, `PERM-TOOL-1`,
  `PERM-TOOL-2`, `PERM-TOOL-READ`, `PERM-TOOL-LIST`, `PERM-TOOL-REF`, `PERM-ENV-2` to `PERM-ENV-5`.
- Step A delivers with a gap: `PERM-SCOPE-1` and `PERM-SCOPE-3` (reads only), `PERM-NARROW-6` (`GAP-1`), `PERM-NARROW-8`
  (`GAP-8`), `PERM-DECIDE-1` and `PERM-DECIDE-2` (`GAP-5`), `PERM-DENY-5` (`GAP-6`), `PERM-ENV-1` (`GAP-12`),
  `PERM-ENV-6` (`GAP-11`), and `PERM-REFUSE-2` and `PERM-REFUSE-3` (`GAP-14`).
- Step B delivers: `PERM-ACCESS-2`, `PERM-SCOPE-1` and `PERM-SCOPE-3` for writes, `PERM-DENY-4`, `PERM-TOOL-CREATE`,
  `PERM-TOOL-REPLACE-1` to `PERM-TOOL-REPLACE-3`, `PERM-TOOL-DELETE`, `PERM-TOOL-MOVE`, `PERM-TOOL-MKDIR` and
  `PERM-LINK-1` to `PERM-LINK-8`. It also closes the gaps of `PERM-DENY-5` (`GAP-6`), `PERM-ENV-1` (`GAP-12`),
  `PERM-REFUSE-2` and `PERM-REFUSE-3` (`GAP-14`).

## Where the released code differs from this specification

The gaps below are differences between the owner decisions that this document records and the code of step A. With the
one exception that the note on `GAP-6` states, none of them lets a request through that the specification refuses: each
is a missing capability that step B adds, a check that is stricter or more conservative than the target, or (`GAP-14`)
a wording that tells the model more than the target allows.

| Gap | Specification | Released code (step A) | Handling |
| --- | --- | --- | --- |
| `GAP-1` | Ancestors re-check the entry by identity | Compares real-path text of both lookups | Fails closed; item d |
| `GAP-2` | Two scopes per call: read and write | A read scope only; the write decision is lexical | Step B |
| `GAP-3` | Link, hard-link and move rules by level | Text and file tools write in place, through links | Step B |
| `GAP-4` | No link rule of AgentKit's own | `LinkGuard`, `SubtreeGuard`, visual temp-and-rename remain | Step B |
| `GAP-5` | No decision on path text | Written-path grant check matches text; only refuses | Item h |
| `GAP-6` | Deny anchored at the deepest root | A name matches at any depth | Step B; item c |
| `GAP-7` | FileScope applies deny patterns | AgentKit applies them, at level 1 as well | Item b |
| `GAP-8` | An unreachable grant fails fast at creation | Probe at depth 0, existing roots, `Denied` only | Item e |
| `GAP-9` | The child's scope opens through its parent | Child scope opens by path; ancestors re-check | FileScope |
| `GAP-10` | A read-write single-file grant is refused | Accepted; no refusal and no message exist | Step B; item a |
| `GAP-11` | `COPILOT_HOME` compared by identity | Identity when both exist; text fallback if not | Section 7 |
| `GAP-12` | Refusal names root, reason, opt-in | Names the path as written; all three reasons | Step B |
| `GAP-13` | Level 1 only from an unrestricted policy | `PathSecurity` can hold `Follow` publicly | Same effect |
| `GAP-14` | No host absolute path in text | Another volume's grant shows its host path | Step B |

Notes on the gaps that need a sentence:

- **GAP-1 and GAP-9** have one cause: FileScope exposes no identity on an opened file and cannot open one scope through
  another. The comparison of two real paths is conservative, because a difference is a refusal.
- **GAP-5** is the first check on the path as written. It decides which grant a request matches, and it words the
  message. It can refuse a spelling the file system would accept, and it cannot permit a request on its own, so it
  cannot widen access. The owner confirms that this is acceptable as the addressing and message check, or step B
  replaces it with a query to the scope.
- **GAP-6** is a difference in what a name means. The filter of step A tests every name of the path as written, folders
  above the grant's root included, and on the real path the root's own name and every name below it, so a pattern such
  as `.git` withholds everything inside a folder of that name at any depth. The decision (`PERM-DENY-5`) anchors a
  pattern at the deepest root that contains the entry and matches the path below it, as FileScope does, so `.git` is
  withheld at the top of the root only and `**/.git` at any depth. Step A is stricter for a plain name and **looser for
  a pattern that contains a separator**: it tests single names, so a pattern such as `secrets/keys` never matches there.
  That is the one place where step A lets through a name the specification withholds, and a host must not rely on such
  a pattern until step B. A pattern of the form `**/name` behaves the same under both.
- **GAP-3 and GAP-4** concern how a write reaches the disk. The text and file tools write in place through `System.IO`
  and follow links, whereas the visual tools (`diagram_render` with `save_as`, `image_crop`, `image_auto_crop`) already
  write to a temporary file and rename it, and that code is what `GAP-4` lists.
- **GAP-12** is a difference in wording. `PERM-ENV-1` is written as a contract that the message names the granted root,
  the reason that applies and the opt-in. Step A names the opt-in, `PathSecurity.AcceptReducedGuarantees`, and it gives
  all three reasons together (a network share, a FAT file system or a file system not known to be local) rather than the
  one that applies, because FileScope reports one fault for all three. It names the path as the request spelled it
  (relative to the working directory when it lies under it) and not the root; when a scope cannot be created at all it
  names the location the scope reported, or "a permitted location" when it reported none. Step B names the granted root
  and the reason that applies. The reason is worded from what the root's volume reports, a lookup for the message only;
  the refusal itself is FileScope's decision.
- **GAP-14** is a disclosure. Step A describes a location relative to the working directory so that no host layout
  appears, and where a location has no relative form (it lies on another volume) it falls back to the absolute path. The
  fallback is in the description of a grant (`PathRule.Describe`), which the list of permitted locations in every denial
  uses, and in `PathPolicy.DescribeLocation`, which `PathAccess` uses to word a missing root and a scope that could not
  be created. A path the model wrote itself is echoed as written and is not part of the gap. `PERM-REFUSE-3` removes the
  fallback: step B redacts such a location to a stand-in. The gap discloses a path the host already granted and permits
  nothing, and it contradicts the claim of `PERM-REFUSE-2` until step B lands.

## Open items

Each item is owner-decidable or depends on FileScope. Items a, b and h need an answer before step B is reviewed. Items c
and j are decided and are kept here, with their letters, as the record of the decision.

- **a. A read-write single-file grant.** This document requires such a grant to be **refused with a clear message until
  FileScope supports in-place writes** (`ReplaceInPlace`). A file root cannot be written through its own grant, and a
  scope never destroys or moves a root (FileScope rule C16), so a write through a file root cannot be made safe today.
  Step B adds the refusal and decides where it is raised, at construction or at the first write.
- **b. Level-1 deny patterns.** FileScope refuses deny patterns where links are followed, so a level-1 policy keeps an
  AgentKit filter permanently. It is a stated exception to "FileScope applies the patterns" (`PERM-DENY-4`).
- **c. Deny-pattern meaning. Decided.** A pattern is anchored at the deepest root that contains the entry's real path,
  as FileScope's deny patterns are, and matched against the path below that root (`PERM-DENY-5`). A name at any depth is
  written with a leading `**/`. AgentKit's filter of step A matches a name at any depth, which is `GAP-6`; a host's
  existing patterns are re-checked when step B lands, because a plain name then matches at the top of the root only.
- **d. Identity in the ancestor re-check.** Either FileScope exposes an identity on the opened file, or the comparison
  of real paths is accepted as a stated residual.
- **e. The composition probe.** It covers depth 0 and existing roots only. Whether deeper levels, and roots that do not
  yet exist, should be probed is open; today they are inert and never wider.
- **f. Lost updates.** A read-modify-write tool can overwrite another writer's change until FileScope has an in-place
  rewrite with change detection.
- **g. Nested roots.** A root nested inside another grant through a link is a FileScope matter, and its handling lands
  there.
- **h. The FileScope Security Model.** This document restates a few of its rules, the fault order among them. They are
  to be re-checked against the published model, and `GAP-5` decided, before step B is reviewed.
- **i. Withheld names in a listing.** FileScope reports a denied entry in a listing, whereas step A leaves it out. What
  `file_list` shows the model is for step B to decide.
- **j. A tree delete over a link at level 3. Decided.** FileScope's tree delete refuses at level 3 (Block) when the tree
  contains a link, consistent with refusing a link named directly. At level 2 (Within) and level 1 (Follow) such a link
  is removed as a name and never followed (`PERM-TOOL-DELETE`, `PERM-LINK-5`). Earlier design notes expected a refusal,
  and this is the decision that confirms it.
