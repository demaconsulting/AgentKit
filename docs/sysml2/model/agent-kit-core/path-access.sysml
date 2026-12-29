package AgentKitCore_PathAccess {
    private import SoftwareItemMetadata::*;
    private import ScalarValues::*;

    enum def PathRefusalKind {
        doc /* The kind of refusal a read reports, so a tool can keep its own wording for a missing file or a path that is not a file while passing every other refusal through. */

        enum Denied;
        enum NotFound;
        enum NotAFile;
    }

    part def PathAccess {
        doc /* The read access of one tool call, created per call by the path policy and disposed with it: owns one read-only file scope over every granted location - read-write grants included, the roots that exist, none at level 1 - at the policy's security level, and has the file system confine each file a tool opens, so a link, a hard link or a changed folder cannot carry a read outside the grants; runs the policy's lexical decision first and then the file system's open, then applies the deny patterns to the real path of the opened file below the real root of a grant, allow-wins across overlapping grants; never throws for a path or file system reason, returning a refusal in its own words that states how to resolve it and names no host absolute path (a link as the model wrote it, a location relative to the working directory) and never relays the file-scope library's text; fails closed when no granted location exists or the scope cannot be created, naming the location, the reason and the opt-in; lists the files beneath a directory that a read would permit without entering a link; and hands a document renderer a resolver over the same scope that applies the deny patterns and rewrites each refused reference into the same words. The opened file reports the lexical path as spelled, never the real location, and whether it was read with reduced guarantees. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentKit.Core/PathAccess.cs");
            testFiles = ("test/DemaConsulting.AgentKit.Core.Tests/PathAccessTests.cs");
            designFiles = ("docs/design/agent-kit-core/path-access.md");
            verificationFiles = ("docs/verification/agent-kit-core/path-access.md");
            requirementFiles = ("docs/reqstream/agent-kit-core/path-access.yaml");
        }

        attribute reducedGuaranteesNote : String;
    }

    // The access takes the grants, the level, the lexical decision and the description of a location
    // from the policy that creates it. Qualified rather than imported, because the policy depends on
    // this unit too and the dependency is a factory call one way and a callback the other.
    dependency PathAccess to AgentKitCore_PathPolicy::PathPolicy;

    // The deny patterns are judged by each grant on the real path of an opened file.
    dependency PathAccess to AgentKitCore_PathRule::PathRule;

    // The link mode and the two flags are handed to the file scope.
    dependency PathAccess to AgentKitCore_PathSecurity::PathSecurity;

    // A refusal becomes a denial result with a denial reason.
    dependency PathAccess to AgentKitCore_ToolResult::ToolResult;

    // Relies on the FileScope runtime OTS item to open, list and resolve through the file system.
    dependency PathAccess to OtsDependencies::FileScope;
}
