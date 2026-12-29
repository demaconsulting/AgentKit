using DemaConsulting.AgentKit.Tests.Shared;
using DemaConsulting.FileScope;

namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     Unit tests for the <see cref="PathAccess"/> class: the per-call read access that applies the
///     policy's grants and security level to each file a tool opens.
/// </summary>
/// <remarks>
///     <para>
///     Every scenario builds a scratch layout with a granted folder <c>a</c> (the working directory), an
///     optional second granted folder <c>b</c> and an ungranted folder <c>c</c>. The link fixtures exist
///     when the policy is built, so the lexical decision passes and only the file system can refuse:
///     delegation to the file scope is proven deterministically, with no timing.
///     </para>
///     <para>
///     A link kind the machine cannot create skips the test unless the run requires it
///     (<c>FILESCOPE_REQUIRE_LINKS=1</c>, which CI sets).
///     </para>
/// </remarks>
public class PathAccessTests
{
    private const string Content = "granted-content";

    private const string OutsideContent = "outside-content";

    /// <summary>
    ///     Composes the policy of one security level over the layout.
    /// </summary>
    /// <param name="level">1 for unrestricted, 2 for links followed only within grants, 3 for links refused.</param>
    /// <param name="scratch">The scratch folder holding the layout.</param>
    /// <param name="grants">The grants of a level-2 or level-3 policy; omitted, a read-only grant over <c>a</c>.</param>
    /// <param name="allowHardLinks">Whether a file with more than one hard link may be read.</param>
    /// <returns>The policy.</returns>
    private static PathPolicy Policy(
        int level,
        ScratchDirectory scratch,
        IEnumerable<PathRule>? grants = null,
        bool allowHardLinks = false)
    {
        var workingDirectory = scratch.PathOf("a");
        if (level == 1)
        {
            return PathPolicy.Unrestricted(workingDirectory, AccessLevel.ReadOnly);
        }

        return new PathPolicy(
            workingDirectory,
            grants ?? [PathRule.ReadOnly(workingDirectory)],
            ToolLimits.Default,
            new PathSecurity
            {
                LinkMode = level == 2 ? LinkMode.Within : LinkMode.Block,
                AllowHardLinks = allowHardLinks
            });
    }

