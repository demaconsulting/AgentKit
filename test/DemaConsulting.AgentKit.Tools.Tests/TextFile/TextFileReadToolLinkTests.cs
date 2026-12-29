using DemaConsulting.AgentKit.Core;
using DemaConsulting.AgentKit.Tests.Shared;
using DemaConsulting.AgentKit.Tools.TextFile;
using DemaConsulting.FileScope;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Tools.Tests.TextFile;

/// <summary>
///     Link-confinement tests for the <see cref="TextFileReadTool"/> class: what each security level
///     does with a link, a hard link and a deny pattern on the real path of a file.
/// </summary>
public class TextFileReadToolLinkTests
{
    /// <summary>
    ///     Proves a path without a link reads at every level.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task TextFileReadTool_Read_PlainPath_ReadsAtEveryLevel(int level)
    {
        // Arrange: a plain file inside the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken);
        var tool = TextFileReadTool.Create(LinkConfinement.Policy(level, scratch));

        // Act: read it by its relative name
        var result = await InvokeAsync(tool, "plain.txt");

        // Assert: the content is returned
        var text = Assert.IsType<string>(result);
        Assert.StartsWith("plain.txt lines 1-1 of 1", text, StringComparison.Ordinal);
        Assert.Contains(LinkConfinement.GrantedToken, text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a folder link from the grant to a location outside it is refused at levels 3 and 2,
    ///     with the remedy named and nothing from outside disclosed.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <param name="remedy">The remedy text the refusal carries.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(3, LinkConfinement.Level3LinkRemedy)]
    [InlineData(2, LinkConfinement.Level2LinkRemedy)]
    public async Task TextFileReadTool_Read_FolderLinkOutsideTheGrant_IsRefusedAtLevels3And2(int level, string remedy)
    {
        // Arrange: a link inside the working directory to an ungranted sibling holding a file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken);
        scratch.WriteText("outside/secret.txt", LinkConfinement.OutsideToken);
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var tool = TextFileReadTool.Create(LinkConfinement.Policy(level, scratch));

        // Act: read the outside file through the link
        var result = await InvokeAsync(tool, "out-link/secret.txt");

        // Assert: refused naming the link and the remedy, disclosing nothing from outside
        LinkConfinement.AssertRefusal(result, remedy, scratch);
        Assert.Contains("out-link", Assert.IsType<string>(result), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a folder link to an outside location is followed at level 1, which trusts the whole
    ///     file system.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileReadTool_Read_FolderLinkOutsideTheGrant_IsFollowedAtLevel1()
    {
        // Arrange: a link inside the working directory to a sibling holding a file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("outside/secret.txt", LinkConfinement.OutsideToken);
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var tool = TextFileReadTool.Create(LinkConfinement.Policy(1, scratch));

        // Act: read the file through the link
        var result = await InvokeAsync(tool, "out-link/secret.txt");

        // Assert: the content is returned under the path as written
        var text = Assert.IsType<string>(result);
        Assert.StartsWith("out-link/secret.txt lines 1-1 of 1", text, StringComparison.Ordinal);
        Assert.Contains(LinkConfinement.OutsideToken, text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a folder link to another granted location is refused at level 3.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileReadTool_Read_FolderLinkToAGrantedLocation_IsRefusedAtLevel3()
    {
        // Arrange: a link inside the working directory to a second granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/other-link", "other");
        var tool = TextFileReadTool.Create(LinkConfinement.Policy(3, scratch, grantOther: true));

        // Act: read through the link
        var result = await InvokeAsync(tool, "other-link/shared.txt");

        // Assert: level 3 refuses any link, even to a granted target
        LinkConfinement.AssertRefusal(result, LinkConfinement.Level3LinkRemedy, scratch);
        Assert.DoesNotContain(LinkConfinement.GrantedToken, Assert.IsType<string>(result), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a folder link to another granted location is followed at level 2, reporting the path
    ///     as the model wrote it.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileReadTool_Read_FolderLinkToAGrantedLocation_IsFollowedAtLevel2()
    {
        // Arrange: a link inside the working directory to a second granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/other-link", "other");
        var tool = TextFileReadTool.Create(LinkConfinement.Policy(2, scratch, grantOther: true));

        // Act: read through the link
        var result = await InvokeAsync(tool, "other-link/shared.txt");

        // Assert: readable, and reported under the link path as written
        var text = Assert.IsType<string>(result);
        Assert.StartsWith("other-link/shared.txt lines 1-1 of 1", text, StringComparison.Ordinal);
        Assert.Contains(LinkConfinement.GrantedToken, text, StringComparison.Ordinal);
        LinkConfinement.AssertDisclosesNothing(text, scratch);
    }

    /// <summary>
    ///     Proves a symbolic link to a file is refused at level 3, even when its target is granted.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileReadTool_Read_FileSymbolicLink_IsRefusedAtLevel3()
    {
        // Arrange: a file symbolic link to a file inside the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFileLink(scratch, "ws/alias.txt", "ws/plain.txt");
        var tool = TextFileReadTool.Create(LinkConfinement.Policy(3, scratch));

        // Act: read through the link
        var result = await InvokeAsync(tool, "alias.txt");

        // Assert: refused as a link, naming the remedy
        LinkConfinement.AssertRefusal(result, LinkConfinement.Level3LinkRemedy, scratch);
    }

    /// <summary>
    ///     Proves a file with a second hard link is refused at levels 2 and 3 by default.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task TextFileReadTool_Read_HardLinkedFile_IsRefusedByDefaultAtLevels2And3(int level)
    {
        // Arrange: a file inside the grant that has a second name
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateHardLink(scratch, "ws/hard.txt", "ws/shared.txt");
        var tool = TextFileReadTool.Create(LinkConfinement.Policy(level, scratch));

        // Act: read it by one of its names
        var result = await InvokeAsync(tool, "hard.txt");

        // Assert: refused with the hard-link remedy
        LinkConfinement.AssertRefusal(result, LinkConfinement.HardLinkRemedy, scratch);
        Assert.Contains("AllowHardLinks", Assert.IsType<string>(result), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a hard-linked file is read once the policy allows hard links.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileReadTool_Read_HardLinkedFile_IsReadWhenHardLinksAreAllowed()
    {
        // Arrange: a file with a second name, under a policy that allows hard links
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateHardLink(scratch, "ws/hard.txt", "ws/shared.txt");
        var tool = TextFileReadTool.Create(LinkConfinement.Policy(3, scratch, allowHardLinks: true));

        // Act: read it by the second name
        var result = await InvokeAsync(tool, "hard.txt");

        // Assert: the content is returned
        Assert.Contains(LinkConfinement.GrantedToken, Assert.IsType<string>(result), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a deny pattern is applied to the real path behind a link: a file whose real name is
    ///     denied is refused through a link that does not carry the name, while a sibling is read.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileReadTool_Read_LinkToADeniedRealName_IsRefusedAtLevel2()
    {
        // Arrange: a link to a granted location whose grant denies *.key, holding a denied and a permitted file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/token.key", LinkConfinement.OutsideToken);
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/vault-link", "other");
        var tool = TextFileReadTool.Create(
            LinkConfinement.Policy(2, scratch, grantOther: true, otherDenyPatterns: ["*.key"]));

        // Act: read the denied file and the permitted file through the link
        var denied = await InvokeAsync(tool, "vault-link/token.key");
        var allowed = await InvokeAsync(tool, "vault-link/shared.txt");

        // Assert: the denied real name is refused without disclosure; the permitted file is read
        var deniedText = Assert.IsType<string>(denied);
        Assert.StartsWith("Denied (PathNotPermitted)", deniedText, StringComparison.Ordinal);
        LinkConfinement.AssertDisclosesNothing(deniedText, scratch);
        Assert.Contains(LinkConfinement.GrantedToken, Assert.IsType<string>(allowed), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Invokes the tool with a path, exactly as a runtime would.
    /// </summary>
    /// <param name="tool">The tool to invoke.</param>
    /// <param name="path">The path argument.</param>
    /// <returns>The result the tool returned.</returns>
    private static async Task<object?> InvokeAsync(AIFunction tool, string path)
    {
        return await tool.InvokeAsync(
            new AIFunctionArguments { ["path"] = path },
            TestContext.Current.CancellationToken);
    }
}
