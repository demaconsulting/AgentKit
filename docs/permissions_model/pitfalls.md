# Pitfalls for Hosts and Agent Authors

These are the mistakes the model invites. Each entry gives the symptom you see, the cause, and the remedy.

## Choosing and configuring a policy

1. **A workspace that uses links stops working.** *Symptom:* reads (and, from step B, writes) in a folder that holds
   links are refused with a message about links. *Cause:* the default is level 3, which refuses every link. *Remedy:*
   use level 2, and grant every folder a link may lead to. Use level 1 only for a host that trusts the whole file
   system.
2. **Level 2 still refuses a write through a link.** *Symptom:* from step B, a read through a link into a second grant
   works, and a write through the same link is refused. *Cause:* a write is decided by the write scope, which holds only
   read-write grants, so a link into a read-only grant leads outside its roots (`PERM-SCOPE-3`). *Remedy:* make the
   second grant read-write, or write to the real path.
3. **A grant does nothing until the folder exists.** *Symptom:* every call says no permitted location exists. *Cause:* a
   missing root is not granted (`PERM-ENV-4`). *Remedy:* create the folder; the next call sees it.
4. **A second grant changes how the model sees paths.** *Symptom:* a model that used relative paths starts using
   absolute ones, or the list of permitted locations names a grant only as `a location on another volume`. *Cause:*
   with a single granted working directory, tool output uses relative names; paths under a second grant have no relative
   form, and a grant on another volume is never written out as a host path (`PERM-REFUSE-3`; step A still writes it out,
   `GAP-14`). *Remedy:* decide the
   dialect on purpose, and tell the agent in its instructions which path reaches such a grant.
5. **A read-write grant on a single file is refused.** *Symptom:* from step B, the policy is refused with a message
   about a file grant (step A accepts it, `GAP-10`). *Cause:* FileScope cannot write through a file root, and cannot
   replace a file in place yet (`PERM-ACCESS-2`).
   *Remedy:* grant the folder that holds the file, and use a deny pattern for neighbors that must stay out of reach.
6. **Grants nested through a link.** *Symptom:* a read-only grant inside a read-write one behaves unexpectedly. *Cause:*
   a scope trusts a root and the folders above it when it is created, and content under an outer grant could redirect an
   inner root. *Remedy:* grant real folders that do not nest through links.
7. **Hard-linked files are refused at levels 2 and 3.** *Symptom:* a file that works for the user is refused to the
   model. *Cause:* it has more than one name (`PERM-LINK-3`); level 1 allows such a file. *Remedy:* set
   `AllowHardLinks` if the host uses hard-linked trees knowingly.
8. **A network share or FAT volume is refused.** *Symptom:* every call under a mapped drive fails, with a message that
   names the granted root and the reason (from step B; step A names the path as written and gives all three reasons,
   `GAP-12`). *Cause:* `PERM-ENV-1`. *Remedy:* move the workspace to a local file system, or
   set `AcceptReducedGuarantees` and accept results marked as reduced.

## Deny patterns

9. **A pattern matches more than expected.** *Symptom:* `KEY.PEM` is withheld on Linux when only `**/*.pem` was listed.
   *Cause:* patterns ignore case on every platform (`PERM-DENY-1`), so that a spelling cannot dodge them. *Remedy:*
   expect it. Two names that differ only by case cannot be told apart by a pattern, so keep them out of one granted
   folder.
10. **A pattern matches fewer names than step A's filter does.** *Symptom:* a name that was withheld at any depth is
    withheld only at the top of the grant. *Cause:* a pattern is anchored at the deepest root that contains the entry
    (`PERM-DENY-5`), whereas the filter of step A matches a pattern against every name on the path (`GAP-6`), so
    `secrets` withholds a folder of that name at any depth today and only at the top of the root once FileScope applies
    the patterns. *Remedy:* write a name at any depth with a leading `**/`, such as `**/secrets`, which means the same
    under both, and re-check the patterns when step B lands.