    /// <summary>
    ///     Reads an opened file's content.
    /// </summary>
    /// <param name="file">The opened file.</param>
    /// <returns>The text of the file.</returns>
    private static string ReadAll(PathFile file)
    {
        using var reader = new StreamReader(file.Stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    ///     Asserts a refusal is a path denial that states how to resolve it and discloses no host path.
    /// </summary>
    /// <param name="refusal">The refusal.</param>
    /// <param name="remedy">The text the message must carry.</param>
    /// <param name="scratch">The scratch folder whose absolute path must never appear.</param>
    private static void AssertRefused(PathRefusal? refusal, string remedy, ScratchDirectory scratch)
    {
        Assert.NotNull(refusal);
        Assert.Equal(DenialReason.PathNotPermitted, refusal.Reason);
        Assert.Equal(PathRefusalKind.Denied, refusal.Kind);
        Assert.Contains(remedy, refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(scratch.Path, refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(OutsideContent, refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a plain path is read unchanged at every level, and is reported as the policy
    ///     resolved it.
    /// </summary>
    /// <param name="level">The security level.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void PathAccess_TryOpenRead_PlainPath_IsReadAtEveryLevel(int level)
    {
        // Arrange: a plain file in the granted folder
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/plain.txt", Content);
        var policy = Policy(level, scratch);

        // Act: open it by a relative name
        using var access = policy.Open();
        Assert.True(access.TryOpenRead("plain.txt", out var file, out var refusal));

        // Assert: it opens, reports the lexical path and reads its content
        Assert.Null(refusal);
        using (file)
        {
            Assert.Equal(scratch.PathOf("a/plain.txt"), file.Path);
            Assert.Equal(Content.Length, file.Length);
            Assert.False(file.ReducedGuarantees);
            Assert.Equal(Content, ReadAll(file));
        }
    }

    /// <summary>
    ///     Proves a path outside every grant is refused by the policy's own denial, before the file
    ///     system is asked.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_PathOutsideEveryGrant_IsRefusedWithTheDenialMap()
    {
        // Arrange: a file in an ungranted folder
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("c/outside.txt", OutsideContent);
        using var access = Policy(3, scratch).Open();

        // Act & Assert: open it by an absolute path; refused with the policy's denial, which names the
        // permitted locations
        Assert.False(access.TryOpenRead(scratch.PathOf("c/outside.txt"), out var file, out var refusal));
        Assert.Null(file);
        Assert.Equal(DenialReason.PathNotPermitted, refusal.Reason);
        Assert.Contains("outside every permitted location", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("Permitted locations", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a link inside the grant that leads outside every grant is refused at levels 3 and 2
    ///     with the remedy and no host path, and is followed at level 1.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <param name="remedy">The text the refusal must carry.</param>
    [Theory]
    [InlineData(3, "level 3 refuses links")]
    [InlineData(2, "outside every permitted location")]
    public void PathAccess_TryOpenRead_FolderLinkOutsideTheGrant_IsRefusedAtLevels3And2(int level, string remedy)
    {
        // Arrange: a link in the granted folder to an ungranted folder holding a file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("c/secret.txt", OutsideContent);
        LinkFixture.CreateFolderLink(scratch, "a/out", "c");
        using var access = Policy(level, scratch).Open();

        // Act & Assert: open the file through the link; refused, stating how to resolve it, naming the
        // link as written, disclosing nothing
        Assert.False(access.TryOpenRead("out/secret.txt", out var file, out var refusal));
        Assert.Null(file);
        AssertRefused(refusal, remedy, scratch);
        Assert.Contains(level == 3 ? "'out'" : "'out/secret.txt'", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the same link is followed at level 1, which trusts the file system.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_FolderLinkOutsideTheGrant_IsFollowedAtLevel1()
    {
        // Arrange: a link to a folder outside any grant
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("c/secret.txt", OutsideContent);
        LinkFixture.CreateFolderLink(scratch, "a/out", "c");
        using var access = Policy(1, scratch).Open();

        // Act & Assert: open the file through the link; the link is followed
        Assert.True(access.TryOpenRead("out/secret.txt", out var file, out _));
        using (file)
        {
            Assert.Equal(OutsideContent, ReadAll(file));
        }
    }

    /// <summary>
    ///     Proves a link to another granted location is refused at level 3 and followed at level 2,
    ///     and that the reported path is the one as written, never the target.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_FolderLinkToAnotherGrant_IsRefusedAtLevel3AndFollowedAtLevel2()
    {
        // Arrange: a link in the first grant to the second grant, which holds a file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("b/shared.txt", Content);
        LinkFixture.CreateFolderLink(scratch, "a/to-b", "b");
        PathRule[] grants = [PathRule.ReadOnly(scratch.PathOf("a")), PathRule.ReadOnly(scratch.PathOf("b"))];

        // Act & Assert: open through the link at both levels; refused at level 3 with the remedy,
        // followed at level 2 and reported as written
        using var block = Policy(3, scratch, grants).Open();
        Assert.False(block.TryOpenRead("to-b/shared.txt", out _, out var blockRefusal));
        AssertRefused(blockRefusal, "level 3 refuses links", scratch);
        using var within = Policy(2, scratch, grants).Open();
        Assert.True(within.TryOpenRead("to-b/shared.txt", out var file, out _));
        using (file)
        {
            Assert.Equal(scratch.PathOf("a/to-b/shared.txt"), file.Path);
            Assert.Equal(Content, ReadAll(file));
        }
    }

    /// <summary>
    ///     Proves a symbolic link to a file is refused at level 3.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_FileSymbolicLink_IsRefusedAtLevel3()
    {
        // Arrange: a symbolic link to a file in the granted folder
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/real.txt", Content);
        LinkFixture.CreateFileLink(scratch, "a/link.txt", "a/real.txt");
        using var access = Policy(3, scratch).Open();

        // Act & Assert: open it through the link; refused as a link
        Assert.False(access.TryOpenRead("link.txt", out _, out var refusal));
        AssertRefused(refusal, "level 3 refuses links", scratch);
    }

    /// <summary>
    ///     Proves a file with more than one hard link is refused at levels 3 and 2 unless hard links are
    ///     allowed, and is read at level 1.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_HardLinkedFile_IsRefusedUnlessAllowed()
    {
        // Arrange: a file with a second name in the granted folder
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/original.txt", Content);
        LinkFixture.CreateHardLink(scratch, "a/second-name.txt", "a/original.txt");

        // Act & Assert: refused with the remedy at levels 3 and 2; read with the opt-in and at level 1
        foreach (var level in new[] { 3, 2 })
        {
            using var access = Policy(level, scratch).Open();
            Assert.False(access.TryOpenRead("second-name.txt", out _, out var refusal));
            AssertRefused(refusal, "more than one hard link", scratch);
        }

        using var allowing = Policy(3, scratch, allowHardLinks: true).Open();
        Assert.True(allowing.TryOpenRead("second-name.txt", out var allowedFile, out _));
        allowedFile.Dispose();
        using var unrestricted = Policy(1, scratch).Open();
        Assert.True(unrestricted.TryOpenRead("second-name.txt", out var trustedFile, out _));
        trustedFile.Dispose();
    }

    /// <summary>
    ///     Proves a deny pattern is applied to the real path of the opened file: a link with an innocent
    ///     name to a protected folder of another grant is refused.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_LinkToAProtectedRealName_IsRefused()
    {
        // Arrange: a second grant that withholds the folder "vault", and a link to it named innocently
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("b/vault/key.txt", OutsideContent);
        scratch.WriteText("b/open/note.txt", Content);
        LinkFixture.CreateFolderLink(scratch, "a/docs", "b/vault");
        LinkFixture.CreateFolderLink(scratch, "a/notes", "b/open");
        PathRule[] grants =
        [
            PathRule.ReadOnly(scratch.PathOf("a")),
            PathRule.ReadOnly(scratch.PathOf("b"), ["vault"])
        ];
        using var access = Policy(2, scratch, grants).Open();

        // Act & Assert: the protected real name is refused; the ordinary one is read
        Assert.False(access.TryOpenRead("docs/key.txt", out _, out var refusal));
        AssertRefused(refusal, "protected pattern", scratch);
        Assert.True(access.TryOpenRead("notes/note.txt", out var ordinary, out _));
        ordinary.Dispose();
    }

    /// <summary>
    ///     Proves a refusal caused by a deny pattern states what the model can do next, for a direct
    ///     read, a protected real name reached through a link, and a referenced file, and never names
    ///     a host path.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_ProtectedName_RefusalStatesRemedy()
    {
        // Arrange: a grant withholding *.pem and a second grant withholding the folder "vault",
        // reached through a link with an innocent name
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/key.pem", Content);
        scratch.WriteText("a/ok.txt", Content);
        scratch.WriteText("b/vault/key.txt", OutsideContent);
        LinkFixture.CreateFolderLink(scratch, "a/docs", "b/vault");
        PathRule[] grants =
        [
            PathRule.ReadOnly(scratch.PathOf("a"), ["*.pem"]),
            PathRule.ReadOnly(scratch.PathOf("b"), ["vault"])
        ];
        using var access = Policy(2, scratch, grants).Open();
        var referrer = ContentLocation.Parse("doc.svg");

        // Act & Assert: the lexical refusal, the real-path refusal and the reference refusal all carry
        // the remedy and disclose nothing
        Assert.False(access.TryOpenRead("key.pem", out _, out var direct));
        AssertRefused(direct, "Ask the host to narrow the pattern", scratch);
        Assert.False(access.TryOpenRead("docs/key.txt", out _, out var real));
        AssertRefused(real, "Ask the host to narrow the pattern", scratch);
        Assert.False(access.Resources.TryOpen("key.pem", referrer, out _, out var decision));
        Assert.Contains("Ask the host to narrow the pattern", decision.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(scratch.Path, decision.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Proves an overlapping grant without the pattern wins, and one with the pattern does not:
    ///     the filter only narrows.
    /// </summary>
    /// <param name="innerKeepsPattern">Whether the nested grant carries the pattern as well.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PathAccess_TryOpenRead_OverlappingGrants_AllowWinsUnlessEveryGrantDenies(bool innerKeepsPattern)
    {
        // Arrange: a grant over a folder that withholds *.pem, and a nested grant over one subfolder
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/sub/key.pem", Content);
        PathRule[] grants =
        [
            PathRule.ReadOnly(scratch.PathOf("a"), ["*.pem"]),
            PathRule.ReadOnly(scratch.PathOf("a/sub"), innerKeepsPattern ? ["*.pem"] : null)
        ];
        using var access = Policy(3, scratch, grants).Open();

        // Act: open the file in the nested folder
        var opened = access.TryOpenRead("sub/key.pem", out var file, out var refusal);

        // Assert: permitted when some grant containing it does not withhold it
        Assert.Equal(!innerKeepsPattern, opened);
        if (opened)
        {
            file!.Dispose();
        }
        else
        {
            Assert.Contains("protected pattern", refusal!.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///     Proves a grant root spelled through a link works, and that a deny pattern is still applied
    ///     below the real root.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_RootSpelledThroughALink_IsReadAndPatternsStillApply()
    {
        // Arrange: the grant is named through a junction (or symbolic link) to a folder with two files
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("real/notes.txt", Content);
        scratch.WriteText("real/key.pem", Content);
        var rootLink = LinkFixture.CreateFolderLink(scratch, "linked", "real");
        var policy = new PathPolicy(rootLink, [PathRule.ReadOnly(rootLink, ["*.pem"])]);
        using var access = policy.Open();

        // Act & Assert: an ordinary file is read; a protected one is refused
        Assert.True(access.TryOpenRead("notes.txt", out var file, out _));
        file.Dispose();
        Assert.False(access.TryOpenRead("key.pem", out _, out var refusal));
        Assert.Contains("protected pattern", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a deny pattern that names the grant root is honored when the root is reached through a
    ///     link: the path as written never carries the root's real name, so only the real-path filter can
    ///     withhold it. A name above the root is still not held against the grant.
    /// </summary>
    /// <param name="level">2 for links followed only within grants, 3 for links refused.</param>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void PathAccess_TryOpenRead_PatternNamingTheRootReachedThroughALink_IsRefused(int level)
    {
        // Arrange: a grant named innocently through a link to a folder called "vault", which it withholds
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.CreateFolder("a");
        scratch.WriteText("b/vault/key.txt", OutsideContent);
        var rootLink = LinkFixture.CreateFolderLink(scratch, "docs", "b/vault");
        using var access = Policy(level, scratch, [PathRule.ReadOnly(rootLink, ["vault"])]).Open();

        // Act & Assert: the real name of the root is withheld, wherever the file lies below it
        Assert.False(access.TryOpenRead(Path.Join(rootLink, "key.txt"), out _, out var refusal));
        Assert.Contains("protected pattern", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a deny pattern that names a folder above the grant root is not held against the grant,
    ///     even when the root is reached through a link.
    /// </summary>
    /// <param name="level">2 for links followed only within grants, 3 for links refused.</param>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void PathAccess_TryOpenRead_PatternNamingAFolderAboveTheRootReachedThroughALink_IsRead(int level)
    {
        // Arrange: a grant named through a link to "vault/ws", whose parent is a protected name
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.CreateFolder("a");
        scratch.WriteText("b/vault/ws/note.txt", Content);
        var rootLink = LinkFixture.CreateFolderLink(scratch, "docs", "b/vault/ws");
        using var access = Policy(level, scratch, [PathRule.ReadOnly(rootLink, ["vault"])]).Open();

        // Act & Assert
        Assert.True(access.TryOpenRead(Path.Join(rootLink, "note.txt"), out var file, out _));
        file.Dispose();
    }

    /// <summary>
    ///     Proves a deny pattern that names the grant root is honored for a file reached through a link
    ///     from another grant, where the link is followed within the grants.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_PatternNamingTheRootReachedThroughAnotherGrantsLink_IsRefused()
    {
        // Arrange: a link in grant "a" to files in the root of grant "b/vault", which withholds "vault"
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("b/vault/key.txt", OutsideContent);
        LinkFixture.CreateFolderLink(scratch, "a/docs", "b/vault");
        PathRule[] grants =
        [
            PathRule.ReadOnly(scratch.PathOf("a")),
            PathRule.ReadOnly(scratch.PathOf("b/vault"), ["vault"])
        ];
        using var access = Policy(2, scratch, grants).Open();

        // Act & Assert
        Assert.False(access.TryOpenRead("docs/key.txt", out _, out var refusal));
        AssertRefused(refusal, "protected pattern", scratch);
    }

    /// <summary>
    ///     Proves a root that does not exist is not granted until it exists, and the refusal names it.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_MissingRoot_IsNotGrantedAndIsNamed()
    {
        // Arrange: one existing grant and one grant whose folder does not exist
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/here.txt", Content);
        PathRule[] grants = [PathRule.ReadOnly(scratch.PathOf("a")), PathRule.ReadOnly(scratch.PathOf("later"))];
        using var access = Policy(3, scratch, grants).Open();

        // Act & Assert: the existing grant works; the missing one is refused with the way to resolve it
        Assert.True(access.TryOpenRead("here.txt", out var file, out _));
        file.Dispose();
        Assert.False(access.TryOpenRead(scratch.PathOf("later/x.txt"), out _, out var refusal));
        AssertRefused(refusal, "not granted until it exists", scratch);
        Assert.Contains("'../later'", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that when no granted location exists every call is refused, loudly and the same way.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_NoRootExists_IsRefusedOnEveryCall()
    {
        // Arrange: the only grant is a folder that does not exist
        using var scratch = ScratchDirectory.Create("agentkit-");
        var missing = scratch.PathOf("nowhere");
        var policy = new PathPolicy(scratch.Path, [PathRule.ReadOnly(missing)]);
        using var access = policy.Open();

        // Act & Assert: each call is refused and says the location is not granted until it exists
        Assert.False(access.TryOpenRead(Path.Join(missing, "x.txt"), out _, out var firstRefusal));
        Assert.False(access.TryOpenRead(Path.Join(missing, "y.txt"), out _, out var secondRefusal));
        AssertRefused(firstRefusal, "not granted until it exists", scratch);
        Assert.Equal(firstRefusal.Message, secondRefusal.Message);
    }

    /// <summary>
    ///     Proves a directory is reported as not a file and a missing file as not found, so a tool can
    ///     keep its own wording for each.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_DirectoryAndMissingFile_AreReportedByKind()
    {
        // Arrange: a folder and a name that does not exist
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.CreateFolder("a/folder");
        using var access = Policy(3, scratch).Open();

        // Act & Assert: the kinds differ, and ToResult uses the tool's text for each
        Assert.False(access.TryOpenRead("folder", out _, out var notAFile));
        Assert.Equal(PathRefusalKind.NotAFile, notAFile.Kind);
        Assert.Equal(DenialReason.InvalidRequest, notAFile.Reason);
        Assert.False(access.TryOpenRead("absent.txt", out _, out var notFound));
        Assert.Equal(PathRefusalKind.NotFound, notFound.Kind);
        Assert.Equal(DenialReason.TargetNotFound, notFound.Reason);
        Assert.Equal(
            "Denied (InvalidRequest): is a folder",
            Assert.IsType<string>(notAFile.ToResult("missing", "is a folder")));
        Assert.Equal(
            "Denied (TargetNotFound): missing",
            Assert.IsType<string>(notFound.ToResult("missing", "is a folder")));
        Assert.StartsWith(
            "Denied (TargetNotFound): ",
            Assert.IsType<string>(notFound.ToResult()),
            StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a refusal from a scope that cannot be created (a network share, FAT or a file system
    ///     not known to be local) names the location, the reason and the opt-in.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_ScopeCreationRefusedAsNetwork_NamesTheRootAndTheOptIn()
    {
        // Arrange: a scope factory that refuses the root as the file system library does for a share
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.CreateFolder("a");
        var root = scratch.PathOf("a");
        var policy = new PathPolicy(root, [PathRule.ReadOnly(root)]);
        using var access = policy.OpenWith(
            null,
            options => throw new PathAccessException(PathFault.NetworkRefused, options.Roots[0]));

        // Act & Assert: both refused with the same explanation
        Assert.False(access.TryOpenRead("x.txt", out _, out var refusal));
        AssertRefused(refusal, "AcceptReducedGuarantees", scratch);
        Assert.Contains("network share", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'.'", refusal.Message, StringComparison.Ordinal);
        Assert.False(access.Resources.TryOpen("y.svg", ContentLocation.Root, out _, out var decision));
        Assert.Equal(refusal.Message, decision.Message);
    }

    /// <summary>
    ///     Proves the policy's security settings reach the file scope, with every existing root, read-only.
    /// </summary>
    [Fact]
    public void PathAccess_Open_PolicySecurity_IsPassedToTheScope()
    {
        // Arrange: a level-2 policy that accepts hard links and reduced guarantees, with a missing root
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.CreateFolder("a");
        scratch.CreateFolder("b");
        var policy = new PathPolicy(
            scratch.PathOf("a"),
            [
                PathRule.ReadOnly(scratch.PathOf("a")),
                PathRule.ReadWrite(scratch.PathOf("b")),
                PathRule.ReadOnly(scratch.PathOf("missing"))
            ],
            ToolLimits.Default,
            new PathSecurity { LinkMode = LinkMode.Within, AllowHardLinks = true, AcceptReducedGuarantees = true });
        ScopeOptions? captured = null;

        // Act: open the access with a factory that records the options
        using var access = policy.OpenWith(
            scratch.PathOf("base"),
            options =>
            {
                captured = options;
                return Scope.Create(options);
            });

        // Assert: one read-only scope over the roots that exist (read-write ones included)
        Assert.NotNull(captured);
        Assert.Equal(LinkMode.Within, captured.LinkMode);
        Assert.True(captured.ReadOnly);
        Assert.True(captured.AllowHardLinks);
        Assert.True(captured.AcceptReducedGuarantees);
        Assert.Equal(scratch.PathOf("base"), captured.BaseDirectory);
        Assert.Equal([scratch.PathOf("a"), scratch.PathOf("b")], captured.Roots);
    }

    /// <summary>
    ///     Proves a level-1 access is a read-only scope that follows links with no roots.
    /// </summary>
    [Fact]
    public void PathAccess_Open_UnrestrictedPolicy_IsAFollowingReadOnlyScopeWithoutRoots()
    {
        // Arrange: a level-1 read-write policy
        using var scratch = ScratchDirectory.Create("agentkit-");
        var policy = PathPolicy.Unrestricted(scratch.Path, AccessLevel.ReadWrite);
        ScopeOptions? captured = null;

        // Act: open the access with a recording factory
        using var access = policy.OpenWith(
            null,
            options =>
            {
                captured = options;
                return Scope.Create(options);
            });

        // Assert: the reader is read-only, follows links and has no roots, whatever the access level
        Assert.NotNull(captured);
        Assert.Equal(LinkMode.Follow, captured.LinkMode);
        Assert.True(captured.ReadOnly);
        Assert.Empty(captured.Roots);
    }

    /// <summary>
    ///     Proves the resolver of a document holds a reference to the grants and states the refusal
    ///     in AgentKit's words, and that a reference above the base folder under another grant works.
    /// </summary>
    [Fact]
    public void PathAccess_Resources_ReferencesAreHeldToTheGrants()
    {
        // Arrange: a document folder a/doc, a sibling grant b, and an ungranted c
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/doc/inside.txt", Content);
        scratch.WriteText("b/other.txt", Content);
        scratch.WriteText("c/outside.txt", OutsideContent);
        PathRule[] grants = [PathRule.ReadOnly(scratch.PathOf("a")), PathRule.ReadOnly(scratch.PathOf("b"))];
        using var access = Policy(3, scratch, grants).Open(scratch.PathOf("a/doc"));
        var referrer = ContentLocation.Parse("doc.svg");

        // Act & Assert: the first two open; the third is refused in AgentKit's words without a host path
        Assert.True(access.Resources.TryOpen("inside.txt", referrer, out var insideResource, out _));
        insideResource.Dispose();
        Assert.True(access.Resources.TryOpen("../../b/other.txt", referrer, out var siblingResource, out _));
        siblingResource.Dispose();
        Assert.False(access.Resources.TryOpen("../../c/outside.txt", referrer, out _, out var decision));
        Assert.False(decision.IsAllowed);
        Assert.Contains("outside every permitted location", decision.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(scratch.Path, decision.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Proves a reference through a link follows the level: refused at level 3 with the remedy,
    ///     followed to another grant at level 2.
    /// </summary>
    [Fact]
    public void PathAccess_Resources_ReferenceThroughALink_FollowsTheLevel()
    {
        // Arrange: a link in the first grant to the second grant
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("b/shared.txt", Content);
        LinkFixture.CreateFolderLink(scratch, "a/to-b", "b");
        PathRule[] grants = [PathRule.ReadOnly(scratch.PathOf("a")), PathRule.ReadOnly(scratch.PathOf("b"))];
        var referrer = ContentLocation.Parse("doc.svg");

        // Act & Assert: refused at level 3 with the remedy and no host path; followed at level 2
        using var block = Policy(3, scratch, grants).Open();
        Assert.False(block.Resources.TryOpen("to-b/shared.txt", referrer, out _, out var decision));
        Assert.Contains("level 3 refuses links", decision.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(scratch.Path, decision.Message, StringComparison.OrdinalIgnoreCase);
        using var within = Policy(2, scratch, grants).Open();
        Assert.True(within.Resources.TryOpen("to-b/shared.txt", referrer, out var resource, out _));
        resource.Dispose();
    }

    /// <summary>
    ///     Proves a reference to a protected name is refused by the deny patterns.
    /// </summary>
    [Fact]
    public void PathAccess_Resources_ProtectedReference_IsRefused()
    {
        // Arrange: a grant that withholds *.pem, holding one such file and one ordinary file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/key.pem", Content);
        scratch.WriteText("a/ok.txt", Content);
        PathRule[] grants = [PathRule.ReadOnly(scratch.PathOf("a"), ["*.pem"])];
        using var access = Policy(3, scratch, grants).Open();
        var referrer = ContentLocation.Parse("doc.svg");

        // Act & Assert: the protected name is refused; the ordinary one opens
        Assert.False(access.Resources.TryOpen("key.pem", referrer, out _, out var decision));
        Assert.Contains("protected pattern", decision.Message, StringComparison.Ordinal);
        Assert.True(access.Resources.TryOpen("ok.txt", referrer, out var resource, out _));
        resource.Dispose();
    }

    /// <summary>
    ///     Proves enumeration lists permitted files at any depth, hidden or not, and never lists a file
    ///     a deny pattern withholds.
    /// </summary>
    [Fact]
    public void PathAccess_EnumerateFiles_PermittedFiles_AreListedAndProtectedOnesAreNot()
    {
        // Arrange: nested files, a dot-prefixed file and a protected file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/top.txt", Content);
        scratch.WriteText("a/nested/deep.txt", Content);
        scratch.WriteText("a/.gitignore", "bin/");
        scratch.WriteText("a/secret.pem", Content);
        scratch.WriteText("a/vault/inside.txt", Content);
        var policy = new PathPolicy(
            scratch.PathOf("a"),
            [PathRule.ReadWrite(scratch.PathOf("a"), ["*.pem", "vault"])]);
        using var access = policy.Open();

        // Act: enumerate the working directory
        var files = access.EnumerateFiles(policy.WorkingDirectory, "*").Select(Path.GetFileName).ToArray();

        // Assert: what a read would permit, and nothing it would refuse
        Assert.Contains("top.txt", files);
        Assert.Contains("deep.txt", files);
        Assert.Contains(".gitignore", files);
        Assert.DoesNotContain("secret.pem", files);
        Assert.DoesNotContain("inside.txt", files);
    }

    /// <summary>
    ///     Proves enumeration of a refused directory, an omitted directory and a relative directory.
    /// </summary>
    [Fact]
    public void PathAccess_EnumerateFiles_Directories_AreInterpretedAsAReadIs()
    {
        // Arrange: files in the working directory, a subfolder and an ungranted folder
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/top.txt", Content);
        scratch.WriteText("a/sub/deep.txt", Content);
        scratch.WriteText("c/secret.txt", OutsideContent);
        using var access = Policy(3, scratch).Open();

        // Act: enumerate an ungranted directory, no directory, and a relative one
        var refused = access.EnumerateFiles(scratch.PathOf("c"), "*");
        var omitted = access.EnumerateFiles(null, "*").Select(Path.GetFileName).ToArray();
        var relative = access.EnumerateFiles("sub", "*").Select(Path.GetFileName).ToArray();

        // Assert: nothing for the refused one, the anchor for none, and only the named folder otherwise
        Assert.Empty(refused);
        Assert.Contains("top.txt", omitted);
        Assert.Equal(["deep.txt"], relative);
    }

    /// <summary>
    ///     Proves a listing never enters a link, whatever the level, and never names a file outside.
    /// </summary>
    /// <param name="level">The security level.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void PathAccess_EnumerateFiles_FolderLink_IsNeverEntered(int level)
    {
        // Arrange: a link to an ungranted folder beside a plain file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/top.txt", Content);
        scratch.WriteText("c/secret.txt", OutsideContent);
        LinkFixture.CreateFolderLink(scratch, "a/out", "c");
        using var access = Policy(level, scratch).Open();

        // Act: enumerate the working directory
        var files = access.EnumerateFiles(null, "*").Select(Path.GetFileName).ToArray();

        // Assert: only the plain file is listed
        Assert.Equal(["top.txt"], files);
    }

    /// <summary>
    ///     Proves a hard-linked file is listed at every level (the read refuses it, the listing does not
    ///     open each file).
    /// </summary>
    [Fact]
    public void PathAccess_EnumerateFiles_HardLinkedFile_IsListedAtEveryLevel()
    {
        // Arrange: a file with a second name in the granted folder
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/original.txt", Content);
        LinkFixture.CreateHardLink(scratch, "a/second.txt", "a/original.txt");

        // Act & Assert: both names are listed at each level
        foreach (var level in new[] { 3, 2, 1 })
        {
            using var access = Policy(level, scratch).Open();
            var listed = access.EnumerateFiles(null, "*").Select(Path.GetFileName).Order().ToArray();
            Assert.Equal(["original.txt", "second.txt"], listed);
        }
    }

    /// <summary>
    ///     Proves a symbolic link to a file is listed only where the level follows it.
    /// </summary>
    [Fact]
    public void PathAccess_EnumerateFiles_FileLink_IsListedOnlyWhereTheLevelFollowsIt()
    {
        // Arrange: a symbolic link to a file in the granted folder
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/original.txt", Content);
        LinkFixture.CreateFileLink(scratch, "a/link.txt", "a/original.txt");

        // Act: enumerate at each level
        var listed = new Dictionary<int, string[]>();
        foreach (var level in new[] { 3, 2, 1 })
        {
            using var access = Policy(level, scratch).Open();
            listed[level] = [.. access.EnumerateFiles(null, "*").Select(Path.GetFileName).Order()!];
        }

        // Assert: level 3 follows no link; levels 2 and 1 list the link as well
        Assert.Equal(["original.txt"], listed[3]);
        Assert.Equal(["link.txt", "original.txt"], listed[2]);
        Assert.Equal(["link.txt", "original.txt"], listed[1]);
    }

    /// <summary>
    ///     Proves a null or empty search pattern is a programming error.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void PathAccess_EnumerateFiles_MissingPattern_ThrowsArgumentException(string? pattern)
    {
        // Arrange: any access
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.CreateFolder("a");
        using var access = Policy(3, scratch).Open();

        // Act & Assert: the pattern is the tool's, not the model's
        Assert.ThrowsAny<ArgumentException>(() => access.EnumerateFiles(null, pattern!));
    }
}
