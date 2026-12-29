using DemaConsulting.AgentKit.Core;
using DemaConsulting.AgentKit.Tests.Shared;
using DemaConsulting.AgentKit.Tools.File;
using DemaConsulting.AgentKit.Tools.Tests.TextFile;
using DemaConsulting.FileScope;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Tools.Tests.File;

/// <summary>
///     Link-confinement tests for the <see cref="FileCopyTool"/> class: the source is read through the
///     security level, so a link or hard link the level refuses is never copied, and a destination
///     that is a link is never written through.
/// </summary>
public class FileCopyToolLinkTests
{
    /// <summary>
    ///     Proves a plain source is copied at every level.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task FileCopyTool_Copy_PlainSource_IsCopiedAtEveryLevel(int level)
    {
        // Arrange: a plain file inside the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken);
        var tool = CreateTool(level, scratch);

        // Act: copy it
        var result = await InvokeAsync(tool, "plain.txt", "copy.txt");

        // Assert: copied with the content
        Assert.Equal("Copied the file.", Assert.IsType<string>(result));
        Assert.Equal(LinkConfinement.GrantedToken, await ReadAsync(scratch, "ws/copy.txt"));
    }

    /// <summary>
    ///     Proves a file link inside the grant to a file outside every grant is refused at levels 3 and
    ///     2: nothing is copied, the remedy is named and nothing from outside is disclosed.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <param name="remedy">The remedy text the refusal carries.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(3, LinkConfinement.Level3LinkRemedy)]
    [InlineData(2, LinkConfinement.Level2LinkRemedy)]
    public async Task FileCopyTool_Copy_SourceFileLinkOutsideTheGrant_IsRefusedAtBlockAndWithin(int level, string remedy)
    {
        // Arrange: a file link inside the working directory to an ungranted file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("outside/secret.txt", LinkConfinement.OutsideToken);
        LinkFixture.CreateFileLink(scratch, "ws/alias.txt", "outside/secret.txt");
        var tool = CreateTool(level, scratch);

        // Act: copy the link
        var result = await InvokeAsync(tool, "alias.txt", "copy.txt");

        // Assert: refused with the remedy; no destination was created
        LinkConfinement.AssertRefusal(result, remedy, scratch);
        Assert.False(System.IO.File.Exists(scratch.PathOf("ws/copy.txt")));
    }

    /// <summary>
    ///     Proves a file link to a file in another granted location is copied at level 2 and refused
    ///     at level 3.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task FileCopyTool_Copy_SourceFileLinkToAGrantedLocation_IsCopiedAtWithin()
    {
        // Arrange: a file link inside the working directory to a file of a second granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFileLink(scratch, "ws/alias.txt", "other/shared.txt");
        var tool = CreateTool(2, scratch, grantOther: true);

        // Act: copy the link
        var result = await InvokeAsync(tool, "alias.txt", "copy.txt");

        // Assert: the target's content is copied to a regular file
        Assert.Equal("Copied the file.", Assert.IsType<string>(result));
        Assert.Equal(LinkConfinement.GrantedToken, await ReadAsync(scratch, "ws/copy.txt"));
        Assert.Null(new FileInfo(scratch.PathOf("ws/copy.txt")).LinkTarget);
    }

    /// <summary>
    ///     Proves a file link to a file in another granted location is refused at level 3, which
    ///     refuses every link.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task FileCopyTool_Copy_SourceFileLinkToAGrantedLocation_IsRefusedAtBlock()
    {
        // Arrange: a file link inside the working directory to a file of a second granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFileLink(scratch, "ws/alias.txt", "other/shared.txt");
        var tool = CreateTool(3, scratch, grantOther: true);

        // Act: copy the link
        var result = await InvokeAsync(tool, "alias.txt", "copy.txt");

        // Assert: refused as a link; no destination was created
        LinkConfinement.AssertRefusal(result, LinkConfinement.Level3LinkRemedy, scratch);
        Assert.False(System.IO.File.Exists(scratch.PathOf("ws/copy.txt")));
    }

    /// <summary>
    ///     Proves a source reached through a folder link that leads outside the grant is refused at
    ///     levels 3 and 2.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <param name="remedy">The remedy text the refusal carries.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(3, LinkConfinement.Level3LinkRemedy)]
    [InlineData(2, LinkConfinement.Level2LinkRemedy)]
    public async Task FileCopyTool_Copy_SourceThroughAFolderLinkOutside_IsRefusedAtBlockAndWithin(int level, string remedy)
    {
        // Arrange: a folder link inside the working directory to an ungranted folder holding a file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("outside/secret.txt", LinkConfinement.OutsideToken);
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var tool = CreateTool(level, scratch);

        // Act: copy the file through the link
        var result = await InvokeAsync(tool, "out-link/secret.txt", "copy.txt");

        // Assert: refused with the remedy; no destination was created
        LinkConfinement.AssertRefusal(result, remedy, scratch);
        Assert.False(System.IO.File.Exists(scratch.PathOf("ws/copy.txt")));
    }

