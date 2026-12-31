# Prior Art

AgentKit is not the first system to confine what an AI agent may do to files, and the model in this document is easier
to judge next to the others. This section compares it with three systems whose documentation or advisories are public:
the Codex command-line agent, Claude Code and the MCP Filesystem server. The descriptions are summaries of the sources
listed in section 1, not quotations, and they may change as those products change. They are references: AgentKit's own
decisions are in sections 2 to 7.

## Compared at a glance

| System | What the user chooses | What enforces it |
| --- | --- | --- |
| Codex | A sandbox mode and, separately, an approval policy | The operating system's sandbox |
| Claude Code | A permission mode, plus allow, ask and deny rules | Rules checked before a tool runs |
| MCP Filesystem server | A list of allowed directories | The server's own path check |
| AgentKit | A level, grants with access, deny patterns | FileScope, on the opened entry (writes: step B) |

## Codex

Codex separates two questions that are easy to run together. The **sandbox mode** says what the agent may do without
supervision: read-only, write inside the workspace, or no restriction at all. The **approval policy** says when the user
must confirm an action, for instance when the agent must go beyond the sandbox. The workspace is the working directory
plus temporary directories, and extra writable roots can be added. The boundary is an operating-system sandbox on each
platform.

Even inside the writable workspace, Codex keeps a few folders read-only, such as `.git` and `.codex`, so that the agent
cannot rewrite its own configuration or a Git hook. That is the same idea as a deny pattern: a name that stays withheld
inside a location that is otherwise writable. AgentKit's version is a pattern chosen by the host and decided on the real
path of the entry; step A decides it for reads, and the write tools reach the same decision with step B.

AgentKit differs in two ways. It confines its own tools rather than a process, so it can answer in words the model can
use, and it cannot confine anything the model reaches by other means. And it has no approval policy: a call is either
within the policy or refused, and asking a person is left to the host.

## Claude Code

Claude Code offers permission modes, among them `default`, `acceptEdits`, `plan` and `bypassPermissions`, and allow, ask
and deny rules. The documentation states that deny rules apply in every mode, including `bypassPermissions`: a mode can
loosen what is asked, and a deny rule still wins. That is the same ordering as `PERM-DENY-3`, where a pattern narrows
whatever the level allows.

A sub-agent normally inherits the mode of the main session. Under a session in `default` mode it runs in the mode its
own definition sets, except that a `bypassPermissions` value set on a sub-agent is never applied, and a session in
`plan` mode makes its sub-agents run in `plan` mode as well, so handing work over does not get around reviewing the
plan. Claude Code therefore closes the widest door for a sub-agent, which is the direction of `PERM-NARROW-1`, but its
rule is about modes. AgentKit's rule is general: a sub-agent is at or below its parent on every axis. The rules of
Claude Code are written as patterns over a tool call, for instance over a command, whereas AgentKit decides on the entry
the file system actually opened, which step A does for reads and step B adds for writes.

## The MCP Filesystem server advisories

The Filesystem MCP server, maintained by Anthropic, hands a model file tools confined to a list of allowed directories.
In July 2025 two advisories, reported by Cymulate under the name EscapeRoute, described how that confinement failed.

- **CVE-2025-53110** was a path-prefix bypass. The server asked whether the requested path started with an allowed
  directory's text, so a sibling such as `allow_dir_evil` passed the check for `allow_dir`.
- **CVE-2025-53109** was a symlink bypass. The server did resolve a link's target and refused a target outside the
  allowed directories, but the refusal was raised inside the block meant for files that do not exist yet. That block
  treated the refusal as a new file, checked the file's parent folder, found it inside the allowed directory, and
  returned the path. The two bugs chained: the prefix bug let an attacker create a sibling folder and put a link in it,
  and the link bug let that link lead anywhere the server's user could reach.

The fix compares the path with the allowed directory plus a separator instead of with its bare text, resolves links in
the allowed directories at startup, rethrows every error except "does not exist", creates a new file with an exclusive
flag so that an existing link is refused, and writes an existing file through a temporary file and a rename, so that a
link at the name is replaced instead of followed.

The advisories are the reason for the principle in `PERM-DECIDE-1`. Both bugs are what a decision on **path text**
produces: a string comparison that is almost right, and a check done on one spelling of the path followed by use of
another. The fix is better, but it is still a check on a path followed by an open by name, so a link swapped in between
can win. The target of AgentKit and FileScope, which step B completes, is to avoid the pattern by deciding on the opened
entry itself, never opening it a second time by name, and creating a file exclusively or replacing it as a name, which
is what the fix does for writes. Step A decides reads that way. It does not yet do so for writes: the released write
tools check the written path lexically and write in place (section 10, `GAP-2` and `GAP-3`).

## What AgentKit takes from each

- From Codex, the separation of what the agent may reach from when a person must agree, and protected names inside a
  writable location.
- From Claude Code, a deny that wins at every level, and a sub-agent that never gets more than its parent.
- From the MCP advisories, the rule that no security decision compares path text, and, as the target of step B,
  exclusive creation and replacement of a name for every write.

These are references. The decisions of AgentKit are the rules of sections 2 to 7.
