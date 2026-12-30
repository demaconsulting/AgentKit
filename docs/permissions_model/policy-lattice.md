# Policy Lattice

A policy can be stricter or looser than another, and that order is what stops delegation from widening anything. The
figure shows it. Read it from the loosest policy at the top left to the strictest at the bottom right: each arrow leads
to a policy that is stricter in one respect, and a sub-agent may follow the arrows but never go against them.

![Policy lattice: six policies, from loosest (top left) to strictest (bottom right)](policy-lattice.svg){width=100%}

## The six policies

The security level gives three columns and the highest access the policy can use gives two rows, so there are six
policies. At levels 2 and 3 each grant also has its own access, and "read-write" in the figure means that at least one
grant is read-write. Level 1 has no rooted grants (its one internal rule has no root and is not a grant a host can
write), so its access is the form the host chose when it built the policy.

| Policy | Reads | Writes | A typical use |
| --- | --- | --- | --- |
| Level 1, read-write | any file the process can read | any file the process can write | A tool that runs as the user |
| Level 1, read-only | any file the process can read | nothing | A reviewer of the user's files |
| Level 2, read-write | under a root; links into a root | under a read-write root | A workspace that uses links |
| Level 2, read-only | under a root; links into a root | nothing | A reviewer of such a workspace |
| Level 3, read-write | under a root; no link | under a read-write root | An agent that edits (the default) |
| Level 3, read-only | under a root; no link | nothing | An agent that only reads |

The table states the target model. Step A applies the link column to reads. Its write tools still check the written path
against the grants and write in place, through links (section 10, `GAP-3`), until step B.

A level-3 policy with no grants sits below all of these in practice: it reaches nothing, and every call returns a
refusal that says no location is permitted. That is a valid, deliberate policy for an agent that must be given tools but
no files.

## Why a sub-agent only gets stricter

A sub-agent runs on instructions and input that its parent did not write, such as a page it was asked to summarize or a
file it was asked to review. If that input steers the sub-agent, whatever the sub-agent is allowed to do is what the
attacker gets to do. Delegation must therefore never widen reach: handing a task to a sub-agent may give it a smaller
world than its parent has, and never a larger one.

The order in the figure makes that checkable. A sub-agent's policy must be at or below its parent's policy on every
axis: the level, the access, and each flag. Prior art points the same way: Claude Code never applies a
`bypassPermissions` mode that is set on a sub-agent, and a session in plan mode keeps its sub-agents in plan mode
(section 9).

## The rules of the order

- **PERM-NARROW-1** A sub-agent's policy is at or below its parent's on every axis: the level, the access, and each of
  the two flags. A flag may be on in the child only where it is on in the parent.
- **PERM-NARROW-2** The stricter level wins, on every axis at once: link handling, hard links and reduced guarantees.
  Under a level-2 parent, a level-3 child refuses a link the parent would follow.
- **PERM-NARROW-3** An access cap of read-only caps the whole child, stated grants included. Read-write may be asked
  only where the parent can write; otherwise the request is refused when the sub-agent is created.
- **PERM-NARROW-4** A level-1 parent has no roots, so a child that states grants must also state a stricter level, and a
  child that states a stricter level must state its grants. Otherwise it is refused when the sub-agent is created.

The last rule is a shape check: a contained level needs roots to be confined to, and roots need a contained level to be
confined by. A level-1 parent with a level-1 read-only child is allowed, and it is the way to give a reviewer "read
anything, write nothing".

## What the lattice does not decide

The lattice orders policies. It does not choose one. The model never sees it and cannot move in it: the host picks the
policy, a profile can ask for a stricter one for a sub-agent, and the composition in the next section guarantees the
sub-agent does not exceed its parent even if a profile is wrong.
