# Composition and Narrowing

A sub-agent's policy is not checked against its parent's by comparing the two. It is **composed** with it: every request
the sub-agent makes must pass the sub-agent's own policy and each of its ancestors' policies, and each of those
decisions is made by the file system on the entry that is actually opened. The figure shows the chain for one read, and
the rest of this section explains it and works through six examples.

![Composed check of a sub-agent's read: four steps must agree, and any refusal ends the call](composition.mmd){width=100%}

## Why composition and not comparison

The obvious design computes whether the child's grants are "covered" by the parent's, and then trusts the answer. That
design needs a second implementation of containment and of pattern matching beside the one FileScope has, and the second
one must be right about links, case, normalization and spellings on every platform. It would stay one platform detail
away from the next bypass.

Composition has no second implementation. A child that is configured wrongly can only be **inert**, because the
effective reach is the intersection of independent decisions. A grant that lies outside the parent, or leads there
through a link, yields entries the parent refuses. A parent's deny pattern keeps withholding whether or not the child
repeats it, and a child cannot replace `**/*.pem` with a different spelling, because nothing compares the two lists.

## The steps of the chain

For a read the sub-agent makes, in order:

1. **The child's own policy** checks the path as written: the child's grants, its access, and its deny patterns. This
   check can refuse. It is the source of the message the model reads, and it never permits on its own.
2. **The child's scope** opens the entry at the child's level, inside the child's roots. The content is read only from
   this handle.
3. **Each ancestor, nearest first,** looks at the same entry through its own scope, which applies the ancestor's level,
   roots, link rule, hard-link rule and reduced-guarantee rule. The ancestor must allow the entry, and its scope and the
   child's scope must identify the same entry. A level-1 ancestor has no roots and contributes only its deny patterns.
4. **The deny patterns of every level** are applied to the real path of the entry, each level anchoring its patterns at
   the deepest root of its own grants that contains the entry (`PERM-DENY-5`; the filter of step A matches a name at any
   depth instead, `GAP-6`). The result is a union: a name withheld at any level is withheld.

The specification is that the child's scope opens through its parent and that every ancestor re-checks the entry by
identity, so nothing the child opens is used until every ancestor has agreed. The ancestor's query is a metadata query,
never a second read of the content. If any step refuses, the handle is closed unread and the model receives the refusal
of the level that refused, with how to resolve it. Nothing is remembered between calls. FileScope cannot yet open one
scope through another, so the released code opens the entry with the child's scope and then asks each ancestor about it;
the guarantee a caller sees is the same, and section 10 records the difference.

- **PERM-NARROW-5** A request by a sub-agent is allowed only if the sub-agent's own policy and every ancestor's policy
  allow it, each decided by its own scope on the opened entry. The effective reach is the intersection.
- **PERM-NARROW-6** The ancestors re-check the entry that the child's scope opened, by file identity. A disagreement
  between the two lookups is a refusal, not a retry.
- **PERM-NARROW-7** The deny patterns of every level apply together. A child can neither drop nor replace a pattern of
  an ancestor.
- **PERM-NARROW-8** A sub-agent's grant that no ancestor can reach is reported when the sub-agent is created, not
  first when the model hits it. A grant whose location does not yet exist is not checked then, and every request is
  still decided by the ancestors when it happens.
- **PERM-NARROW-9** The public surface for narrowing is `PathPolicy.Narrowed` and the `Access` setting of
  `AgentProfile`. Both can only narrow.

## Failing fast

Because an unreachable grant is inert, a mistake in a profile would otherwise show up only as a model that cannot reach
what it was promised. To keep configuration mistakes visible at composition, AgentKit asks the parent about each grant
location of a profile that exists when the sub-agent is created, and refuses to create the sub-agent when the parent
refuses the location. The refusal names the profile and says the parent does not permit the location. This probe is a
convenience for the host and is not load-bearing: the decision for every real request is made when the request is made.

## Worked examples

Each example states the setup and then the result. Paths are written as the model would write them.

### Example 1: a stricter child under a level-2 parent

The parent is level 2 with `PathRule.ReadWrite("/work")`. The sub-agent's profile states level 3 and no grants. The
folder `/work/shared` is a link to `/work/lib`, a folder under the same root.

| Request by the sub-agent | Parent alone | Sub-agent | Why |
| --- | --- | --- | --- |
| Read `/work/readme.txt` | allowed | allowed | No link; both levels allow it. |
| Read `/work/shared/a.txt` | allowed | refused | Level 3 refuses every link. |

The stricter level wins on every axis (`PERM-NARROW-2`), although the parent would have followed the link.

### Example 2: a grant the parent cannot honor fails fast, unless the folder does not exist yet

The parent is level 3 with `PathRule.ReadWrite("/work")` and `PathRule.ReadOnly("/ref")`. Two profiles are tried, and
the folders they name exist.

- A profile that grants `PathRule.ReadWrite("/ref")` raises the access level over a folder the parent only reads. In the
  specified model the parent's write scope has no `/ref` root, so no write by the sub-agent under `/ref` could ever
  succeed. The parent
  refuses the grant when the sub-agent is created, and the host sees the refusal at once (`PERM-NARROW-8`).
- A profile that grants `PathRule.ReadWrite("/elsewhere")` reaches nothing in any way. The parent refuses that location
  when the sub-agent is created, and the host sees the refusal at once (`PERM-NARROW-8`).

Now suppose `/ref` and `/elsewhere` do not exist yet. Creation checks only grants whose location exists, so neither
profile is refused (`GAP-8`; section 10, open item e), and the grants are inert rather than wider. For the first
profile, a read of `/ref/a.txt` works once the file exists, because the parent reads `/ref`. A write to `/ref/a.txt` is
refused: the parent only reads `/ref`, and in the specified model its write scope has no `/ref` root (`PERM-SCOPE-1`,
`PERM-NARROW-5`). Creating the folder later does not change that, and nothing probes the grant again; every request is
still decided by the parent when it is made. For the second profile, every request under `/elsewhere` is refused by the
parent, with the message that the location is not permitted.

### Example 3: a grant that is a link leading outside the parent

The parent is level 2 with `PathRule.ReadWrite("/work")`. The profile grants `/work/out`, which is a link to
`/etc/app`. FileScope trusts a root and the folders above it, so the child's own scope accepts `/work/out` as a root,
and a read of `/work/out/config` opens a real file under `/etc/app`.

The parent's scope then looks at the same entry. Its real path is outside every root of the parent, so the parent
refuses it as leading outside the permitted locations. At level 3 the parent would refuse the link itself. The read is
refused, and because `/work/out` exists the sub-agent is not created at all. The model cannot use a link in a grant to
escape the parent, whatever its own level says.

### Example 4: deny patterns accumulate

The parent grants `/work` with the deny pattern `**/*.pem`. The profile grants `/work/keys` with no patterns, or with
`**/*.key`.

| Request | Child states no pattern | Child states `**/*.key` |
| --- | --- | --- |
| Read `/work/keys/a.pem` | refused | refused |
| Read `/work/keys/b.key` | allowed | refused |
| Read `/work/keys/A.PEM` on Linux | refused | refused |

The parent's pattern runs in the parent's check against the real path. In the specified model it is anchored at the
parent's root `/work`, so it sees `keys/a.pem`; the leading `**/` is what makes it match below the top of the root. It
ignores case on every platform
(`PERM-DENY-1`). The child's pattern is anchored at the child's root `/work/keys` and sees `b.key`. The child adds a
pattern and can never remove one (`PERM-NARROW-7`).

### Example 5: a read-only reviewer under a level-1 parent

The parent is a level-1, read-write policy: the host trusts the file system. The reviewer's profile states
`access: AccessLevel.ReadOnly` and no grants. The reviewer is level 1 and read-only (`PERM-NARROW-3`): it reads anything
its parent reads, its write tools are not published, and any write request is refused anyway. If the profile stated
grants without a stricter level, creating the sub-agent would fail (`PERM-NARROW-4`).

### Example 6: a chain of three

The root agent is level 2 with `PathRule.ReadWrite("/work")`. Its child is level 2 and grants `/work/src`. Its
grandchild is level 3 and states no grants. By default delegation stops there, because the depth limit (`MaxAgentDepth`)
is two.

A read by the grandchild is judged by its own scope at level 3, then by the child's scope, then by the root's scope, and
the deny patterns of all three levels are applied. Only the strictest level survives: the grandchild refuses links,
although its ancestors would follow some. Each added level costs one scope and one metadata query per call, which is
small next to a model call.

## What can still go wrong

Composition shrinks the problem but does not remove every window:

- **The entry changes between the two lookups.** The child opens the entry, and then an ancestor asks about it. If a
  link was swapped in between, the two lookups can disagree. The disagreement is treated as a refusal that tells the
  model the entry changed while its location was being checked. Nothing is read in that case.
- **Roots are trusted when a scope is created.** A grant whose root is reached through a link, as in example 3, is
  trusted by the child's own scope. Only the ancestors bound it, which is exactly what the chain is for. If two grants
  of one policy are nested through a link, that policy's own scope trusts the inner one, and the ancestors still bound
  the result. Handling nested roots belongs to FileScope.
- **A level-1 ancestor adds nothing.** It contributes only its deny patterns, because it has no roots. The child's own
  level and roots are then the only containment, so a host that wants a contained sub-agent under a trusted parent must
  state a stricter level and grants.