    /// <summary>
    ///     Proves a hard-linked source is refused by default and copied once the policy allows hard
    ///     links.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task FileCopyTool_Copy_SourceHardLinkedFile_IsRefusedByDefaultAndCopiedWhenAllowed()
    {
        // Arrange: a file inside the grant that has a second name, under both policies
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateHardLink(scratch, "ws/hard.txt", "ws/shared.txt");
        var strict = CreateTool(3, scratch);
        var allowing = CreateTool(3, scratch, allowHardLinks: true);

        // Act: copy through each
        var refused = await InvokeAsync(strict, "hard.txt", "refused.txt");
        var copied = await InvokeAsync(allowing, "hard.txt", "copied.txt");

        // Assert: refused by default with the remedy; copied when allowed
        LinkConfinement.AssertRefusal(refused, LinkConfinement.HardLinkRemedy, scratch);
        Assert.False(System.IO.File.Exists(scratch.PathOf("ws/refused.txt")));
        Assert.Equal("Copied the file.", Assert.IsType<string>(copied));
        Assert.Equal(LinkConfinement.GrantedToken, await ReadAsync(scratch, "ws/copied.txt"));
    }

    /// <summary>
    ///     Proves a deny pattern is applied to the real path behind a link: a file whose real name is
    ///     denied is refused through a link that does not carry the name.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task FileCopyTool_Copy_SourceRealNameDenied_IsRefusedAtWithin()
    {
        // Arrange: a link to a granted location whose grant denies *.key, holding a denied and a permitted file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/token.key", LinkConfinement.OutsideToken);
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/vault-link", "other");
        var tool = CreateTool(2, scratch, grantOther: true, otherDenyPatterns: ["*.key"]);

        // Act: copy the denied file and the permitted file through the link
        var denied = await InvokeAsync(tool, "vault-link/token.key", "denied.txt");
        var allowed = await InvokeAsync(tool, "vault-link/shared.txt", "allowed.txt");

        // Assert: the denied real name is refused without disclosure and copies nothing
        var deniedText = Assert.IsType<string>(denied);
        Assert.StartsWith("Denied (PathNotPermitted)", deniedText, StringComparison.Ordinal);
        LinkConfinement.AssertDisclosesNothing(deniedText, scratch);
        Assert.False(System.IO.File.Exists(scratch.PathOf("ws/denied.txt")));
        Assert.Equal("Copied the file.", Assert.IsType<string>(allowed));
        Assert.Equal(LinkConfinement.GrantedToken, await ReadAsync(scratch, "ws/allowed.txt"));
    }

    /// <summary>
    ///     Proves a destination that is a link, existing or dangling, is refused with or without the
    ///     overwrite flag and leaves what the link leads to unchanged.
    /// </summary>
    /// <param name="overwrite">Whether the request permits an overwrite.</param>
    /// <param name="dangling">Whether the link's target has been removed.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task FileCopyTool_Copy_DestinationFileLink_IsRefusedAndTargetUnchanged(bool overwrite, bool dangling)
    {
        // Arrange: a source and a destination that is a file link to another file in the grant
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/source.txt", LinkConfinement.GrantedToken);
        scratch.WriteText("ws/target.txt", "kept");
        LinkFixture.CreateFileLink(scratch, "ws/dest-link.txt", "ws/target.txt");
        if (dangling)
        {
            System.IO.File.Delete(scratch.PathOf("ws/target.txt"));
        }

        var tool = CreateTool(2, scratch);

        // Act: copy onto the link
        var result = await InvokeAsync(tool, "source.txt", "dest-link.txt", overwrite);

        // Assert: refused as a link, and the link's target is neither written nor created
        LinkConfinement.AssertRefusal(result, "does not write through a link", scratch);
        if (dangling)
        {
            Assert.False(System.IO.File.Exists(scratch.PathOf("ws/target.txt")));
        }
        else
        {
            Assert.Equal("kept", await ReadAsync(scratch, "ws/target.txt"));
        }
    }

    /// <summary>
    ///     Proves a copy of a file onto itself is refused and leaves the file intact.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task FileCopyTool_Copy_SourceSameAsDestination_IsRefusedAndLeavesTheFileIntact()
    {
        // Arrange: a file, addressed once plainly and once through a redundant segment
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken);
        scratch.WriteText("ws/sub/keep.txt", "x");
        var tool = CreateTool(2, scratch);

        // Act: copy it onto itself with the overwrite permitted
        var plain = await InvokeAsync(tool, "plain.txt", "plain.txt", overwrite: true);
        var spelled = await InvokeAsync(tool, "plain.txt", "sub/../plain.txt", overwrite: true);

        // Assert: both are refused as the same file, and the content survived
        foreach (var result in new[] { plain, spelled })
        {
            var text = Assert.IsType<string>(result);
            Assert.StartsWith("Denied (InvalidRequest)", text, StringComparison.Ordinal);
            Assert.Contains("same file", text, StringComparison.Ordinal);
        }

