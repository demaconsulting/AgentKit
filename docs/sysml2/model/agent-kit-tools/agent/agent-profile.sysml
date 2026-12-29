package AgentKitTools_AgentProfile {
    private import SoftwareItemMetadata::*;

    part def AgentProfile {
        doc /* One named agent an application is willing to have started on its behalf: the instructions it is given, the names of the tools it may use, an optional narrower set of path grants than its parent holds, an optional security level for the child's reads that may only be at least as strict as its parent's, an optional access cap that makes the whole child read-only, and an optional description shown to the model beside the name. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Tools/Agent/AgentProfile.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Tools.Tests/Agent/AgentProfileTests.cs");
            designFiles = ("docs/design/agent-kit-tools/agent/agent-profile.md");
            verificationFiles = ("docs/verification/agent-kit-tools/agent/agent-profile.md");
            requirementFiles = ("docs/reqstream/agent-kit-tools/agent/agent-profile.yaml");
        }
    }

    // The grants a profile may narrow to, and the access level it may cap the child at.
    dependency AgentProfile to AgentKitCore_PathRule::PathRule;

    // The stricter security level a profile may state.
    dependency AgentProfile to AgentKitCore_PathSecurity::PathSecurity;
}
