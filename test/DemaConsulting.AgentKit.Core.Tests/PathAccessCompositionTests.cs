using DemaConsulting.AgentKit.Tests.Shared;
using DemaConsulting.FileScope;

namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     Unit tests for the composition of a <see cref="PathAccess"/> with the policies a delegated policy
///     was narrowed from: every read, listing and referenced resource must pass the delegated policy's
///     own checks <em>and</em> each parent's, each decided by the file system on the opened entry.
/// </summary>
/// <remarks>
///     <para>
///     Every scenario builds a scratch layout with a granted folder <c>a</c> (the working directory), an
///     optional second granted folder <c>b</c> and an ungranted folder <c>c</c>. The link fixtures exist
///     when the policy is built, so the lexical decision passes and only the file system can refuse.
///     </para>
///     <para>
///     The tests that need a case-sensitive file system run on Linux only, and say so with
///     <see cref="Assert.SkipUnless"/>; every other scenario runs on every platform.
///     </para>
/// </remarks>
public class PathAccessCompositionTests
{
    private const string Content = "granted-content";

    private const string OutsideContent = "outside-content";

    /// <summary>
    ///     Builds a contained policy over the layout, anchored at <c>a</c>.
    /// </summary>
    /// <param name="level">2 for links followed only within grants, 3 for links refused.</param>
    /// <param name="grants">The grants of the policy; the first grant's root is the working directory.</param>
    /// <returns>The policy.</returns>
    private static PathPolicy Policy(int level, params PathRule[] grants)
    {
        return new PathPolicy(grants[0].Root!, grants, ToolLimits.Default, Level(level));
    }

