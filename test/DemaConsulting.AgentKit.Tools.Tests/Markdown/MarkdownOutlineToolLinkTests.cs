using System.Text.Json;
using DemaConsulting.AgentKit.Core;
using DemaConsulting.AgentKit.Tests.Shared;
using DemaConsulting.AgentKit.Tools.Markdown;
using DemaConsulting.AgentKit.Tools.Tests.TextFile;
using DemaConsulting.FileScope;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Tools.Tests.Markdown;

/// <summary>
///     Link-confinement tests for the <see cref="MarkdownOutlineTool"/> class: the file is read through
///     the security level, so a link or hard link the level refuses is never outlined.
/// </summary>
public class MarkdownOutlineToolLinkTests
{
    /// <summary>
    ///     Proves a path without a link is outlined at every level.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task MarkdownOutlineTool_Outline_PlainPath_OutlinesAtEveryLevel(int level)
    {
        // Arrange: a plain Markdown file inside the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        WriteHeading(scratch, "ws/plain.md", LinkConfinement.GrantedToken);
        var tool = MarkdownOutlineTool.Create(LinkConfinement.Policy(level, scratch));

        // Act: outline it by its relative name
        var result = await InvokeAsync(tool, "plain.md");

        // Assert: the heading is reported under the path as written
        AssertOutlined(result, "plain.md", LinkConfinement.GrantedToken);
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
    public async Task MarkdownOutlineTool_Outline_FolderLinkOutsideTheGrant_IsRefusedAtLevels3And2(int level, string remedy)
    {
        // Arrange: a link inside the working directory to an ungranted sibling holding a file
        using var scratch = ScratchDirectory.Create("agentkit-");
        WriteHeading(scratch, "ws/plain.md", LinkConfinement.GrantedToken);
        WriteHeading(scratch, "outside/secret.md", LinkConfinement.OutsideToken);
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var tool = MarkdownOutlineTool.Create(LinkConfinement.Policy(level, scratch));

        // Act: outline the outside file through the link
        var result = await InvokeAsync(tool, "out-link/secret.md");

        // Assert: refused with the remedy, disclosing nothing from outside
        LinkConfinement.AssertRefusal(result, remedy, scratch);
    }

    /// <summary>
    ///     Proves a folder link to an outside location is followed at level 1, which trusts the whole
    ///     file system.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task MarkdownOutlineTool_Outline_FolderLinkOutsideTheGrant_IsFollowedAtLevel1()
    {
        // Arrange: a link inside the working directory to a sibling holding a file
        using var scratch = ScratchDirectory.Create("agentkit-");
        WriteHeading(scratch, "outside/secret.md", LinkConfinement.OutsideToken);
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var tool = MarkdownOutlineTool.Create(LinkConfinement.Policy(1, scratch));

        // Act: outline the file through the link
        var result = await InvokeAsync(tool, "out-link/secret.md");

        // Assert: outlined under the path as written
        AssertOutlined(result, "out-link/secret.md", LinkConfinement.OutsideToken);
    }

    /// <summary>
    ///     Proves a folder link to another granted location is refused at level 3.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task MarkdownOutlineTool_Outline_FolderLinkToAGrantedLocation_IsRefusedAtLevel3()
    {
        // Arrange: a link inside the working directory to a second granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        WriteHeading(scratch, "other/shared.md", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/other-link", "other");
        var tool = MarkdownOutlineTool.Create(LinkConfinement.Policy(3, scratch, grantOther: true));

        // Act: outline through the link
        var result = await InvokeAsync(tool, "other-link/shared.md");

        // Assert: level 3 refuses any link, even to a granted target
        LinkConfinement.AssertRefusal(result, LinkConfinement.Level3LinkRemedy, scratch);
    }

    /// <summary>
    ///     Proves a folder link to another granted location is followed at level 2, reporting the path
    ///     as the model wrote it.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task MarkdownOutlineTool_Outline_FolderLinkToAGrantedLocation_IsFollowedAtLevel2()
    {
        // Arrange: a link inside the working directory to a second granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        WriteHeading(scratch, "other/shared.md", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/other-link", "other");
        var tool = MarkdownOutlineTool.Create(LinkConfinement.Policy(2, scratch, grantOther: true));

        // Act: outline through the link
        var result = await InvokeAsync(tool, "other-link/shared.md");

        // Assert: outlined under the link path as written
        AssertOutlined(result, "other-link/shared.md", LinkConfinement.GrantedToken);
        LinkConfinement.AssertDisclosesNothing(Assert.IsType<JsonElement>(result).GetRawText(), scratch);
    }

    /// <summary>
    ///     Proves a symbolic link to a file is refused at level 3, even when its target is granted.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task MarkdownOutlineTool_Outline_FileSymbolicLink_IsRefusedAtLevel3()
    {
        // Arrange: a file symbolic link to a file inside the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        WriteHeading(scratch, "ws/plain.md", LinkConfinement.GrantedToken);
        LinkFixture.CreateFileLink(scratch, "ws/alias.md", "ws/plain.md");
        var tool = MarkdownOutlineTool.Create(LinkConfinement.Policy(3, scratch));

        // Act: outline through the link
        var result = await InvokeAsync(tool, "alias.md");

        // Assert: refused as a link, naming the remedy
        LinkConfinement.AssertRefusal(result, LinkConfinement.Level3LinkRemedy, scratch);
    }

    /// <summary>
    ///     Proves a hard-linked file is refused by default and outlined once the policy allows hard
    ///     links.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task MarkdownOutlineTool_Outline_HardLinkedFile_IsRefusedByDefaultAndOutlinedWhenAllowed()
    {
        // Arrange: a file inside the grant that has a second name, under both policies
        using var scratch = ScratchDirectory.Create("agentkit-");
        WriteHeading(scratch, "ws/shared.md", LinkConfinement.GrantedToken);
        LinkFixture.CreateHardLink(scratch, "ws/hard.md", "ws/shared.md");
        var strict = MarkdownOutlineTool.Create(LinkConfinement.Policy(3, scratch));
        var allowing = MarkdownOutlineTool.Create(LinkConfinement.Policy(3, scratch, allowHardLinks: true));

        // Act: outline through each
        var refused = await InvokeAsync(strict, "hard.md");
        var outlined = await InvokeAsync(allowing, "hard.md");

        // Assert: refused by default with the remedy; outlined when allowed
        LinkConfinement.AssertRefusal(refused, LinkConfinement.HardLinkRemedy, scratch);
        AssertOutlined(outlined, "hard.md", LinkConfinement.GrantedToken);
    }

    /// <summary>
    ///     Proves a deny pattern is applied to the real path behind a link: a file whose real name is
    ///     denied is refused through a link that does not carry the name.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task MarkdownOutlineTool_Outline_LinkToADeniedRealName_IsRefusedAtLevel2()
    {
        // Arrange: a link to a granted location whose grant denies *.key, holding a denied and a permitted file
        using var scratch = ScratchDirectory.Create("agentkit-");
        WriteHeading(scratch, "other/token.key", LinkConfinement.OutsideToken);
        WriteHeading(scratch, "other/shared.md", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/vault-link", "other");
        var tool = MarkdownOutlineTool.Create(
            LinkConfinement.Policy(2, scratch, grantOther: true, otherDenyPatterns: ["*.key"]));

        // Act: outline the denied file and the permitted file through the link
        var denied = await InvokeAsync(tool, "vault-link/token.key");
        var allowed = await InvokeAsync(tool, "vault-link/shared.md");

        // Assert: the denied real name is refused without disclosure; the permitted file is outlined
        var deniedText = Assert.IsType<string>(denied);
        Assert.StartsWith("Denied (PathNotPermitted)", deniedText, StringComparison.Ordinal);
        LinkConfinement.AssertDisclosesNothing(deniedText, scratch);
        AssertOutlined(allowed, "vault-link/shared.md", LinkConfinement.GrantedToken);
    }

    /// <summary>
    ///     Writes a Markdown file holding one top-level heading.
    /// </summary>
    /// <param name="scratch">The scratch folder.</param>
    /// <param name="relative">The file to write, relative to the scratch folder.</param>
    /// <param name="heading">The heading text.</param>
    private static void WriteHeading(ScratchDirectory scratch, string relative, string heading)
    {
        scratch.WriteText(relative, "# " + heading + "\n");
    }

    /// <summary>
    ///     Asserts a result is an outline of one file with a single heading.
    /// </summary>
    /// <param name="result">The result the tool returned.</param>
    /// <param name="path">The path the outline must report, as the model wrote it.</param>
    /// <param name="heading">The heading text the outline must hold.</param>
    private static void AssertOutlined(object? result, string path, string heading)
    {
        var element = Assert.IsType<JsonElement>(result);
        Assert.Equal(path, element.GetProperty("path").GetString());
        Assert.Equal(heading, element.GetProperty("sections")[0].GetProperty("title").GetString());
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
