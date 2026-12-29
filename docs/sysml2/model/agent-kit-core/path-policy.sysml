package AgentKitCore_PathPolicy {
    private import SoftwareItemMetadata::*;

    part def PathPolicy {
        doc /* Holds the one working directory relative paths are anchored to, the zero-or-more access grants that permit locations, and the one security level that says what links may do, keeping addressing, permission and traversal orthogonal, and provides the lexical decision on a path as written, reporting a refusal as a returned denial that echoes the request, states any interpretation, and enumerates the permitted locations, both relative to the working directory so no host absolute path is disclosed, rather than as an exception. It opens the per-call read access through which every read is confined by the file system at its security level, replacing the lexical listing and reading of earlier releases; and it creates a level-1 policy that trusts the whole file system, with no roots, links followed, a read-only or read-write access level and deny patterns that only narrow. A policy cannot be built from grants with a level that follows links, because level 1 has no roots. It derives from itself, for a delegated agent, a narrowed policy that keeps it as its parent and is composed with it - a decision of the narrowed policy is also the parent's, and nothing compares grants or patterns between the two - refusing a looser security level, a write cap where it cannot write and ill-fitting grants and levels under a level-1 policy, and capping the whole result at read-only on request. The write side still decides on the lexical decision alone. It also answers two questions about the policy as a whole rather than about any path: whether the working directory is itself granted, and whether any grant permits writing anywhere at all, so a tool pack can decide up front which of its tools the policy leaves able to write. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Core/PathPolicy.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Core.Tests/PathPolicyTests.cs");
            designFiles = ("docs/design/agent-kit-core/path-policy.md");
            verificationFiles = ("docs/verification/agent-kit-core/path-policy.md");
            requirementFiles = ("docs/reqstream/agent-kit-core/path-policy.yaml");
        }
    }

    // Every working directory and requested path is resolved to one spelling before a grant is consulted.
    dependency PathPolicy to AgentKitCore_RealPathResolver::RealPathResolver;

    // Each grant carries its access level and deny patterns; a level-1 policy holds the one internal rule.
    dependency PathPolicy to AgentKitCore_PathRule::PathRule;

    // The one security level the policy carries and applies when it opens an access.
    dependency PathPolicy to AgentKitCore_PathSecurity::PathSecurity;

    // Creates the per-call read access that has the file system confine each read.
    dependency PathPolicy to AgentKitCore_PathAccess::PathAccess;

    // Carries the ceilings every governed tool observes.
    dependency PathPolicy to AgentKitCore_ToolLimits::ToolLimits;

    // Relies on the FileScope runtime OTS item for the link mode and the file scope it creates.
    dependency PathPolicy to OtsDependencies::FileScope;
}
