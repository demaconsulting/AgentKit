using DemaConsulting.AgentKit.Core;
using DemaConsulting.AgentKit.Tests.Shared;
using DemaConsulting.AgentKit.Tools.TextFile;
using DemaConsulting.FileScope;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Tools.Tests.TextFile;

/// <summary>
///     Link-confinement tests for the <see cref="TextFileCopyLinesTool"/> class: the source file is
///     read through the security level, so a link or hard link the level refuses is never copied.
/// </summary>
public class TextFileCopyLinesToolLinkTests
{
    /// <summary>
    ///     Proves a path without a link is copied at every level.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task TextFileCopyLinesTool_Copy_PlainPath_CopiesAtEveryLevel(int level)
    {
        // Arrange: a plain file inside the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken + "\n");
        var tool = CreateTool(level, scratch);

        // Act: copy its first line
        var result = await InvokeAsync(tool, "plain.txt");

        // Assert: the confirmation names the captured line
        var text = Assert.IsType<string>(result);
        Assert.Contains("Copied 1 lines (1-1)", text, StringComparison.Ordinal);
        Assert.Contains("First: " + LinkConfinement.GrantedToken, text, StringComparison.Ordinal);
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
    public async Task TextFileCopyLinesTool_Copy_FolderLinkOutsideTheGrant_IsRefusedAtLevels3And2(int level, string remedy)
    {
        // Arrange: a link inside the working directory to an ungranted sibling holding a file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken + "\n");
        scratch.WriteText("outside/secret.txt", LinkConfinement.OutsideToken + "\n");
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var tool = CreateTool(level, scratch);

        // Act: copy a line of the outside file through the link
        var result = await InvokeAsync(tool, "out-link/secret.txt");

        // Assert: refused with the remedy, disclosing nothing from outside
        LinkConfinement.AssertRefusal(result, remedy, scratch);
    }

    /// <summary>
    ///     Proves a folder link to an outside location is followed at level 1, which trusts the whole
    ///     file system.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileCopyLinesTool_Copy_FolderLinkOutsideTheGrant_IsFollowedAtLevel1()
    {
        // Arrange: a link inside the working directory to a sibling holding a file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("outside/secret.txt", LinkConfinement.OutsideToken + "\n");
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var tool = CreateTool(1, scratch);

        // Act: copy a line through the link
        var result = await InvokeAsync(tool, "out-link/secret.txt");

        // Assert: copied, and confirmed under the path as written
        var text = Assert.IsType<string>(result);
        Assert.Contains("Copied 1 lines (1-1)", text, StringComparison.Ordinal);
        Assert.Contains("out-link/secret.txt is unchanged", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a folder link to another granted location is refused at level 3.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileCopyLinesTool_Copy_FolderLinkToAGrantedLocation_IsRefusedAtLevel3()
    {
        // Arrange: a link inside the working directory to a second granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken + "\n");
        LinkFixture.CreateFolderLink(scratch, "ws/other-link", "other");
        var tool = CreateTool(3, scratch, grantOther: true);

        // Act: copy through the link
        var result = await InvokeAsync(tool, "other-link/shared.txt");

        // Assert: level 3 refuses any link, even to a granted target
        LinkConfinement.AssertRefusal(result, LinkConfinement.Level3LinkRemedy, scratch);
    }

    /// <summary>
    ///     Proves a folder link to another granted location is followed at level 2, confirming the path
    ///     as the model wrote it.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileCopyLinesTool_Copy_FolderLinkToAGrantedLocation_IsFollowedAtLevel2()
    {
        // Arrange: a link inside the working directory to a second granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken + "\n");
        LinkFixture.CreateFolderLink(scratch, "ws/other-link", "other");
        var tool = CreateTool(2, scratch, grantOther: true);

        // Act: copy through the link
        var result = await InvokeAsync(tool, "other-link/shared.txt");

        // Assert: copied, confirmed under the link path as written
        var text = Assert.IsType<string>(result);
        Assert.Contains("Copied 1 lines (1-1)", text, StringComparison.Ordinal);
        Assert.Contains("other-link/shared.txt is unchanged", text, StringComparison.Ordinal);
        LinkConfinement.AssertDisclosesNothing(text, scratch);
    }

    /// <summary>
    ///     Proves a symbolic link to a file is refused at level 3, even when its target is granted.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileCopyLinesTool_Copy_FileSymbolicLink_IsRefusedAtLevel3()
    {
        // Arrange: a file symbolic link to a file inside the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken + "\n");
        LinkFixture.CreateFileLink(scratch, "ws/alias.txt", "ws/plain.txt");
        var tool = CreateTool(3, scratch);

        // Act: copy through the link
        var result = await InvokeAsync(tool, "alias.txt");

        // Assert: refused as a link, naming the remedy
        LinkConfinement.AssertRefusal(result, LinkConfinement.Level3LinkRemedy, scratch);
    }

    /// <summary>
    ///     Proves a hard-linked file is refused by default and copied once the policy allows hard
    ///     links.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileCopyLinesTool_Copy_HardLinkedFile_IsRefusedByDefaultAndCopiedWhenAllowed()
    {
        // Arrange: a file inside the grant that has a second name, under both policies
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/shared.txt", LinkConfinement.GrantedToken + "\n");
        LinkFixture.CreateHardLink(scratch, "ws/hard.txt", "ws/shared.txt");
        var strict = CreateTool(3, scratch);
        var allowing = CreateTool(3, scratch, allowHardLinks: true);

        // Act: copy through each
        var refused = await InvokeAsync(strict, "hard.txt");
        var copied = await InvokeAsync(allowing, "hard.txt");

        // Assert: refused by default with the remedy; copied when allowed
        LinkConfinement.AssertRefusal(refused, LinkConfinement.HardLinkRemedy, scratch);
        Assert.Contains("Copied 1 lines (1-1)", Assert.IsType<string>(copied), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a deny pattern is applied to the real path behind a link: a file whose real name is
    ///     denied is refused through a link that does not carry the name.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileCopyLinesTool_Copy_LinkToADeniedRealName_IsRefusedAtLevel2()
    {
        // Arrange: a link to a granted location whose grant denies *.key, holding a denied and a permitted file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/token.key", LinkConfinement.OutsideToken + "\n");
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken + "\n");
        LinkFixture.CreateFolderLink(scratch, "ws/vault-link", "other");
        var tool = CreateTool(2, scratch, grantOther: true, otherDenyPatterns: ["*.key"]);

        // Act: copy the denied file and the permitted file through the link
        var denied = await InvokeAsync(tool, "vault-link/token.key");
        var allowed = await InvokeAsync(tool, "vault-link/shared.txt");

        // Assert: the denied real name is refused without disclosure; the permitted file is copied
        var deniedText = Assert.IsType<string>(denied);
        Assert.StartsWith("Denied (PathNotPermitted)", deniedText, StringComparison.Ordinal);
        LinkConfinement.AssertDisclosesNothing(deniedText, scratch);
        Assert.Contains("Copied 1 lines (1-1)", Assert.IsType<string>(allowed), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Builds the tool over the policy of one security level.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <param name="scratch">The scratch folder holding the layout.</param>
    /// <param name="grantOther">Whether the sibling <c>other</c> is granted as well.</param>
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
        var policy = LinkConfinement.Policy(level, scratch, grantOther, allowHardLinks, otherDenyPatterns);
        return TextFileCopyLinesTool.Create(policy, new TextFileLineBuffers());
    }

    /// <summary>
    ///     Invokes the tool to copy the first line of a path, exactly as a runtime would.
    /// </summary>
    /// <param name="tool">The tool to invoke.</param>
    /// <param name="path">The path argument.</param>
    /// <returns>The result the tool returned.</returns>
    private static async Task<object?> InvokeAsync(AIFunction tool, string path)
    {
        return await tool.InvokeAsync(
            new AIFunctionArguments { ["path"] = path, ["startLine"] = 1, ["endLine"] = 1 },
            TestContext.Current.CancellationToken);
    }
}
