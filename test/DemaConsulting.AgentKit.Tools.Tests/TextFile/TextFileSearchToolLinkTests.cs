using DemaConsulting.AgentKit.Core;
using DemaConsulting.AgentKit.Tests.Shared;
using DemaConsulting.AgentKit.Tools.TextFile;
using DemaConsulting.FileScope;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Tools.Tests.TextFile;

/// <summary>
///     Link-confinement tests for the <see cref="TextFileSearchTool"/> class: a search never enters a
///     link, silently skips a file the level refuses, and refuses a named path the level refuses.
/// </summary>
public class TextFileSearchToolLinkTests
{
    /// <summary>
    ///     Proves a search over a path without a link finds the match at every level.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task TextFileSearchTool_Search_PlainPath_FindsTheMatchAtEveryLevel(int level)
    {
        // Arrange: a plain file inside the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken);
        var tool = TextFileSearchTool.Create(LinkConfinement.Policy(level, scratch));

        // Act: search the working directory
        var result = await InvokeAsync(tool, LinkConfinement.GrantedToken);

        // Assert: the match is reported under its relative path
        var text = Assert.IsType<string>(result);
        Assert.Contains("plain.txt:1:" + LinkConfinement.GrantedToken, text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a search of a directory never enters a link to an outside location, at any level, and
    ///     discloses neither the outside content nor its name.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task TextFileSearchTool_Search_DirectoryHoldingAnOutsideLink_NeverEntersTheLink(int level)
    {
        // Arrange: a link inside the working directory to an ungranted sibling, and a plain file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken);
        scratch.WriteText("outside/secret.txt", LinkConfinement.OutsideToken);
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var tool = TextFileSearchTool.Create(LinkConfinement.Policy(level, scratch));

        // Act: search the whole working directory for text both files hold
        var result = await InvokeAsync(tool, "TOKEN");

        // Assert: only the plain file matches; nothing of the outside file or the link is named
        var text = Assert.IsType<string>(result);
        Assert.Contains("plain.txt:1:" + LinkConfinement.GrantedToken, text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
        Assert.DoesNotContain("out-link", text, StringComparison.Ordinal);
        LinkConfinement.AssertDisclosesNothing(text, scratch);
    }

    /// <summary>
    ///     Proves naming a link to an outside location as the search path is refused at levels 3 and 2,
    ///     with the remedy named and nothing from outside disclosed.
    /// </summary>
    /// <param name="level">The security level.</param>
    /// <param name="remedy">The remedy text the refusal carries.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(3, LinkConfinement.Level3LinkRemedy)]
    [InlineData(2, LinkConfinement.Level2LinkRemedy)]
    public async Task TextFileSearchTool_Search_PathNamesAnOutsideLink_IsRefusedAtLevels3And2(int level, string remedy)
    {
        // Arrange: a link inside the working directory to an ungranted sibling holding a file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("outside/secret.txt", LinkConfinement.OutsideToken);
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var tool = TextFileSearchTool.Create(LinkConfinement.Policy(level, scratch));

        // Act: search the link as a directory, then the file through it
        var directory = await InvokeAsync(tool, LinkConfinement.OutsideToken, "out-link");
        var file = await InvokeAsync(tool, LinkConfinement.OutsideToken, "out-link/secret.txt");

        // Assert: both are refused with the remedy and disclose nothing
        LinkConfinement.AssertRefusal(directory, remedy, scratch);
        LinkConfinement.AssertRefusal(file, remedy, scratch);
    }

    /// <summary>
    ///     Proves a link to an outside location named as the search path is followed at level 1.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileSearchTool_Search_PathNamesAnOutsideLink_IsFollowedAtLevel1()
    {
        // Arrange: a link inside the working directory to a sibling holding a file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("outside/secret.txt", LinkConfinement.OutsideToken);
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var tool = TextFileSearchTool.Create(LinkConfinement.Policy(1, scratch));

        // Act: search the file through the link
        var result = await InvokeAsync(tool, LinkConfinement.OutsideToken, "out-link/secret.txt");

        // Assert: the match is found under the path as written
        var text = Assert.IsType<string>(result);
        Assert.Contains("out-link/secret.txt:1:" + LinkConfinement.OutsideToken, text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a link to another granted location, named as the search path, is refused at level 3.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileSearchTool_Search_PathNamesALinkToAGrantedLocation_IsRefusedAtLevel3()
    {
        // Arrange: a link inside the working directory to a second granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/other-link", "other");
        var tool = TextFileSearchTool.Create(LinkConfinement.Policy(3, scratch, grantOther: true));

        // Act: search through the link
        var result = await InvokeAsync(tool, LinkConfinement.GrantedToken, "other-link");

        // Assert: level 3 refuses any link, even to a granted target
        LinkConfinement.AssertRefusal(result, LinkConfinement.Level3LinkRemedy, scratch);
    }

    /// <summary>
    ///     Proves a link to another granted location, named as the search path, is followed at level 2
    ///     and its matches are reported under the path as written.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileSearchTool_Search_PathNamesALinkToAGrantedLocation_IsFollowedAtLevel2()
    {
        // Arrange: a link inside the working directory to a second granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/other-link", "other");
        var tool = TextFileSearchTool.Create(LinkConfinement.Policy(2, scratch, grantOther: true));

        // Act: search through the link
        var result = await InvokeAsync(tool, LinkConfinement.GrantedToken, "other-link");

        // Assert: found, reported under the link path as written
        var text = Assert.IsType<string>(result);
        Assert.Contains("other-link/shared.txt:1:" + LinkConfinement.GrantedToken, text, StringComparison.Ordinal);
        LinkConfinement.AssertDisclosesNothing(text, scratch);
    }

    /// <summary>
    ///     Proves a file symbolic link is refused when named at level 3 and silently skipped when the
    ///     directory is searched.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileSearchTool_Search_FileSymbolicLink_IsRefusedWhenNamedAndSkippedWhenEnumeratedAtLevel3()
    {
        // Arrange: a file symbolic link to a file inside the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/plain.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFileLink(scratch, "ws/alias.txt", "ws/plain.txt");
        var tool = TextFileSearchTool.Create(LinkConfinement.Policy(3, scratch));

        // Act: name the link, then search the directory
        var named = await InvokeAsync(tool, LinkConfinement.GrantedToken, "alias.txt");
        var enumerated = await InvokeAsync(tool, LinkConfinement.GrantedToken);

        // Assert: refused when named; the directory search finds only the real file
        LinkConfinement.AssertRefusal(named, LinkConfinement.Level3LinkRemedy, scratch);
        var text = Assert.IsType<string>(enumerated);
        Assert.Contains("plain.txt:1:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("alias.txt", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a hard-linked file is silently skipped by a directory search and refused when named,
    ///     by default.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileSearchTool_Search_HardLinkedFile_IsSkippedWhenEnumeratedAndRefusedWhenNamedByDefault()
    {
        // Arrange: a file inside the grant that has a second name
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateHardLink(scratch, "ws/hard.txt", "ws/shared.txt");
        var tool = TextFileSearchTool.Create(LinkConfinement.Policy(3, scratch));

        // Act: search the directory, then name one of the names
        var enumerated = await InvokeAsync(tool, LinkConfinement.GrantedToken);
        var named = await InvokeAsync(tool, LinkConfinement.GrantedToken, "hard.txt");

        // Assert: silently skipped when enumerated, refused when named
        Assert.Equal("No matches.", Assert.IsType<string>(enumerated));
        LinkConfinement.AssertRefusal(named, LinkConfinement.HardLinkRemedy, scratch);
    }

    /// <summary>
    ///     Proves a hard-linked file is searched once the policy allows hard links.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileSearchTool_Search_HardLinkedFile_IsSearchedWhenHardLinksAreAllowed()
    {
        // Arrange: a file with a second name, under a policy that allows hard links
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("ws/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateHardLink(scratch, "ws/hard.txt", "ws/shared.txt");
        var tool = TextFileSearchTool.Create(LinkConfinement.Policy(3, scratch, allowHardLinks: true));

        // Act: search the directory
        var result = await InvokeAsync(tool, LinkConfinement.GrantedToken);

        // Assert: both names are searched
        var text = Assert.IsType<string>(result);
        Assert.Contains("shared.txt:1:", text, StringComparison.Ordinal);
        Assert.Contains("hard.txt:1:", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a deny pattern is applied to the real path behind a link: searching a link to a
    ///     granted location never surfaces a file whose real name is denied.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task TextFileSearchTool_Search_LinkToADeniedRealName_IsNotSearchedAtLevel2()
    {
        // Arrange: a link to a granted location whose grant denies *.key, holding a denied and a permitted file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("other/token.key", LinkConfinement.OutsideToken);
        scratch.WriteText("other/shared.txt", LinkConfinement.GrantedToken);
        LinkFixture.CreateFolderLink(scratch, "ws/vault-link", "other");
        var tool = TextFileSearchTool.Create(
            LinkConfinement.Policy(2, scratch, grantOther: true, otherDenyPatterns: ["*.key"]));

        // Act: search the link directory, then name the denied file through it
        var enumerated = await InvokeAsync(tool, "TOKEN", "vault-link");
        var named = await InvokeAsync(tool, "TOKEN", "vault-link/token.key");

        // Assert: only the permitted file is found; the denied one is neither named nor searched
        var text = Assert.IsType<string>(enumerated);
        Assert.Contains("vault-link/shared.txt:1:" + LinkConfinement.GrantedToken, text, StringComparison.Ordinal);
        Assert.DoesNotContain("token.key", text, StringComparison.Ordinal);
        LinkConfinement.AssertDisclosesNothing(text, scratch);
        var namedText = Assert.IsType<string>(named);
        Assert.StartsWith("Denied (PathNotPermitted)", namedText, StringComparison.Ordinal);
        LinkConfinement.AssertDisclosesNothing(namedText, scratch);
    }

    /// <summary>
    ///     Invokes the tool with a pattern and an optional path, exactly as a runtime would.
    /// </summary>
    /// <param name="tool">The tool to invoke.</param>
    /// <param name="pattern">The text to search for.</param>
    /// <param name="path">The directory or file to search, or null for the working directory.</param>
    /// <returns>The result the tool returned.</returns>
    private static async Task<object?> InvokeAsync(AIFunction tool, string pattern, string? path = null)
    {
        var arguments = new AIFunctionArguments { ["pattern"] = pattern };
        if (path is not null)
        {
            arguments["path"] = path;
        }

        return await tool.InvokeAsync(arguments, TestContext.Current.CancellationToken);
    }
}