        Assert.Equal(LinkConfinement.GrantedToken, await ReadAsync(scratch, "ws/plain.txt"));
    }

    /// <summary>
    ///     Proves a destination that reaches the source through a folder link in its own path is
    ///     refused as the same file and leaves the source intact, instead of truncating it.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task FileCopyTool_Copy_DestinationThroughAFolderLinkAliasOfTheSource_IsRefusedAndLeavesTheSourceIntact(
        int level)
    {
        // Arrange: a file, and a folder link inside the working directory to the folder holding it
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/d/a.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/alias", "ws/d");
        var tool = CreateTool(level, scratch);

        // Act: copy the file onto itself through the alias with the overwrite permitted
        var result = await InvokeAsync(tool, "d/a.txt", "alias/a.txt", overwrite: true);

        // Assert: refused as the same file with its remedy, nothing disclosed, and the source survived
        AssertSameFileRefusal(result, scratch);
        Assert.Equal(LinkConfinement.GrantedToken, await ReadAsync(scratch, "ws/d/a.txt"));
    }

    /// <summary>
    ///     Proves a destination that is a hard link of the source is refused as the same file and
    ///     leaves the source intact, instead of truncating it.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task FileCopyTool_Copy_DestinationHardLinkedToTheSource_IsRefusedAndLeavesTheSourceIntact()
    {
        // Arrange: a file with a second name, under a policy that allows hard links
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/a.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateHardLink(scratch, "ws/b.txt", "ws/a.txt");
        var tool = CreateTool(3, scratch, allowHardLinks: true);

        // Act: copy one name onto the other with the overwrite permitted
        var result = await InvokeAsync(tool, "a.txt", "b.txt", overwrite: true);

        // Assert: refused as the same file with its remedy, nothing disclosed, and both names kept the content
        AssertSameFileRefusal(result, scratch);
        Assert.Equal(LinkConfinement.GrantedToken, await ReadAsync(scratch, "ws/a.txt"));
        Assert.Equal(LinkConfinement.GrantedToken, await ReadAsync(scratch, "ws/b.txt"));
    }

    /// <summary>
    ///     Asserts a same-file refusal that names how to resolve it and discloses no host path.
    /// </summary>
    /// <param name="result">The result the tool returned.</param>
    /// <param name="scratch">The scratch folder whose paths must not appear.</param>
    private static void AssertSameFileRefusal(object? result, ScratchDirectory scratch)
    {
        var text = Assert.IsType<string>(result);
        Assert.StartsWith("Denied (InvalidRequest)", text, StringComparison.Ordinal);
        Assert.Contains("same file", text, StringComparison.Ordinal);
        Assert.Contains("Name a different destination.", text, StringComparison.Ordinal);
        LinkConfinement.AssertDisclosesNothing(text, scratch);
    }

    /// <summary>
    ///     Builds the tool over a read-write working directory at one security level.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <param name="scratch">The scratch folder holding the layout.</param>
    /// <param name="grantOther">Whether the sibling <c>other</c> is granted read-only as well.</param>
    /// <param name="allowHardLinks">Whether hard-linked files may be read.</param>
    /// <param name="otherDenyPatterns">The deny patterns of the grant over <c>other</c>, or null.</param>
    /// <returns>The constructed tool.</returns>
    private static AIFunction CreateTool(
        int level,
        ScratchDirectory scratch,
        bool grantOther = false,
        bool allowHardLinks = false,
        IEnumerable<string>? otherDenyPatterns = null)
    {
        var workspace = LinkConfinement.Workspace(scratch);
        if (level == 1)
        {
            return FileCopyTool.Create(PathPolicy.Unrestricted(workspace, AccessLevel.ReadWrite));
        }

        var grants = new List<PathRule> { PathRule.ReadWrite(workspace) };
        if (grantOther)
        {
            grants.Add(PathRule.ReadOnly(scratch.PathOf("other"), otherDenyPatterns));
        }

        var security = new PathSecurity
        {
            LinkMode = level == 2 ? LinkMode.Within : LinkMode.Block,
            AllowHardLinks = allowHardLinks
        };

        return FileCopyTool.Create(new PathPolicy(workspace, grants, ToolLimits.Default, security));
    }

    /// <summary>
    ///     Reads a file of the scratch layout with the test's cancellation token.
    /// </summary>
    /// <param name="scratch">The scratch folder.</param>
    /// <param name="relative">The file, relative to the scratch folder.</param>
    /// <returns>The file's text.</returns>
    private static async Task<string> ReadAsync(ScratchDirectory scratch, string relative)
    {
        return await System.IO.File.ReadAllTextAsync(
            scratch.PathOf(relative),
            TestContext.Current.CancellationToken);
    }

    /// <summary>
    ///     Invokes the tool, exactly as a runtime would.
    /// </summary>
    /// <param name="tool">The tool to invoke.</param>
    /// <param name="source">The source argument.</param>
    /// <param name="destination">The destination argument.</param>
    /// <param name="overwrite">The overwrite argument.</param>
    /// <returns>The result the tool returned.</returns>
    private static async Task<object?> InvokeAsync(
        AIFunction tool,
        string source,
        string destination,
        bool overwrite = false)
    {
        return await tool.InvokeAsync(
            new AIFunctionArguments
            {
                ["source"] = source,
                ["destination"] = destination,
                ["overwrite"] = overwrite
            },
            TestContext.Current.CancellationToken);
    }
}
