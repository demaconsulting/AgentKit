using DemaConsulting.AgentKit.Core;
using DemaConsulting.AgentKit.Tests.Shared;
using DemaConsulting.AgentKit.Tools.File;
using DemaConsulting.AgentKit.Tools.Tests.TextFile;
using DemaConsulting.FileScope;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Tools.Tests.File;

/// <summary>
///     Link-confinement tests for the <see cref="FileListTool"/> class: a listing never enters a link,
///     lists a link entry that resolves to a file only where the level follows it, lists a hard-linked
///     file (the read refuses it), and never names a file outside every grant.
/// </summary>
/// <remarks>
///     A successful listing is headed by the absolute path of its location by design, so these tests
///     assert what the names beneath the header disclose, and use the shared refusal assertions, which
///     also forbid a host path, only for a denial.
/// </remarks>
public class FileListToolLinkTests
{
    /// <summary>
    ///     Proves a path without a link is listed at every level.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task FileListTool_List_PlainPath_ListsAtEveryLevel(int level)
    {
        // Arrange: a plain file inside the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken);
        var tool = FileListTool.Create(LinkConfinement.Policy(level, scratch));

        // Act: list the working directory
        var result = await InvokeAsync(tool, ".");

        // Assert: the file is listed
        var text = Assert.IsType<string>(result);
        Assert.Contains("plain.txt", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a listing never enters a link to an outside location, at any level, whether it names
    ///     the working directory or discovers every location, and never names the outside file.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task FileListTool_List_DirectoryHoldingAnOutsideLink_NeverEntersTheLink(int level)
    {
        // Arrange: a link inside the working directory to an ungranted sibling, and a plain file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken);
        scratch.WriteText("outside/secret.txt", LinkConfinement.OutsideToken);
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var tool = FileListTool.Create(LinkConfinement.Policy(level, scratch));

        // Act: list the working directory by name and by discovery
        var named = await InvokeAsync(tool, ".");
        var discovered = await InvokeAsync(tool, null);

        // Assert: only the plain file is named; the outside file and the link never appear
        foreach (var result in new[] { named, discovered })
        {
            var text = Assert.IsType<string>(result);
            Assert.Contains("plain.txt", text, StringComparison.Ordinal);
            Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
            Assert.DoesNotContain("out-link", text, StringComparison.Ordinal);
            Assert.DoesNotContain(scratch.PathOf("outside"), text, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    ///     Proves naming a link to an outside location as the directory is refused at levels 3 and 2
    ///     with the remedy, and discloses nothing from outside.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    public async Task FileListTool_List_DirectoryNamesAnOutsideLink_IsRefusedAtLevels3And2(int level)
    {
        // Arrange: a link inside the working directory to an ungranted sibling holding a file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("outside/secret.txt", LinkConfinement.OutsideToken);
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var tool = FileListTool.Create(LinkConfinement.Policy(level, scratch));

        // Act: list the link as a directory
        var result = await InvokeAsync(tool, "out-link");

        // Assert: the refusal states how to resolve it and nothing from outside is named
        LinkConfinement.AssertRefusal(
            result,
            level == 3 ? LinkConfinement.Level3LinkRemedy : LinkConfinement.Level2LinkRemedy,
            scratch);
    }

    /// <summary>
    ///     Proves a link to an outside location named as the directory is followed at level 1.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task FileListTool_List_DirectoryNamesAnOutsideLink_IsFollowedAtLevel1()
    {
        // Arrange: a link inside the working directory to a sibling holding a file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("outside/secret.txt", LinkConfinement.OutsideToken);
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var tool = FileListTool.Create(LinkConfinement.Policy(1, scratch));

        // Act: list the link as a directory
        var result = await InvokeAsync(tool, "out-link");

        // Assert: the file beneath the link is listed
        var text = Assert.IsType<string>(result);
        Assert.Contains("secret.txt", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a link to another granted location named as the directory is refused at level 3
    ///     with the remedy, because level 3 follows no link.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task FileListTool_List_DirectoryNamesALinkToAGrantedLocation_IsRefusedAtLevel3()
    {
        // Arrange: a link inside the working directory to a second granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/other-link", "other");
        var tool = FileListTool.Create(LinkConfinement.Policy(3, scratch, grantOther: true));

        // Act: list through the link
        var result = await InvokeAsync(tool, "other-link");

        // Assert: the refusal states how to resolve it
        LinkConfinement.AssertRefusal(result, LinkConfinement.Level3LinkRemedy, scratch);
    }

    /// <summary>
    ///     Proves a link to another granted location named as the directory is followed at level 2.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task FileListTool_List_DirectoryNamesALinkToAGrantedLocation_IsFollowedAtLevel2()
    {
        // Arrange: a link inside the working directory to a second granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/other-link", "other");
        var tool = FileListTool.Create(LinkConfinement.Policy(2, scratch, grantOther: true));

        // Act: list through the link
        var result = await InvokeAsync(tool, "other-link");

        // Assert: the file beneath the link is listed
        var text = Assert.IsType<string>(result);
        Assert.Contains("shared.txt", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a file symbolic link is listed only where the level follows it: not at level 3, and
    ///     at levels 2 and 1 because its target is granted.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <param name="listed">Whether the link entry is listed at that level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(3, false)]
    [InlineData(2, true)]
    [InlineData(1, true)]
    public async Task FileListTool_List_FileSymbolicLinkToAGrantedFile_IsListedOnlyWhereTheLevelFollowsIt(
        int level,
        bool listed)
    {
        // Arrange: a file symbolic link to a file inside the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFileLink(scratch, "ws/alias.txt", "ws/plain.txt");
        var tool = FileListTool.Create(LinkConfinement.Policy(level, scratch));

        // Act: list the working directory
        var result = await InvokeAsync(tool, ".");

        // Assert: the real file is always listed; the link entry only where it is followed
        var text = Assert.IsType<string>(result);
        Assert.Contains("plain.txt", text, StringComparison.Ordinal);
        Assert.Equal(listed, text.Contains("alias.txt", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Proves a hard-linked file is listed whether or not hard links are allowed, because the
    ///     refusal belongs to the read.
    /// </summary>
    /// <param name="allowHardLinks">Whether the policy allows hard links.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FileListTool_List_HardLinkedFile_IsListedWhetherOrNotHardLinksAreAllowed(bool allowHardLinks)
    {
        // Arrange: a file inside the grant that has a second name
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateHardLink(scratch, "ws/hard.txt", "ws/shared.txt");
        var tool = FileListTool.Create(LinkConfinement.Policy(3, scratch, allowHardLinks: allowHardLinks));

        // Act: list the working directory
        var result = await InvokeAsync(tool, ".");

        // Assert: both names are listed
        var text = Assert.IsType<string>(result);
        Assert.Contains("shared.txt", text, StringComparison.Ordinal);
        Assert.Contains("hard.txt", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a deny pattern is applied to the real path behind a link: listing a link to a granted
    ///     location never names a file whose real name is denied.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task FileListTool_List_LinkToADeniedRealName_IsNotListedAtLevel2()
    {
        // Arrange: a link to a granted location whose grant denies *.key, holding a denied and a permitted file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/token.key", LinkConfinement.OutsideToken);
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/vault-link", "other");
        var tool = FileListTool.Create(
            LinkConfinement.Policy(2, scratch, grantOther: true, otherDenyPatterns: ["*.key"]));

        // Act: list the link directory
        var result = await InvokeAsync(tool, "vault-link");

        // Assert: the permitted file is listed; the denied real name is not
        var text = Assert.IsType<string>(result);
        Assert.Contains("shared.txt", text, StringComparison.Ordinal);
        Assert.DoesNotContain("token.key", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a file symbolic link whose target has a denied real name is not listed at level 2,
    ///     even though its own name is not denied.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task FileListTool_List_FileSymbolicLinkToADeniedRealName_IsNotListedAtLevel2()
    {
        // Arrange: a file symbolic link, with an innocent name, to a denied file in a granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken);
        scratch.WriteText("other/token.key", LinkConfinement.OutsideToken);
        LinkFixture.CreateFileLink(scratch, "ws/alias.txt", "other/token.key");
        var tool = FileListTool.Create(
            LinkConfinement.Policy(2, scratch, grantOther: true, otherDenyPatterns: ["*.key"]));

        // Act: list the working directory
        var result = await InvokeAsync(tool, ".");

        // Assert: the real file is listed; the link to the denied file is not
        var text = Assert.IsType<string>(result);
        Assert.Contains("plain.txt", text, StringComparison.Ordinal);
        Assert.DoesNotContain("alias.txt", text, StringComparison.Ordinal);
        Assert.DoesNotContain("token.key", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Invokes the tool with an optional directory, exactly as a runtime would.
    /// </summary>
    /// <param name="tool">The tool to invoke.</param>
    /// <param name="directory">The directory to list, or null to discover every location.</param>
    /// <returns>The result the tool returned.</returns>
    private static async Task<object?> InvokeAsync(AIFunction tool, string? directory)
    {
        var arguments = new AIFunctionArguments();
        if (directory is not null)
        {
            arguments["directory"] = directory;
        }

        return await tool.InvokeAsync(arguments, TestContext.Current.CancellationToken);
    }
}
