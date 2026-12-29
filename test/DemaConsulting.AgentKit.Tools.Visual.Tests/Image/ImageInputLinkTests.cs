using DemaConsulting.AgentKit.Core;
using DemaConsulting.AgentKit.Tests.Shared;
using DemaConsulting.AgentKit.Tools.Visual.Image;
using DemaConsulting.AgentKit.Tools.Visual.Rendering;
using DemaConsulting.FileScope;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Tools.Visual.Tests.Image;

/// <summary>
///     Link-confinement tests for the input file of <see cref="ImageReadTool"/>,
///     <see cref="ImageViewTool"/>, <see cref="ImageCropTool"/> and <see cref="ImageAutoCropTool"/>:
///     what each security level does with a link, a hard link and a deny pattern on the file the tool
///     opens.
/// </summary>
/// <remarks>
///     The four tools open their input through the same confined read, so each scenario runs against
///     every tool: the scenarios, not the tools, are the thing being varied. The output side of the
///     two region tools is not covered here.
/// </remarks>
public class ImageInputLinkTests
{
    /// <summary>
    ///     The tools whose input file is confined, by published name.
    /// </summary>
    private static readonly string[] ToolNames = ["image_read", "image_view", "image_crop", "image_auto_crop"];

    /// <summary>
    ///     Gets every tool.
    /// </summary>
    /// <returns>One row per tool.</returns>
    public static TheoryData<string> Tools()
    {
        var data = new TheoryData<string>();
        foreach (var tool in ToolNames)
        {
            data.Add(tool);
        }

        return data;
    }

    /// <summary>
    ///     Gets every tool at every security level.
    /// </summary>
    /// <returns>One row per tool and level.</returns>
    public static TheoryData<string, int> ToolsAtEveryLevel()
    {
        var data = new TheoryData<string, int>();
        foreach (var tool in ToolNames)
        {
            foreach (var level in new[] { 3, 2, 1 })
            {
                data.Add(tool, level);
            }
        }

        return data;
    }

    /// <summary>
    ///     Gets every tool at the two levels that confine links.
    /// </summary>
    /// <returns>One row per tool and level.</returns>
    public static TheoryData<string, int> ToolsAtLevels3And2()
    {
        var data = new TheoryData<string, int>();
        foreach (var tool in ToolNames)
        {
            data.Add(tool, 3);
            data.Add(tool, 2);
        }

        return data;
    }

    /// <summary>
    ///     Proves a path without a link is read at every level.
    /// </summary>
    /// <param name="tool">The tool under test.</param>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(ToolsAtEveryLevel))]
    public async Task ImageInput_Open_PlainPath_IsReadAtEveryLevel(string tool, int level)
    {
        // Arrange: a plain picture inside the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("ws/pic.png", VisualLinkConfinement.Picture());
        var policy = VisualLinkConfinement.Policy(level, scratch);

        // Act: use it by its relative name
        var result = await InvokeAsync(tool, policy, "pic.png");

        // Assert: the picture is returned
        Assert.IsType<List<AIContent>>(result);
    }