11. **A level-1 agent reads a credential nobody listed.** *Symptom:* a file with an unexpected name is readable.
    *Cause:* deny patterns only narrow, and level 1 allows everything they do not name. *Remedy:* use a contained level
    with grants for any agent that must not see the whole file system.

## Writes

These entries describe the write side as specified for step B. The write tools of step A write in place and follow
links (section 10, `GAP-3`), so none of the entries applies to them until step B lands.

12. **A write replaces the file.** *Symptom:* after an edit the file has a new inode, and a tool that watched the old
    one loses it. *Cause:* writes are atomic replacements of a name, and are never done in place
    (`PERM-TOOL-REPLACE-1`). Permission bits are kept without setuid, setgid and sticky; owner, access control lists and
    extended attributes are not preserved. *Remedy:* none; a host that needs them must restore them after the write.
13. **A write through a link needs write access to the target's folder.** *Symptom:* at level 2 a write through a link
    into a folder the process cannot write is refused by the operating system. *Cause:* the replacement file is created
    next to the target. *Remedy:* give the process write access to that folder, or write to a place it can use.
14. **An editor that holds a file open makes a write fail on Windows.** *Symptom:* a sharing violation. *Cause:* the
    atomic replacement needs to rename over the file. *Remedy:* close the editor; the tool reports the failure, and the
    model can retry.
15. **Two edits race and one is lost.** *Symptom:* a line edit overwrites another process's change. *Cause:* a
    read-modify-write tool replaces the file atomically but does not detect a change made in between. *Remedy:* give an
    agent sole write access to a file at a time. This is a documented residual until FileScope has an in-place rewrite
    with change detection.
16. **At level 1 an edit through a link replaces the link.** *Symptom:* the link is gone and a regular file is in its
    place. *Cause:* level 1 replaces the name and never writes through (`PERM-LINK-2`). *Remedy:* name the real path of
    the target explicitly, or use level 2.

## Sub-agents and tools

17. **A sub-agent profile grants what its parent cannot reach.** *Symptom:* the grant does nothing, or creating the
    sub-agent fails. *Cause:* the policy is composed with the parent's, so the grant reaches nothing, and the probe at
    creation reports it when the location exists (`PERM-NARROW-8`). *Remedy:* grant it in the parent first, or remove
    it.
18. **A sub-agent under a level-1 parent states grants and no stricter level.** *Symptom:* creating the sub-agent fails.
    *Cause:* `PERM-NARROW-4`. *Remedy:* state both, or neither.
19. **A tool of your own asks the policy and then uses the file system itself.** *Symptom:* a path the policy confines
    is reached anyway. *Cause:* `TryResolveRead` and `TryResolveWrite` are the check on the path as written, and they
    can only refuse; a tool that calls them and then opens the file with `System.IO` skips the file system's decision
    (`PERM-DECIDE-2`). *Remedy:* open and list through the policy's access (`PathPolicy.Open`), and write through it too
    once the write side exists.
20. **Tools outside AgentKit have no boundary.** *Symptom:* a model with a shell tool reads a denied file. *Cause:* a
    shell, the Copilot command-line interface and MCP servers do not go through the policy. *Remedy:* do not give an
    agent both a confined file tool and an unconfined way to reach the same files.
21. **Level 1 is not a boundary.** *Symptom:* an agent reads a file the host forgot. *Cause:* level 1 trusts the whole
    file system. *Remedy:* use level 1 only on a host that is willing to answer for what the agent can reach.

## The statement to remember

The policy is a guardrail, not a sandbox. It makes sure that a tool cannot express an operation the host forbade, and it
decides every read on the entry the file system actually opened, and with step B every write too. It does not replace
operating-system isolation for
untrusted code, and a process that can change a granted folder while a tool runs can still win a race that no path-based
control closes. Where the code or the model is untrusted, run the host inside a container or a virtual machine as well.
