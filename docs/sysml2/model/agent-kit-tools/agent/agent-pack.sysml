package AgentKitTools_AgentPack {
    private import SoftwareItemMetadata::*;

    part def AgentPack {
        doc /* Publishes the agent family as one pack under the agent family prefix, requires the host's delegation capability, holds the profiles and the runner the application registered, validates at the application's own composition that every profile can narrow the parent's policy - no security level looser than the parent's, no write cap where the parent cannot write, and under a parent that follows links (no roots) that a contained level and its grants are stated together - and that every grant location that exists is one the parent's own access lets a child reach, an advisory probe because what a child can read is decided on each call by its own policy composed with its parent's, gives each child a policy narrowed from the parent's by the profile's grants, security level and access cap, carries into each child only the profiles the child's own policy can still be narrowed by, and composes each child from a fresh creation of the registered child packs against the child's own policy, composing a child that holds tools with retention of large tool outputs when the application asks. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Tools/Agent/AgentPack.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Tools.Tests/Agent/AgentPackTests.cs");
            designFiles = ("docs/design/agent-kit-tools/agent/agent-pack.md");
            verificationFiles = ("docs/verification/agent-kit-tools/agent/agent-pack.md");
            requirementFiles = ("docs/reqstream/agent-kit-tools/agent/agent-pack.yaml");
        }
    }

    // The policy it narrows for each child, whose own access it probes at composition, and whose refusals it reports.
    dependency AgentPack to AgentKitCore_PathPolicy::PathPolicy;

    // The grants a profile states are applied to the child through the narrowed policy.
    dependency AgentPack to AgentKitCore_PathRule::PathRule;

    // The security level a profile states may only be at least as strict as the parent's.
    dependency AgentPack to AgentKitCore_PathSecurity::PathSecurity;

    // Relies on the Microsoft.Extensions.AI.Abstractions runtime OTS item.
    dependency AgentPack to OtsDependencies::MicrosoftExtensionsAIAbstractions;
}
