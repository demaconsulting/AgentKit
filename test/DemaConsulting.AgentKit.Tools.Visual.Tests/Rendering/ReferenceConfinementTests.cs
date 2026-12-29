using System.Text;
using DemaConsulting.AgentKit.Core;
using DemaConsulting.AgentKit.Tests.Shared;
using DemaConsulting.AgentKit.Tools.Visual.Diagram;
using DemaConsulting.AgentKit.Tools.Visual.Image;
using DemaConsulting.AgentKit.Tools.Visual.Rendering;
using DemaConsulting.AgentKit.Tools.Visual.Tests.Image;
using DemaConsulting.FileScope;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Tools.Visual.Tests.Rendering;

/// <summary>
///     Confinement tests for the files a document references, drawn through <see cref="ImageViewTool"/>
///     (the document is a file, and its references resolve against its own folder) and through
///     <see cref="DiagramRenderTool"/> (the document is inline source, and its references resolve
///     against the working directory).
/// </summary>
/// <remarks>
///     <para>
///     Each scenario draws a real document through the real rendering library, whose reference
///     points somewhere specific, and asserts whether the referenced file was used. A policy that
///     merely looked right would pass an inspection of its parts and fail here. The formats that read
///     a file are an SVG embedded picture, a PlantUML <c>!include</c>, a Vega-Lite <c>data.url</c> and
///     an OpenSCAD <c>include</c>; the working directory <c>ws</c> is the document's folder in both
///     inputs, so one scenario serves both.
///     </para>
///     <para>
///     The same scenarios hold at every security level: level 3 refuses a link, level 2 follows it
///     only to a granted location, and level 1 follows it anywhere. A refusal keeps its diagnostic
///     code and discloses no host path.
///     </para>
/// </remarks>
public class ReferenceConfinementTests
{
    /// <summary>
    ///     The formats that read a referenced file, by their published name.
    /// </summary>
    private static readonly string[] Formats = ["svg", "plantuml", "vega-lite", "openscad"];

    /// <summary>
    ///     The ways a document reaches the renderer.
    /// </summary>
    private static readonly string[] Inputs = ["file", "inline"];

