# Environment

The guarantees of levels 2 and 3 depend on what the file system can tell FileScope about an entry. This section states
what AgentKit does when the environment is weaker than that, and how it handles one environment value the host
controls: the Copilot data directory.

## Network shares and FAT file systems

The checks that levels 2 and 3 rely on are weaker on a network share, on FAT and exFAT, and on a file system not known
to be local, so FileScope cannot give the same guarantees there. By default AgentKit refuses a location on such a file
system, and the host can opt in for the policy with `AcceptReducedGuarantees`. A host that does so accepts weaker
guarantees knowingly, and every result read from such a location is marked as reduced.

The refusal message is a contract that step B delivers; step A names the path as the request spelled it and gives all
three reasons together (section 10, `GAP-12`). The specified message names the **granted root** the location is under,
the reason it is weaker (network share, FAT or exFAT, or not known to be local) and the opt-in
`AcceptReducedGuarantees`. The root is named the way every grant is named (`PERM-REFUSE-3`): relative to the working
directory, or by a stand-in when it has no relative form. A
message that names only the path the model wrote does not meet the contract, because the model cannot tell which grant
is weaker, and the host cannot tell what to move or opt in for. It does not name a host absolute path.

When is the opt-in reasonable? When the host controls the share, no untrusted party can write to it, and a weaker answer
to a race (a link swapped between a check and a use) is acceptable. When it is not, the host should keep the default and
place the workspace on a local file system.

- **PERM-ENV-1** A network share, a FAT or exFAT file system, or one not known to be local is refused at levels 2 and 3
  unless `AcceptReducedGuarantees` is set, with a message that names the granted root, the reason that applies and the
  opt-in.
- **PERM-ENV-2** A result obtained under `AcceptReducedGuarantees` is marked as having reduced guarantees: a text result
  ends with one fixed line, an image result says so in its caption, and an outline result carries a flag.
- **PERM-ENV-3** Level 1 has no roots to check, so these settings do not apply at level 1.

## Granted locations must exist

A grant whose location does not exist is not granted until it does, and the refusal says so. A workspace that the host
creates after it built the policy works as soon as the folder is there, because the scopes are built for each call. When
no granted location exists, every call says that none of the permitted locations exists yet. The agent cannot create a
missing root itself, because a scope never creates a root.

- **PERM-ENV-4** A granted location that does not exist is not granted. The refusal names it and says it is not granted
  until it exists. A scope never creates a root.

## The Copilot data directory

AgentKit's Copilot support looks up which account the user last signed in to the Copilot command-line interface with, by
reading the interface's `config.json` from the folder that the environment value `COPILOT_HOME` names, or from a default
folder. That folder must not be AgentKit's own data directory, the one the runtime that AgentKit starts keeps its state
in: a home that is the data directory is refused, with how to resolve it. AgentKit therefore has to decide whether
`COPILOT_HOME` names its own data directory. Both paths come from the host's environment and not from the model, so this
is a level-1 question: nothing a model controls is involved, and following links is the point.

The check compares **identity, not text**. A link, a junction, a differently cased spelling, an 8.3 name or a trailing
separator all name the same folder, and a comparison of strings would miss them. AgentKit asks the file system whether
the two folders are the same folder, in a trusted scope, and reads `config.json` through the opened handle so that the
folder the file really came from is the one compared. Equality is the only relation checked: a nested folder is not an
error.

One residual is stated plainly. A path that does not exist has no identity. When either folder is missing, AgentKit
compares the real locations as far as they resolve, and this comparison is on text for the part that does not exist. It
can only fail to detect a match that does not yet exist, and it never invents one.

- **PERM-ENV-5** The Copilot data directory and `COPILOT_HOME` are compared by file identity in a trusted scope, so a
  link, a junction, a different case or a trailing separator is detected, and the configuration file is read through the
  opened handle.
- **PERM-ENV-6** Where a folder does not exist, the comparison falls back to its real location as far as it resolves.
  That is the only place text is compared, and it is not a security decision about a model's request.

## Platform notes

**Windows.** Junctions are links and are refused or followed according to the level. A scope holds its roots open for
the duration of a call, so a folder cannot be renamed under it. A name the file system would read as another entry (a
trailing dot or space, an alternate data stream, an 8.3 short name) is refused at levels 2 and 3 by a name rule instead
of being matched, so a spelling cannot reach what its spelling-free form is refused. Once step B makes the write tools
replace a file atomically, such a write fails with a sharing violation if an editor holds the target open without delete
sharing, and the tool must report that as a failed write.

**macOS.** The temporary directory lies under a link, because `/var` is a link to `/private/var`. A root is trusted when
a scope is created, so a root that is itself reached through such a link works. The file system is usually
case-insensitive, and file identity, not text, decides sameness.

**Linux.** File names are case-sensitive, and the deny patterns ignore case anyway, so a pattern cannot be dodged by
spelling. A directory that folds case on a file system that supports it is a documented residual for the same patterns.
Symbolic links and hard links both exist, and both are handled as stated in section 6.