    /// <summary>
    ///     Gets the security of a contained level.
    /// </summary>
    /// <param name="level">2 or 3.</param>
    /// <returns>The security.</returns>
    private static PathSecurity Level(int level)
    {
        return new PathSecurity { LinkMode = level == 2 ? LinkMode.Within : LinkMode.Block };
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
    ///     Proves a plain file is read through a chain of narrowed policies, at every pair of levels, so
    ///     the real paths the two scopes report for one entry agree on this platform.
    /// </summary>
    /// <param name="parentLevel">The parent's level.</param>
    /// <param name="childLevel">The child's level.</param>
    [Theory]
    [InlineData(3, 3)]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    public void PathAccess_TryOpenRead_PlainPathThroughTheChain_IsRead(int parentLevel, int childLevel)
    {
        // Arrange: a plain file, a parent, a child and a grandchild over the same folder
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/plain.txt", Content);
        var root = scratch.PathOf("a");
        var parent = Policy(parentLevel, PathRule.ReadOnly(root));
        var child = parent.Narrowed([PathRule.ReadOnly(root)], Level(childLevel));
        var grandchild = child.Narrowed([PathRule.ReadOnly(root)]);

        // Act & Assert: each opens it, reporting the lexical path
        foreach (var policy in new[] { parent, child, grandchild })
        {
            using var access = policy.Open();
            Assert.True(access.TryOpenRead("plain.txt", out var file, out var refusal), refusal?.Message);
            using (file)
            {
                Assert.Equal(scratch.PathOf("a/plain.txt"), file.Path);
                Assert.False(file.ReducedGuarantees);
                Assert.Equal(Content, ReadAll(file));
            }
        }
    }

    /// <summary>
    ///     Proves a child grant whose root is a link leading outside its parent yields nothing: the
    ///     parent's own scope refuses the entry, at levels 3 and 2, although the child's scope, which
    ///     trusts its roots, would read it.
    /// </summary>
    /// <param name="level">The parent's level.</param>
    /// <param name="remedy">The text the refusal must carry.</param>
    [Theory]
    [InlineData(3, "level 3 refuses links")]
    [InlineData(2, "outside every permitted location")]
    public void PathAccess_TryOpenRead_ChildRootLinkedOutsideTheParent_IsRefused(int level, string remedy)
    {
        // Arrange: a link inside the parent's folder to an ungranted folder, used as the child's root
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("c/secret.txt", OutsideContent);
        var link = LinkFixture.CreateFolderLink(scratch, "a/out", "c");
        var parent = Policy(level, PathRule.ReadOnly(scratch.PathOf("a")));
        var child = parent.Narrowed([PathRule.ReadOnly(link)]);
        var request = Path.Join(link, "secret.txt");

        // Act: the same grant on a policy of its own reads the file (the hole), the child does not
        using var alone = Policy(level, PathRule.ReadOnly(link)).Open();
        using var access = child.Open();
        var aloneOpened = alone.TryOpenRead(request, out var leaked, out _);
        leaked?.Dispose();

        // Assert: refused by the parent, with its remedy, naming no host path and no content
        Assert.True(aloneOpened);
        Assert.False(access.TryOpenRead(request, out _, out var refusal));
        Assert.Equal(DenialReason.PathNotPermitted, refusal.Reason);
        Assert.Contains(remedy, refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(scratch.Path, refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(OutsideContent, refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a parent's deny pattern withholds the real path of a file the child opened through a
    ///     link, although the child's own grants carry no pattern.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_ParentDenyPatternOnTheRealPath_WithholdsInTheChild()
    {
        // Arrange: the parent withholds the folder "vault" of its second grant; links with innocent names
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("b/vault/key.txt", OutsideContent);
        scratch.WriteText("b/open/note.txt", Content);
        LinkFixture.CreateFolderLink(scratch, "a/docs", "b/vault");
        LinkFixture.CreateFolderLink(scratch, "a/notes", "b/open");
        var parent = Policy(
            2,
            PathRule.ReadOnly(scratch.PathOf("a")),
            PathRule.ReadOnly(scratch.PathOf("b"), ["vault"]));
        var child = parent.Narrowed([PathRule.ReadOnly(scratch.PathOf("a")), PathRule.ReadOnly(scratch.PathOf("b"))]);
        using var access = child.Open();

        // Act & Assert: the protected real name is refused, with its remedy; the ordinary one is read
        Assert.False(access.TryOpenRead("docs/key.txt", out _, out var refusal));
        Assert.Contains("Ask the host to narrow the pattern", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(scratch.Path, refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(access.TryOpenRead("notes/note.txt", out var ordinary, out _));
        ordinary.Dispose();
    }

    /// <summary>
    ///     Proves the stricter level wins on every axis: a child of a level-2 parent at level 3 refuses a
    ///     link the parent follows, and a child with narrower grants refuses a link to a location only the
    ///     parent grants.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_ChildAndParent_StricterSideWins()
    {
        // Arrange: a level-2 parent over a and b, and a link in a to b
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("b/shared.txt", Content);
        scratch.WriteText("a/plain.txt", Content);
        LinkFixture.CreateFolderLink(scratch, "a/to-b", "b");
        var parent = Policy(2, PathRule.ReadOnly(scratch.PathOf("a")), PathRule.ReadOnly(scratch.PathOf("b")));
        var strict = parent.Narrowed(security: Level(3));
        var narrow = parent.Narrowed([PathRule.ReadOnly(scratch.PathOf("a"))]);

        // Act & Assert: the parent follows the link; the stricter level refuses it; narrower grants refuse it
        using var parentAccess = parent.Open();
        Assert.True(parentAccess.TryOpenRead("to-b/shared.txt", out var followed, out _));
        followed.Dispose();
        using var strictAccess = strict.Open();
        Assert.False(strictAccess.TryOpenRead("to-b/shared.txt", out _, out var blocked));
        Assert.Contains("level 3 refuses links", blocked.Message, StringComparison.Ordinal);
        Assert.True(strictAccess.TryOpenRead("plain.txt", out var plain, out _));
        plain.Dispose();
        using var narrowAccess = narrow.Open();
        Assert.False(narrowAccess.TryOpenRead("to-b/shared.txt", out _, out var outside));
        Assert.Contains("outside every permitted location", outside.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a level-1 parent, which has no roots, confines nothing but still withholds its deny
    ///     patterns, so the child is bounded by its own grants and the parent's patterns.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_Level1Parent_ContributesItsDenyPatternsOnly()
    {
        // Arrange: a level-1 parent withholding *.pem and a level-3 child confined to a
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/key.pem", Content);
        scratch.WriteText("a/ok.txt", Content);
        scratch.WriteText("c/other.txt", Content);
        var parent = PathPolicy.Unrestricted(scratch.PathOf("a"), AccessLevel.ReadWrite, ["*.pem"]);
        var child = parent.Narrowed([PathRule.ReadOnly(scratch.PathOf("a"))], Level(3));
        using var access = child.Open();

        // Act & Assert: the pattern withholds, the grant confines, the ordinary file is read
        Assert.False(access.TryOpenRead("key.pem", out _, out var withheld));
        Assert.Contains("protected pattern", withheld.Message, StringComparison.Ordinal);
        Assert.False(access.TryOpenRead(scratch.PathOf("c/other.txt"), out _, out _));
        Assert.True(access.TryOpenRead("ok.txt", out var file, out _));
        file.Dispose();
    }

    /// <summary>
    ///     Proves a parent whose scope cannot be created refuses the child with the parent's explanation.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_ParentScopeCannotBeCreated_RefusesTheChild()
    {
        // Arrange: a child whose parent's scope is refused as a network location (the parent's scope is
        // created first)
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/plain.txt", Content);
        var root = scratch.PathOf("a");
        var child = Policy(3, PathRule.ReadOnly(root)).Narrowed([PathRule.ReadOnly(root)]);
        var created = 0;
        using var access = child.OpenWith(
            null,
            options => created++ == 0
                ? throw new PathAccessException(PathFault.NetworkRefused, options.Roots[0])
                : Scope.Create(options));

        // Act & Assert: the child's own scope is fine, yet the read is refused with the parent's reason
        Assert.False(access.TryOpenRead("plain.txt", out _, out var refusal));
        Assert.Contains("AcceptReducedGuarantees", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(2, created);
    }

    /// <summary>
    ///     Proves the access creates one scope per level of the chain, so the cost of a delegated read
    ///     grows with the depth and never with the number of files.
    /// </summary>
    [Fact]
    public void PathAccess_Open_ChainOfPolicies_CreatesOneScopePerLevel()
    {
        // Arrange: a policy, its child and its grandchild
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.CreateFolder("a");
        var root = scratch.PathOf("a");
        var parent = Policy(3, PathRule.ReadOnly(root));
        var child = parent.Narrowed([PathRule.ReadOnly(root)]);
        var grandchild = child.Narrowed([PathRule.ReadOnly(root)]);
        var created = 0;

        // Act: open each with a counting factory
        var counts = new List<int>();
        foreach (var policy in new[] { parent, child, grandchild })
        {
            created = 0;
            using var access = policy.OpenWith(
                null,
                options =>
                {
                    created++;
                    return Scope.Create(options);
                });
            counts.Add(created);
        }

        // Assert: one scope for each level
        Assert.Equal([1, 2, 3], counts);
    }

    /// <summary>
    ///     Proves a listing of a child root that leads outside the parent shows nothing, and that a
    ///     listing omits what the parent's deny patterns withhold.
    /// </summary>
    [Fact]
    public void PathAccess_EnumerateFiles_ParentRefusesTheFolderOrTheName_ListsNothingForIt()
    {
        // Arrange: a link in a to c, a *.pem file in a, and a child over both a and the link
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("c/secret.txt", OutsideContent);
        scratch.WriteText("a/key.pem", Content);
        scratch.WriteText("a/ok.txt", Content);
        var link = LinkFixture.CreateFolderLink(scratch, "a/out", "c");
        var parent = new PathPolicy(
            scratch.PathOf("a"),
            [PathRule.ReadOnly(scratch.PathOf("a"), ["*.pem"])]);
        var linked = parent.Narrowed([PathRule.ReadOnly(link)]);
        var plain = parent.Narrowed([PathRule.ReadOnly(scratch.PathOf("a"))]);

        // Act: list each child's working area
        using var linkedAccess = linked.Open();
        using var plainAccess = plain.Open();
        var viaLink = linkedAccess.EnumerateFiles(link, "*").ToArray();
        var names = plainAccess.EnumerateFiles(scratch.PathOf("a"), "*").Select(Path.GetFileName).ToArray();

        // Assert: nothing through the escaping root; the parent's pattern applies to the plain child
        Assert.Empty(viaLink);
        Assert.Contains("ok.txt", names);
        Assert.DoesNotContain("key.pem", names);
    }

    /// <summary>
    ///     Proves a listing omits a link entry that an ancestor policy refuses, exactly as a read of
    ///     it is refused, and still lists a link the ancestor confirms.
    /// </summary>
    [Fact]
    public void PathAccess_EnumerateFiles_LinkEntryAnAncestorRefuses_IsNotListed()
    {
        // Arrange: in the parent's folder a link to an ungranted file, a link to a file inside the
        // parent and a plain file; the child also grants the ungranted folder, so its own scope follows
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("c/secret.txt", OutsideContent);
        scratch.WriteText("a/real.txt", Content);
        scratch.WriteText("a/plain.txt", Content);
        LinkFixture.CreateFileLink(scratch, "a/alias.txt", "c/secret.txt");
        LinkFixture.CreateFileLink(scratch, "a/inside.txt", "a/real.txt");
        var parent = Policy(2, PathRule.ReadOnly(scratch.PathOf("a")));
        var child = parent.Narrowed(
            [PathRule.ReadOnly(scratch.PathOf("a")), PathRule.ReadOnly(scratch.PathOf("c"))]);

        // Act: read and list through the child, and list through the parent
        using var childAccess = child.Open();
        using var parentAccess = parent.Open();
        var read = childAccess.TryOpenRead("alias.txt", out var leaked, out var refusal);
        leaked?.Dispose();
        var childNames = childAccess.EnumerateFiles(scratch.PathOf("a"), "*").Select(Path.GetFileName).ToArray();
        var parentNames = parentAccess.EnumerateFiles(scratch.PathOf("a"), "*").Select(Path.GetFileName).ToArray();

        // Assert: the read is refused and the listing agrees; the link inside the parent is still listed
        Assert.False(read);
        Assert.Equal(DenialReason.PathNotPermitted, refusal?.Reason);
        foreach (var names in new[] { childNames, parentNames })
        {
            Assert.DoesNotContain("alias.txt", names);
            Assert.Contains("plain.txt", names);
            Assert.Contains("inside.txt", names);
        }
    }

    /// <summary>
    ///     Proves a referenced resource a parent refuses keeps the parent's own wording, rather than
    ///     being reported as a protected pattern.
    /// </summary>
    [Fact]
    public void PathAccess_Resources_ParentRefusal_KeepsItsWording()
    {
        // Arrange: a document folder that is a link leading outside the parent, used as the child's root
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("c/image.txt", OutsideContent);
        var link = LinkFixture.CreateFolderLink(scratch, "a/out", "c");
        var parent = Policy(3, PathRule.ReadOnly(scratch.PathOf("a")));
        var child = parent.Narrowed([PathRule.ReadOnly(link)]);
        using var access = child.Open(link);

        // Act: a reference beside the document
        var opened = access.Resources.TryOpen("image.txt", ContentLocation.Parse("doc.svg"), out _, out var decision);

        // Assert: refused in the parent's words (a link at level 3), naming no host path
        Assert.False(opened);
        Assert.Contains("level 3 refuses links", decision.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("protected pattern", decision.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(scratch.Path, decision.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Proves a referenced resource a parent permits is opened through a chain, so the identity a
    ///     resolver reports for it agrees with the real path the parent's scope reports, and one the
    ///     parent's deny pattern withholds is refused.
    /// </summary>
    [Fact]
    public void PathAccess_Resources_ReferenceThroughTheChain_IsOpenedUnlessWithheld()
    {
        // Arrange: a document folder under a parent that withholds *.pem, and a child over the same folder
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/doc/inside.txt", Content);
        scratch.WriteText("a/doc/key.pem", Content);
        var parent = Policy(3, PathRule.ReadOnly(scratch.PathOf("a"), ["*.pem"]));
        var child = parent.Narrowed([PathRule.ReadOnly(scratch.PathOf("a"))]);
        using var access = child.Open(scratch.PathOf("a/doc"));
        var referrer = ContentLocation.Parse("doc.svg");

        // Act & Assert: the ordinary reference opens; the withheld one is refused as a protected pattern
        Assert.True(access.Resources.TryOpen("inside.txt", referrer, out var resource, out var allowed), allowed.Message);
        resource.Dispose();
        Assert.False(access.Resources.TryOpen("key.pem", referrer, out _, out var decision));
        Assert.Contains("protected pattern", decision.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a deny pattern is matched against the real on-disk name ignoring case: a link with an
    ///     innocent name to a folder whose on-disk name differs from the pattern only in case is refused,
    ///     on every platform.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_DenyPatternAgainstTheOnDiskName_IgnoresCase()
    {
        // Arrange: a grant withholding "secret", and a folder that is called "SeCrEt" on disk
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("b/SeCrEt/key.txt", OutsideContent);
        LinkFixture.CreateFolderLink(scratch, "a/docs", "b/SeCrEt");
        var policy = Policy(
            2,
            PathRule.ReadOnly(scratch.PathOf("a")),
            PathRule.ReadOnly(scratch.PathOf("b"), ["secret"]));
        using var access = policy.Open();

        // Act & Assert: refused as a protected pattern
        Assert.False(access.TryOpenRead("docs/key.txt", out _, out var refusal));
        Assert.Contains("protected pattern", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves, on a case-sensitive file system, that a pattern withholds every case variant of a name
    ///     in a policy and in a policy narrowed from it, so a child cannot read <c>SECRET</c> under a parent
    ///     that withholds <c>secret</c>.
    /// </summary>
    [Fact]
    public void PathAccess_TryOpenRead_DenyPatternOnACaseSensitiveFileSystem_WithholdsEveryCaseVariant()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Distinct-case sibling folders need a case-sensitive file system.");

        // Arrange: three folders that differ only in case, a parent withholding "secret", and a child with
        // its own grant stating no pattern
        using var scratch = ScratchDirectory.Create("agentkit-");
        foreach (var name in new[] { "secret", "SECRET", "Secret" })
        {
            scratch.WriteText($"a/{name}/key.txt", OutsideContent);
        }

        scratch.WriteText("a/open.txt", Content);
        var root = scratch.PathOf("a");
        var parent = Policy(3, PathRule.ReadOnly(root, ["secret"]));
        var child = parent.Narrowed([PathRule.ReadOnly(root)]);

        // Act & Assert: every variant is refused through both, and an ordinary file is read
        foreach (var policy in new[] { parent, child })
        {
            using var access = policy.Open();
            foreach (var name in new[] { "secret", "SECRET", "Secret" })
            {
                Assert.False(access.TryOpenRead($"{name}/key.txt", out _, out var refusal), name);
                Assert.Contains("protected pattern", refusal.Message, StringComparison.Ordinal);
            }

            Assert.True(access.TryOpenRead("open.txt", out var file, out _));
            file.Dispose();
        }
    }
}
