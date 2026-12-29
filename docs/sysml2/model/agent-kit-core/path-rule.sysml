package AgentKitCore_PathRule {
    private import SoftwareItemMetadata::*;

    part def PathRule {
        doc /* One access grant, confined to a single location, carrying an access level (read-only or read-write) that is permission only - it carries no addressing and no link rule, which is the policy's one security level - and its own denied patterns, so that permitted locations and their access can be expressed independently of addressing, and describing itself for a denial relative to the working directory; also the policy-internal unrestricted rule a level-1 policy holds (no root, so the denial map, the dialect rules and the write question keep working), which is not public, and the one matcher of its denied patterns - FileScope globs that ignore case on every platform and are tested against every name on a path, invalid ones rejected at construction - applied to the path as written and to the real path of an opened file below its real root, the filter applied after the file system opens a file; it can also return itself at read-only access. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Core/PathRule.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Core.Tests/PathRuleTests.cs");
            designFiles = ("docs/design/agent-kit-core/path-rule.md");
            verificationFiles = ("docs/verification/agent-kit-core/path-rule.md");
            requirementFiles = ("docs/reqstream/agent-kit-core/path-rule.yaml");
        }
    }

    // A rooted grant resolves its confined location once, at construction.
    dependency PathRule to AgentKitCore_RealPathResolver::RealPathResolver;

    // Relies on the FileScope runtime OTS item for the glob matcher of the denied patterns and the platform-aware path comparison.
    dependency PathRule to OtsDependencies::FileScope;
}
