# Introduction

AgentKit gives an AI agent tools that read and write files. A host application decides which locations the agent may
use and how strictly, and AgentKit checks every tool call against that decision. This document is the specification of
that decision: what a path policy can say, what each built-in file tool may do under it, and how a delegated agent
inherits it.

## Purpose

This document is the owner-approved specification of AgentKit's permissions model. It states, in one place and in plain
words, what a policy may allow, so that three groups can rely on it:

- **Host developers** choose a security level and write grants, and need to know what each choice costs and guarantees.
- **Agent authors** compose sub-agents and tool packs, and need to know what a delegated agent can and cannot reach.
- **Reviewers** judge an implementation of the write side of path confinement against a stated target instead of against
  the code that happens to exist.

The document is the specification against which step B of AgentKit issue 45 (path confinement on FileScope) will be
implemented and reviewed. Step A, which is already merged, covers the read side. The document therefore describes the
**target** model: what a sentence says about writes, links at a write, moves, deletes, the write scope and the wording
of refusals is the behavior step B delivers, unless the sentence says otherwise. Section 10 lists what each step
delivers and where the released code still differs from this specification, so it is the place to learn what is
implemented today.

It is written to be understood, not to be a proof. Each concept has a reason, an example and a short list of rules a
reviewer can check. The rules carry stable identifiers of the form `PERM-AREA-n` (for example `PERM-LEVEL-1`), which
sections 2 to 7 introduce and section 10 reuses. The identifier prefix is `PERM` so that it cannot be confused with a
PrintMark diagnostic code.

## Scope

The document covers the model itself and the behavior it implies:

- the concepts: policy, security level, grant, access, scope pair, deny patterns, profile and sub-agent (section 2);
- the order in which policies can be made stricter, and why a sub-agent may only move that way (section 3);
- how a delegated agent's policy is composed with its parent's, with worked examples (section 4);
- what each built-in file tool may do at each level (section 5);
- links, hard links, moves and deletes (section 6), and the environment: network and FAT file systems, and the Copilot
  data directory (section 7);
- pitfalls for hosts and agent authors (section 8), the prior art the model is measured against (section 9), and the
  status of the implementation with its open items (section 10).

The document does not cover anything a model can reach **outside** AgentKit's tools. A shell tool, the file access of
the Copilot command-line interface itself, and MCP servers have no FileScope boundary, and AgentKit cannot confine them.
It does not cover an attacker with administrator rights or code running inside the host process. It does not replace
operating-system isolation, which remains the answer when the code or the model is untrusted: the policy is a guardrail,
not a sandbox.

## Relation to the FileScope Security Model

AgentKit does not decide how a file system is traversed. FileScope does. The two documents divide the work like this:

- The *FileScope Security Model* is the specification of the **enforcement**: it fixes, for each operation and for each
  of FileScope's three levels, what happens at a link, a hard link, a mount, a race, an atomic write and a deny pattern.
  FileScope enforces it on open handles, so a decision is made on the entry that is actually used.
- This document is the specification of the **composition**: which roots and which access a host grants, which level a
  policy runs at, how the two scopes of a call are built, how a sub-agent is narrowed, and which words the model
  reads when a call is refused. AgentKit composes policy; FileScope enforces it.

Three consequences follow, and the rest of the document relies on them:

- **AgentKit adds no link rule of its own.** Whatever a link, a hard link or a mount does at a level, FileScope decides
  (rule `PERM-LINK-8`). Where this document restates a FileScope rule, it does so only to make the section readable; if
  the two documents ever disagree, the *FileScope Security Model* wins and this document is corrected.
- **AgentKit offers exactly FileScope's three levels** (section 2), so a host that understands one understands the
  other.
- **Three FileScope facts are assumed throughout.** A root must exist when a scope is created. The roots, and the
  folders above them, are trusted when the scope is created, and everything below a root is untrusted. A scope never
  destroys or moves a root (FileScope rule C16), and a root that is a single file cannot be written through its own
  grant.

Several behaviors below depend on FileScope features that its current release does not have: link-aware writes, creating
a folder, moving, deny patterns and in-place rewriting. Wherever a statement depends on one of them, section 10 names
the dependency as "the FileScope release that adds" the feature. The minimum release AgentKit needs is the one stated in
the package reference of `DemaConsulting.AgentKit.Core`; this document states no release numbers.

## References

- *FileScope Security Model*, DEMA Consulting. The specification of levels, links, hard links, races, atomic writes and
  deny patterns that this document composes.
- *Sandbox and approvals* and *Inside the Codex sandbox*, OpenAI. The sandbox modes, writable roots and protected paths
  of the Codex command-line agent.
- *Choose a permission mode*, *Configure permissions* and *Agent SDK permissions*, Anthropic. The permission modes, deny
  rules and sub-agent inheritance of Claude Code.
- *CVE-2025-53109 and CVE-2025-53110: EscapeRoute Breaks Anthropic's MCP Server*, Cymulate. The research of the
  reporter.
- CVE-2025-53109 (GHSA-q66q-fx2p-7w4m) and CVE-2025-53110 (GHSA-hc55-p739-j48w), advisories for the MCP Filesystem
  server of the Model Context Protocol project, published July 2025.