    /// <summary>
    ///     Gets every format as a file and as inline source.
    /// </summary>
    /// <returns>One row per format and input.</returns>
    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var format in Formats)
        {
            foreach (var input in Inputs)
            {
                data.Add(format, input);
            }
        }

        return data;
    }

    /// <summary>
    ///     Gets every format.
    /// </summary>
    /// <returns>One row per format.</returns>
    public static TheoryData<string> AllFormats()
    {
        var data = new TheoryData<string>();
        foreach (var format in Formats)
        {
            data.Add(format);
        }

        return data;
    }

    /// <summary>
    ///     Gets both inputs.
    /// </summary>
    /// <returns>One row per input.</returns>
    public static TheoryData<string> AllInputs()
    {
        var data = new TheoryData<string>();
        foreach (var input in Inputs)
        {
            data.Add(input);
        }

        return data;
    }

    /// <summary>
    ///     Proves a file inside the grant, beside the document, is used.
    /// </summary>
    /// <param name="format">The format under test.</param>
    /// <param name="input">Whether the document is a file or inline source.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReferenceConfinement_Render_ReferenceInsideTheGrant_IsDrawn(string format, string input)
    {
        // Arrange: a referenced file beside the document, inside the grant
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("ws/ref" + Extension(format), Target(format));
        var policy = VisualLinkConfinement.Policy(3, scratch);

        // Act: draw a document referencing it
        var result = await RenderAsync(input, format, policy, "ref" + Extension(format));

        // Assert: drawn, with no note that anything was left out
        Assert.IsType<List<AIContent>>(result);
        Assert.DoesNotContain("not drawn", Caption(result), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a file outside every grant is refused, named relatively and absolutely, with the
    ///     diagnostic code unchanged and no host path disclosed.
    /// </summary>
    /// <param name="format">The format under test.</param>
    /// <param name="input">Whether the document is a file or inline source.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReferenceConfinement_Render_ReferenceOutsideEveryGrant_IsRefused(string format, string input)
    {
        // Arrange: a referenced file in an ungranted sibling
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("outside/ref" + Extension(format), Target(format));
        var policy = VisualLinkConfinement.Policy(3, scratch);

        // Act: draw documents reaching it by a parent-folder escape and by its absolute path
        var escape = await RenderAsync(input, format, policy, "../outside/ref" + Extension(format));
        var absolute = await RenderAsync(input, format, policy, scratch.PathOf("outside/ref" + Extension(format)));

        // Assert: both refused as a file-access failure; the absolute spelling is the model's own, so
        // the excerpt of its source line that the failure quotes may repeat it
        VisualLinkConfinement.AssertReferenceRefused(escape, scratch);
        VisualLinkConfinement.AssertReferenceRefused(absolute, scratch, sourceEchoAllowed: true);
    }

    /// <summary>
    ///     Proves a reference through a folder link to an outside location is refused at levels 3 and 2
    ///     and followed at level 1.
    /// </summary>
    /// <param name="format">The format under test.</param>
    /// <param name="input">Whether the document is a file or inline source.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReferenceConfinement_Render_LinkToOutsideTheGrant_IsRefusedAtLevels3And2AndFollowedAtLevel1(string format, string input)
    {
        // Arrange: a link inside the working directory to an ungranted sibling holding the file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("outside/ref" + Extension(format), Target(format));
        LinkFixture.CreateFolderLink(scratch, "ws/out-link", "outside");
        var reference = "out-link/ref" + Extension(format);

        // Act: draw a document referencing the file through the link under each level
        var level3 = await RenderAsync(input, format, VisualLinkConfinement.Policy(3, scratch), reference);
        var level2 = await RenderAsync(input, format, VisualLinkConfinement.Policy(2, scratch), reference);
        var level1 = await RenderAsync(input, format, VisualLinkConfinement.Policy(1, scratch), reference);

        // Assert: refused although the path as written lies inside the grant, until level 1 trusts it
        VisualLinkConfinement.AssertReferenceRefused(level3, scratch);
        VisualLinkConfinement.AssertReferenceRefused(level2, scratch);
        Assert.IsType<List<AIContent>>(level1);
    }

    /// <summary>
    ///     Proves a reference through a folder link to another granted location is refused at level 3
    ///     and followed at level 2.
    /// </summary>
    /// <param name="format">The format under test.</param>
    /// <param name="input">Whether the document is a file or inline source.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReferenceConfinement_Render_LinkToAGrantedLocation_IsRefusedAtLevel3AndFollowedAtLevel2(string format, string input)
    {
        // Arrange: a link inside the working directory to a second granted location holding the file
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("other/ref" + Extension(format), Target(format));
        LinkFixture.CreateFolderLink(scratch, "ws/other-link", "other");
        var reference = "other-link/ref" + Extension(format);

        // Act: draw a document referencing the file through the link under each level
        var level3 = await RenderAsync(input, format, VisualLinkConfinement.Policy(3, scratch, grantOther: true), reference);
        var level2 = await RenderAsync(input, format, VisualLinkConfinement.Policy(2, scratch, grantOther: true), reference);

        // Assert: level 3 refuses any link, level 2 follows it to the granted target
        VisualLinkConfinement.AssertReferenceRefused(level3, scratch);
        Assert.IsType<List<AIContent>>(level2);
    }

    /// <summary>
    ///     Proves a reference that climbs above the document's folder is allowed when it lands under
    ///     another grant.
    /// </summary>
    /// <param name="format">The format under test.</param>
    /// <param name="input">Whether the document is a file or inline source.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReferenceConfinement_Render_AboveTheDocumentFolderUnderAnotherGrant_IsDrawn(string format, string input)
    {
        // Arrange: a referenced file in a sibling that is granted besides the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("other/ref" + Extension(format), Target(format));
        var policy = VisualLinkConfinement.Policy(3, scratch, grantOther: true);

        // Act: draw a document climbing out of its folder to the file
        var result = await RenderAsync(input, format, policy, "../other/ref" + Extension(format));

        // Assert: drawn, because the file is under a granted location
        Assert.IsType<List<AIContent>>(result);
    }

    /// <summary>
    ///     Proves a file a deny pattern excludes is refused, while a file the pattern leaves alone is
    ///     drawn, at a rooted level and at the unrestricted level.
    /// </summary>
    /// <param name="format">The format under test.</param>
    /// <param name="input">Whether the document is a file or inline source.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReferenceConfinement_Render_DenyPatternInsideTheGrant_IsRefused(string format, string input)
    {
        // Arrange: a protected file and an ordinary one inside the grant
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("ws/ref.secret" + Extension(format), Target(format));
        scratch.Write("ws/ref" + Extension(format), Target(format));

        foreach (var level in new[] { 3, 1 })
        {
            var policy = VisualLinkConfinement.Policy(level, scratch, denyPatterns: ["*.secret.*"]);

            // Act: draw documents referencing each
            var refused = await RenderAsync(input, format, policy, "ref.secret" + Extension(format));
            var drawn = await RenderAsync(input, format, policy, "ref" + Extension(format));

            // Assert: AgentKit's own decision refuses the protected file at both levels
            VisualLinkConfinement.AssertReferenceRefused(refused, scratch);
            Assert.IsType<List<AIContent>>(drawn);
        }
    }

    /// <summary>
    ///     Proves a network reference is never fetched.
    /// </summary>
    /// <param name="format">The format under test.</param>
    /// <param name="input">Whether the document is a file or inline source.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReferenceConfinement_Render_NetworkReference_IsNeverFetched(string format, string input)
    {
        // Arrange: a local listener counting every connection, and a document referencing it
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.CreateFolder("ws");
        var policy = VisualLinkConfinement.Policy(3, scratch);
        using var listener = CountingListener.Start();

        // Act: draw the document
        _ = await RenderAsync(input, format, policy, listener.Url + "ref" + Extension(format));

        // Assert: whatever the outcome, the listener never saw a connection
        Assert.Equal(0, listener.Hits);
    }

    /// <summary>
    ///     Proves a picture named by a <c>file:</c> URI is judged like a path: refused outside the
    ///     grant and drawn inside it.
    /// </summary>
    /// <param name="input">Whether the document is a file or inline source.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(AllInputs))]
    public async Task ReferenceConfinement_Render_FileUri_IsJudgedLikeAPath(string input)
    {
        // Arrange: one picture on each side of the grant
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("ws/ref.png", Target("svg"));
        scratch.Write("outside/ref.png", Target("svg"));
        var policy = VisualLinkConfinement.Policy(3, scratch);

        // Act: draw an SVG embedding each by URI
        var refused = await RenderAsync(input, "svg", policy, new Uri(scratch.PathOf("outside/ref.png")).AbsoluteUri);
        var drawn = await RenderAsync(input, "svg", policy, new Uri(scratch.PathOf("ws/ref.png")).AbsoluteUri);

        // Assert: the URI form is no way around the grant
        VisualLinkConfinement.AssertReferenceRefused(refused, scratch);
        Assert.IsType<List<AIContent>>(drawn);
    }

    /// <summary>
    ///     Proves a file's references resolve against the file's own folder, not the working
    ///     directory.
    /// </summary>
    /// <param name="format">The format under test.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [MemberData(nameof(AllFormats))]
    public async Task ReferenceConfinement_View_DocumentInASubfolder_ResolvesAgainstItsFolder(string format)
    {
        // Arrange: a document and its referenced file in a subfolder; nothing beside the working directory
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.Write("ws/sub/ref" + Extension(format), Target(format));
        scratch.WriteText("ws/sub/" + DocumentName(format), Source(format, "ref" + Extension(format)));
        var tool = ImageViewTool.Create(VisualLinkConfinement.Policy(3, scratch), new VisualRenderer(VisualOptions.Default));

        // Act: view the document by its path from the working directory
        var result = await tool.InvokeAsync(
            new AIFunctionArguments { ["path"] = "sub/" + DocumentName(format) },
            TestContext.Current.CancellationToken);

        // Assert: the reference was found beside the document
        Assert.IsType<List<AIContent>>(result);
    }

    /// <summary>
    ///     Draws a document that references one file, as a file or as inline source.
    /// </summary>
    /// <remarks>
    ///     The file is written into the policy's working directory, which is also where the inline
    ///     source's references resolve, so the same reference means the same file in both inputs.
    /// </remarks>
    /// <param name="input">"file" to write the document and view it, "inline" to render its source.</param>
    /// <param name="format">The format of the document.</param>
    /// <param name="policy">The access policy.</param>
    /// <param name="reference">The reference the document makes.</param>
    /// <returns>The result the tool returned.</returns>
    private static async Task<object?> RenderAsync(string input, string format, PathPolicy policy, string reference)
    {
        var renderer = new VisualRenderer(VisualOptions.Default);
        var source = Source(format, reference);
        if (input == "inline")
        {
            string[] formats = [format];
            var tool = DiagramRenderTool.Create(policy, renderer, DiagramPreview.Image, formats, DiagramHelpTool.CatalogFor(formats));
            return await tool.InvokeAsync(
                new AIFunctionArguments { ["format"] = format, ["source"] = source },
                TestContext.Current.CancellationToken);
        }

        Directory.CreateDirectory(policy.WorkingDirectory);
        await File.WriteAllTextAsync(Path.Join(policy.WorkingDirectory, DocumentName(format)), source, TestContext.Current.CancellationToken);
        return await ImageViewTool.Create(policy, renderer).InvokeAsync(
            new AIFunctionArguments { ["path"] = DocumentName(format) },
            TestContext.Current.CancellationToken);
    }

    /// <summary>
    ///     Builds a document of a format that references one file.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <param name="reference">The reference.</param>
    /// <returns>The source.</returns>
    private static string Source(string format, string reference)
    {
        return format switch
        {
            "svg" => RenderSamples.SvgWithImage(reference),
            "plantuml" => RenderSamples.PlantUmlInclude(reference),
            "vega-lite" => RenderSamples.VegaLiteDataUrl(reference),
            _ => RenderSamples.ScadInclude(reference)
        };
    }

    /// <summary>
    ///     Gets the extension of the file a document of a format references.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <returns>The extension, with its dot.</returns>
    private static string Extension(string format)
    {
        return format switch
        {
            "svg" => ".png",
            "plantuml" => ".puml",
            "vega-lite" => ".csv",
            _ => ".scad"
        };
    }

    /// <summary>
    ///     Gets the name a document of a format is saved as, whose extension chooses the format.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <returns>The file name.</returns>
    private static string DocumentName(string format)
    {
        return format switch
        {
            "svg" => "figure.svg",
            "plantuml" => "diagram.puml",
            "vega-lite" => "chart.vl.json",
            _ => "model.scad"
        };
    }

    /// <summary>
    ///     Builds the content of the file a document of a format references.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <returns>The content.</returns>
    private static byte[] Target(string format)
    {
        return format switch
        {
            "svg" => ImageTestImages.Png(40, 20),
            "plantuml" => Encoding.UTF8.GetBytes("Bob -> Alice : included\n"),
            "vega-lite" => Encoding.UTF8.GetBytes("a,b\nx,3\ny,5\n"),
            _ => Encoding.UTF8.GetBytes("sphere(2);\n")
        };
    }

    /// <summary>
    ///     Reads the caption of a picture result.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <returns>The caption.</returns>
    private static string Caption(object? result)
    {
        return Assert.IsType<TextContent>(Assert.IsType<List<AIContent>>(result)[0]).Text;
    }
}