    /// <summary>
    ///     Proves a folder link from the grant to a location outside it is refused at levels 3 and 2,
    ///     with the remedy named and no host path disclosed.
    /// </summary>
    /// <param name="tool">The tool under test.</param>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(ToolsAtLevels3And2))]
    public async Task ImageInput_Open_FolderLinkOutsideTheGrant_IsRefusedAtLevels3And2(string tool, int level)
    {
        // Arrange: a link inside the working directory to an ungranted sibling holding a picture
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("outside/secret.png", VisualLinkConfinement.Picture());
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var policy = VisualLinkConfinement.Policy(level, scratch);

        // Act: use the outside picture through the link
        var result = await InvokeAsync(tool, policy, "out-link/secret.png");

        // Assert: refused naming the link and the remedy
        var remedy = level == 3 ? VisualLinkConfinement.Level3LinkRemedy : VisualLinkConfinement.Level2LinkRemedy;
        VisualLinkConfinement.AssertRefusal(result, remedy, scratch);
        Assert.Contains("out-link", Assert.IsType<string>(result), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a folder link to an outside location is followed at level 1, which trusts the whole
    ///     file system.
    /// </summary>
    /// <param name="tool">The tool under test.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(Tools))]
    public async Task ImageInput_Open_FolderLinkOutsideTheGrant_IsFollowedAtLevel1(string tool)
    {
        // Arrange: a link inside the working directory to a sibling holding a picture
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("outside/secret.png", VisualLinkConfinement.Picture());
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var policy = VisualLinkConfinement.Policy(1, scratch);

        // Act: use the picture through the link
        var result = await InvokeAsync(tool, policy, "out-link/secret.png");

        // Assert: the picture is returned
        Assert.IsType<List<AIContent>>(result);
    }

    /// <summary>
    ///     Proves a folder link to another granted location is refused at level 3 and followed at
    ///     level 2.
    /// </summary>
    /// <param name="tool">The tool under test.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(Tools))]
    public async Task ImageInput_Open_FolderLinkToAGrantedLocation_IsRefusedAtLevel3AndFollowedAtLevel2(string tool)
    {
        // Arrange: a link inside the working directory to a second granted location
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("other/shared.png", VisualLinkConfinement.Picture());
        LinkFixture.CreateFolderLink(scratch, "ws/other-link", "other");

        // Act: use the picture through the link under each level
        var level3 = await InvokeAsync(tool, VisualLinkConfinement.Policy(3, scratch, grantOther: true), "other-link/shared.png");
        var level2 = await InvokeAsync(tool, VisualLinkConfinement.Policy(2, scratch, grantOther: true), "other-link/shared.png");

        // Assert: level 3 refuses any link, level 2 follows it to the granted target
        VisualLinkConfinement.AssertRefusal(level3, VisualLinkConfinement.Level3LinkRemedy, scratch);
        Assert.IsType<List<AIContent>>(level2);
    }

    /// <summary>
    ///     Proves a symbolic link to a file inside the grant is refused at level 3.
    /// </summary>
    /// <param name="tool">The tool under test.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(Tools))]
    public async Task ImageInput_Open_FileSymlink_IsRefusedAtLevel3(string tool)
    {
        // Arrange: a symbolic link to a picture in the same working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("ws/pic.png", VisualLinkConfinement.Picture());
        LinkFixture.CreateFileLink(scratch, "ws/pic-link.png", "ws/pic.png");
        var policy = VisualLinkConfinement.Policy(3, scratch);

        // Act: use the picture through the link
        var result = await InvokeAsync(tool, policy, "pic-link.png");

        // Assert: level 3 refuses the link itself
        VisualLinkConfinement.AssertRefusal(result, VisualLinkConfinement.Level3LinkRemedy, scratch);
    }

    /// <summary>
    ///     Proves a hard-linked file is refused by default at levels 3 and 2 and accepted when the host
    ///     allows hard links.
    /// </summary>
    /// <param name="tool">The tool under test.</param>
    /// <param name="level">The security level.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(ToolsAtLevels3And2))]
    public async Task ImageInput_Open_HardLinkedFile_IsRefusedUnlessAllowed(string tool, int level)
    {
        // Arrange: a picture with a second name
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("ws/pic.png", VisualLinkConfinement.Picture());
        LinkFixture.CreateHardLink(scratch, "ws/hard.png", "ws/pic.png");

        // Act: use the hard-linked name by default and with the opt-in
        var byDefault = await InvokeAsync(tool, VisualLinkConfinement.Policy(level, scratch), "hard.png");
        var allowed = await InvokeAsync(tool, VisualLinkConfinement.Policy(level, scratch, allowHardLinks: true), "hard.png");

        // Assert: refused naming the remedy, then read
        VisualLinkConfinement.AssertRefusal(byDefault, VisualLinkConfinement.HardLinkRemedy, scratch);
        Assert.IsType<List<AIContent>>(allowed);
    }

    /// <summary>
    ///     Builds a tool by its published name.
    /// </summary>
    /// <param name="name">The tool's published name.</param>
    /// <param name="policy">The access policy.</param>
    /// <returns>The tool.</returns>
    private static AIFunction CreateTool(string name, PathPolicy policy)
    {
        return name switch
        {
            "image_read" => ImageReadTool.Create(policy),
            "image_view" => ImageViewTool.Create(policy, new VisualRenderer(VisualOptions.Default)),
            "image_crop" => ImageCropTool.Create(policy),
            _ => ImageAutoCropTool.Create(policy)
        };
    }

    /// <summary>
    ///     Invokes a tool exactly as a runtime would, with the arguments its kind needs.
    /// </summary>
    /// <remarks>
    ///     The region tool is given a region inside the 40x30 test picture and no destination, so its
    ///     result is the picture and only the input side is exercised.
    /// </remarks>
    /// <param name="name">The tool's published name.</param>
    /// <param name="policy">The access policy.</param>
    /// <param name="path">The input path to supply.</param>
    /// <returns>The result the tool returned.</returns>
    private static async Task<object?> InvokeAsync(string name, PathPolicy policy, string path)
    {
        var arguments = new AIFunctionArguments { ["path"] = path };
        if (name == "image_crop")
        {
            arguments["x"] = 0;
            arguments["y"] = 0;
            arguments["width"] = 20;
            arguments["height"] = 15;
        }

        return await CreateTool(name, policy).InvokeAsync(arguments, TestContext.Current.CancellationToken);
    }
}
