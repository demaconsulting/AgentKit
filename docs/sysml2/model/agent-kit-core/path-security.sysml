package AgentKitCore_PathSecurity {
    private import SoftwareItemMetadata::*;
    private import ScalarValues::*;

    enum def LinkMode {
        doc /* How links are treated, which chooses the security level; the file-scope library's enumeration, restated here so the level each value means is modeled. */

        enum Follow;
        enum Within;
        enum Block;
    }

    part def PathSecurity {
        doc /* The one security level of a path policy, stated as a record of how links are treated - three levels chosen by one link mode: level 1 follows every link and has no roots, created only by an unrestricted policy; level 2 follows a link only to another granted location; level 3, the default, refuses any link - whether a file with more than one hard link may be read at levels 2 and 3, and whether a location that cannot be checked as strictly (a network share, a FAT or exFAT file system or one not known to be local) is accepted, both off by default, so the default is the strictest combination; and answering whether it is at least as strict as another, which is the only direction a sub-agent's level may differ from its parent's. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Core/PathSecurity.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Core.Tests/PathSecurityTests.cs");
            designFiles = ("docs/design/agent-kit-core/path-security.md");
            verificationFiles = ("docs/verification/agent-kit-core/path-security.md");
            requirementFiles = ("docs/reqstream/agent-kit-core/path-security.yaml");
        }

        attribute linkMode : LinkMode;
        attribute allowHardLinks : Boolean;
        attribute acceptReducedGuarantees : Boolean;
    }

    // Relies on the FileScope runtime OTS item for the link mode that chooses the level.
    dependency PathSecurity to OtsDependencies::FileScope;
}
