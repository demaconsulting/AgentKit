package AgentKitTools_AgentPack {
    private import SoftwareItemMetadata::*;

    part def AgentPack {
        doc /* Publishes the agent family as one pack under the agent family prefix, requires the host's delegation capability, holds the profiles and the runner the application registered, validates at the application's own composition that no profile widens the parent's policy - neither a grant the parent does not cover nor a security level looser than the parent's, and under a parent that follows links (no roots) that a contained level and its grants are stated together - gives each child the profile's security level or the parent's own, carries into each child only the profiles the child's own narrowed policy still covers, and composes each child from a fresh creation of the registered child packs against the child's own policy, composing a child that holds tools with retention of large tool outputs when the application asks. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Tools/Agent/AgentPack.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Tools.Tests/Agent/AgentPackTests.cs");
            designFiles = ("docs/design/agent-kit-tools/agent/agent-pack.md");
            verificationFiles = ("docs/verification/agent-kit-tools/agent/agent-pack.md");
            requirementFiles = ("docs/reqstream/agent-kit-tools/agent/agent-pack.yaml");
        }
    }

    // The policy it validates profiles against and builds each child's policy from.
    dependency AgentPack to AgentKitCore_PathPolicy::PathPolicy;

    // The grants a profile states are checked against the parent's grants.
    dependency AgentPack to AgentKitCore_PathRule::PathRule;

    // The security level a profile states may only be at least as strict as the parent's.
    dependency AgentPack to AgentKitCore_PathSecurity::PathSecurity;

    // Relies on the FileScope runtime OTS item for the link mode that tells a level-1 parent from a contained one.
    dependency AgentPack to OtsDependencies::FileScope;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency AgentPack to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
