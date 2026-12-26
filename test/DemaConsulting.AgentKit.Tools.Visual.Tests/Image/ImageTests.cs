using System.Text.Json;
using DemaConsulting.AgentKit.Core;
using DemaConsulting.AgentKit.Tools.Visual.Image;
using DemaConsulting.CanvasNet.Canvas;
using DemaConsulting.CanvasNet.Codecs;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Tools.Visual.Tests.Image;

/// <summary>
///     Subsystem-level integration tests for the Image tool family.
/// </summary>
/// <remarks>
///     These scenarios exercise the family the way an application does: composed through the
///     AgentKitCore <see cref="ToolPackBuilder"/> under one access policy and a declared host
///     capability, then invoked through the published tool list. They assert the properties that
///     belong to the family as a whole — one prefix, one policy, refusals that are results, and
///     the two properties this family exists to guarantee: that image content survives to the
///     caller and that a host without vision is never even asked for the family — rather than any
///     single unit's algorithm, which its own unit tests cover.
/// </remarks>
public class ImageTests
{
    /// <summary>
    ///     One byte sequence standing in for image content; the tool does not parse it.
    /// </summary>
    private static readonly byte[] SampleBytes = [0x89, 0x50, 0x4E, 0x47, 0x01, 0x02, 0x03, 0x04];

    /// <summary>
    ///     Proves a composition attaching the family, on a vision host, publishes every tool.
    /// </summary>
    [Fact]
    public void Image_Family_ComposedThroughBuilder_PublishesEveryTool()
    {
        // Arrange: a vision host with the family attached under one policy
        var policy = new PathPolicy(Path.GetTempPath(), [PathRule.Unrestricted(AccessLevel.ReadWrite)]);
        var builder = new ToolPackBuilder(policy)
            .WithHostCapabilities(HostCapabilities.Vision)
            .Add(new ImagePack());

        // Act: compose the tool list
        var tools = builder.Build();

        // Assert: every tool the family promises, under the one family prefix
        Assert.Equal(
            [ImageReadTool.ToolName, ImageCropTool.ToolName, ImageAutoCropTool.ToolName, ImageViewTool.ToolName],
            tools.Select(tool => tool.Name));
    }

    /// <summary>
    ///     Proves a vector document the read tool refuses is drawn by the view tool, which the
    ///     read tool's refusal names.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_VectorDocument_IsDrawnByTheToolTheReadRefusalNames()
    {
        // Arrange: the family composed over a permitted location holding an SVG
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(fixture.Root, "figure.svg", Rendering.RenderSamples.Svg);
        var tools = Compose(fixture.Root);

        // Act: read it, then view it by the tool the refusal names
        var refusal = Assert.IsType<string>(await InvokeAsync(
            tools,
            ImageReadTool.ToolName,
            new AIFunctionArguments { ["path"] = "figure.svg" }));
        var viewed = await InvokeAsync(
            tools,
            ImageViewTool.ToolName,
            new AIFunctionArguments { ["path"] = "figure.svg" });

        // Assert: the read is refused naming the view tool, and the view returns a PNG picture
        Assert.Contains("'" + ImageViewTool.ToolName + "'", refusal, StringComparison.Ordinal);
        var content = Assert.IsType<List<AIContent>>(viewed);
        Assert.Equal(ImageMediaTypes.Png, Assert.IsType<DataContent>(content[1]).MediaType);
    }

    /// <summary>
    ///     Proves a document whose reference escapes the policy is not drawn by the view tool.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_ViewedDocumentReferencingOutsideThePolicy_IsNotDrawn()
    {
        // Arrange: a permitted SVG embedding a picture from outside the policy's location
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteBytes(fixture.Outside, "secret.png", ImageTestImages.Png(20, 20));
        TempDirectoryFixture.WriteFile(
            fixture.Root,
            "figure.svg",
            Rendering.RenderSamples.SvgWithImage("../outside/secret.png"));
        var tools = Compose(fixture.Root);

        // Act: view it
        var result = await InvokeAsync(
            tools,
            ImageViewTool.ToolName,
            new AIFunctionArguments { ["path"] = "figure.svg" });

        // Assert: a report the model can act on, not a picture with a hole in it
        Assert.StartsWith("Render failed (file-access-denied", Assert.IsType<string>(result), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a host declaring vision receives the family.
    /// </summary>
    [Fact]
    public void Image_Family_HostDeclaringVision_ReceivesTheFamily()
    {
        // Arrange: a host that declares the vision capability the family requires
        var policy = new PathPolicy(Path.GetTempPath(), [PathRule.Unrestricted(AccessLevel.ReadWrite)]);
        var builder = new ToolPackBuilder(policy)
            .WithHostCapabilities(HostCapabilities.Vision)
            .Add(new ImagePack());

        // Act: compose the tool list
        var tools = builder.Build();

        // Assert: the declared capability is met, so the family is registered
        Assert.NotEmpty(tools);
    }

    /// <summary>
    ///     Proves a host that does not declare vision receives no tools from the family.
    /// </summary>
    [Fact]
    public void Image_Family_HostWithoutVision_ReceivesNoTools()
    {
        // Arrange: a host that declares nothing, so the vision requirement is unmet
        var policy = new PathPolicy(Path.GetTempPath(), [PathRule.Unrestricted(AccessLevel.ReadWrite)]);
        var builder = new ToolPackBuilder(policy).Add(new ImagePack());

        // Act: compose the tool list
        var tools = builder.Build();

        // Assert: a model that cannot see is offered none of the family's tools
        Assert.Empty(tools);
    }

    /// <summary>
    ///     Proves the composition never even asks the pack to create tools on a non-vision host.
    /// </summary>
    /// <remarks>
    ///     An empty tool list alone cannot distinguish a pack that was consulted and returned
    ///     nothing from one that was never consulted. The recording decorator makes the
    ///     distinction observable, and the gate's promise is the second: the pack is not asked at
    ///     all, so a model without vision is never offered a tool that returns content it cannot
    ///     use and would then describe from nothing.
    /// </remarks>
    [Fact]
    public void Image_Family_HostWithoutVision_PackIsNotConsulted()
    {
        // Arrange: the real pack wrapped so its consultation can be observed, on a host that
        // declares no capability
        var policy = new PathPolicy(Path.GetTempPath(), [PathRule.Unrestricted(AccessLevel.ReadWrite)]);
        var probe = new RecordingToolPack(new ImagePack());
        var builder = new ToolPackBuilder(policy).Add(probe);

        // Act: compose the tool list
        var tools = builder.Build();

        // Assert: the pack was never asked for its tools, and none were contributed
        Assert.False(probe.WasConsulted);
        Assert.Empty(tools);
    }

    /// <summary>
    ///     Proves every tool in the family carries a valid name and a description.
    /// </summary>
    [Fact]
    public void Image_Family_EveryTool_CarriesAValidatedNameAndDescription()
    {
        // Arrange: the family composed under one policy on a vision host
        var policy = new PathPolicy(Path.GetTempPath(), [PathRule.Unrestricted(AccessLevel.ReadWrite)]);
        var tools = new ToolPackBuilder(policy)
            .WithHostCapabilities(HostCapabilities.Vision)
            .Add(new ImagePack())
            .Build();

        // Act / Assert: every name survives the convention's own validation, and no tool is
        // offered to a model without a description it can choose by
        Assert.All(tools, tool =>
        {
            ToolName.Validate(tool.Name);
            Assert.StartsWith(ImagePack.FamilyPrefix + "_", tool.Name, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(tool.Description));
        });
    }

    /// <summary>
    ///     Proves a family tool's image content reaches the caller in the form the tool returned
    ///     it, not as serialized JSON.
    /// </summary>
    /// <remarks>
    ///     This is the family's reason to exist, asserted through the tool as an application
    ///     actually attaches it. Without the guarded construction path the content would arrive
    ///     as a <see cref="JsonElement"/>, the provider would never receive the image, and the
    ///     model would fabricate a description of content it never saw.
    /// </remarks>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_ToolResult_ReachesTheCallerUnserialized()
    {
        // Arrange: the family composed over a permitted location holding a known image
        using var fixture = new TempDirectoryFixture();
        var file = WriteBytes(fixture.Root, "picture.png", SampleBytes);
        var tools = Compose(fixture.Root);

        // Act: read the image through the composed tool
        var result = await InvokeAsync(
            tools,
            ImageReadTool.ToolName,
            new AIFunctionArguments { ["path"] = file });

        // Assert: real content, not a JSON wrapping of it
        var content = Assert.IsType<List<AIContent>>(result);
        Assert.IsNotType<JsonElement>(result);
        Assert.Equal(SampleBytes, Assert.IsType<DataContent>(content[1]).Data.ToArray());
    }

    /// <summary>
    ///     Proves the decoding library reports, from a header read alone, that a well-formed file's
    ///     pixel data will not decode.
    /// </summary>
    /// <remarks>
    ///     The report the family's admission step consults before it decodes. CanvasNet 0.4.2
    ///     decodes every well-formed PNG and JPEG, so the one input it still reports this way is a
    ///     GIF whose first frame fails its LZW decode while the container is entirely well formed.
    ///     The file here is such a GIF: a one-pixel image whose compressed data starts with a code
    ///     beyond the dictionary. The header reader returns the declared size and
    ///     <c>CanDecode == false</c> rather than throwing, which is what lets a caller refuse such
    ///     a file without attempting the decode it is trying to avoid.
    /// </remarks>
    [Fact]
    public void Image_Family_WellFormedFileWhosePixelDataWillNotDecode_ReportsItFromTheHeader()
    {
        // Arrange: a well-formed one-pixel GIF with a two-color global table and corrupt LZW data
        byte[] gif =
        [
            0x47, 0x49, 0x46, 0x38, 0x39, 0x61, // "GIF89a"
            0x01, 0x00, 0x01, 0x00, 0x80, 0x00, 0x00, // logical screen: 1x1, global color table
            0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, // global color table: black, white
            0x2C, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00, // image descriptor: 1x1
            0x02, // LZW minimum code size
            0x02, 0xFF, 0xFF, 0x00, // one data block of two bytes, then the terminator
            0x3B, // trailer
        ];

        // Act: read the header
        using var stream = new MemoryStream(gif);
        var info = GifCodec.GetInfo(stream);

        // Assert: the declared size is reported, and the pixel data is reported as undecodable
        Assert.Equal(1, info.Width);
        Assert.Equal(1, info.Height);
        Assert.False(info.CanDecode);
    }

    /// <summary>
    ///     Proves a permitted image is returned as image content carrying its media type.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_PermittedImage_IsReturnedAsImageContent()
    {
        // Arrange: the family composed over a permitted location holding a known image
        using var fixture = new TempDirectoryFixture();
        var file = WriteBytes(fixture.Root, "picture.png", SampleBytes);
        var tools = Compose(fixture.Root);

        // Act: read the image
        var result = await InvokeAsync(
            tools,
            ImageReadTool.ToolName,
            new AIFunctionArguments { ["path"] = file });

        // Assert: a caption followed by the image, carrying the media type and the real bytes
        var content = Assert.IsType<List<AIContent>>(result);
        var data = Assert.IsType<DataContent>(content[1]);
        Assert.Equal(ImageMediaTypes.Png, data.MediaType);
        Assert.Equal(SampleBytes, data.Data.ToArray());
    }

    /// <summary>
    ///     Proves the family states an image's pixel dimensions in the caption it returns.
    /// </summary>
    /// <remarks>
    ///     A model can see a picture but cannot measure one. Stating the size alongside the
    ///     content is what gives it a coordinate space to reason about a region of that image in.
    /// </remarks>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_ReadCaption_StatesTheImagesPixelDimensions()
    {
        // Arrange: the family composed over a permitted location holding a real image
        using var fixture = new TempDirectoryFixture();
        var file = WriteBytes(fixture.Root, "diagram.png", ImageTestImages.Png(53, 29));
        var tools = Compose(fixture.Root);

        // Act: read the image through the composed family
        var result = await InvokeAsync(
            tools,
            ImageReadTool.ToolName,
            new AIFunctionArguments { ["path"] = file });

        // Assert: the caption names the real declared size
        var content = Assert.IsType<List<AIContent>>(result);
        var caption = Assert.IsType<TextContent>(content[0]);
        Assert.Contains("53x29 pixels", caption.Text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the family returns a cropped region as image content.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_CroppedRegion_IsReturnedAsImageContent()
    {
        // Arrange: the family composed over a permitted location holding a real image
        using var fixture = new TempDirectoryFixture();
        var file = WriteBytes(fixture.Root, "diagram.png", ImageTestImages.Png(40, 30));
        var tools = Compose(fixture.Root);

        // Act: ask for a region through the composed family
        var result = await InvokeAsync(
            tools,
            ImageCropTool.ToolName,
            new AIFunctionArguments
            {
                ["path"] = file,
                ["x"] = 4,
                ["y"] = 5,
                ["width"] = 12,
                ["height"] = 9
            });

        // Assert: the region comes back as image content, not as a written file or a JSON copy
        var content = Assert.IsType<List<AIContent>>(result);
        var data = Assert.IsType<DataContent>(content[1]);
        Assert.Equal(ImageMediaTypes.Png, data.MediaType);

        using var decoded = ImageTestImages.Decode(data.Data.ToArray());
        Assert.Equal(12, decoded.Width);
        Assert.Equal(9, decoded.Height);
    }

    /// <summary>
    ///     Proves the size the read tool reports is the size a region request is aimed with.
    /// </summary>
    /// <remarks>
    ///     <b>The increment's thesis, in one scenario.</b> The family states an image's size, and
    ///     the region named within exactly that size is accepted — while one pixel beyond it is
    ///     refused. The tools are one capability: a region request the model cannot aim is a
    ///     region request it will aim wrongly.
    /// </remarks>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_ReadCaption_StatesTheDimensionsACropCanBeAimedWith()
    {
        // Arrange: the family composed over a permitted location holding a real image
        using var fixture = new TempDirectoryFixture();
        var file = WriteBytes(fixture.Root, "diagram.png", ImageTestImages.Png(36, 22));
        var tools = Compose(fixture.Root);

        // Act: read the image, then ask for exactly the region its reported size allows, and
        // then for one pixel more
        var readResult = await InvokeAsync(
            tools,
            ImageReadTool.ToolName,
            new AIFunctionArguments { ["path"] = file });
        var wholeResult = await InvokeAsync(
            tools,
            ImageCropTool.ToolName,
            new AIFunctionArguments
            {
                ["path"] = file,
                ["x"] = 0,
                ["y"] = 0,
                ["width"] = 36,
                ["height"] = 22
            });
        var beyondResult = await InvokeAsync(
            tools,
            ImageCropTool.ToolName,
            new AIFunctionArguments
            {
                ["path"] = file,
                ["x"] = 0,
                ["y"] = 0,
                ["width"] = 37,
                ["height"] = 22
            });

        // Assert: the caption states the size, the region within it is content, and the region
        // beyond it is a refusal naming that same size
        var caption = Assert.IsType<TextContent>(Assert.IsType<List<AIContent>>(readResult)[0]);
        Assert.Contains("36x22 pixels", caption.Text, StringComparison.Ordinal);
        Assert.IsType<List<AIContent>>(wholeResult);
        Assert.Contains("36x22 pixels", Assert.IsType<string>(beyondResult), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an image declaring more pixels than the host's budget is refused before it is
    ///     decoded.
    /// </summary>
    /// <remarks>
    ///     The fixture carries no pixel data at all, so a family that decoded before triaging
    ///     would refuse it as undecodable instead of as oversized. Asserting the oversized
    ///     refusal is therefore evidence the decision was made from the header alone.
    /// </remarks>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_OversizedDeclaredImage_IsRefusedBeforeDecoding()
    {
        // Arrange: the family composed over a permitted location holding a bomb header
        using var fixture = new TempDirectoryFixture();
        var file = WriteBytes(fixture.Root, "bomb.png", ImageTestImages.PngHeaderOnly(8000, 8000));
        var tools = Compose(fixture.Root);

        // Act: ask for a small region of it
        var result = await InvokeAsync(
            tools,
            ImageCropTool.ToolName,
            new AIFunctionArguments
            {
                ["path"] = file,
                ["x"] = 0,
                ["y"] = 0,
                ["width"] = 8,
                ["height"] = 8
            });

        // Assert: refused for its declared size, and not for being undecodable
        var text = Assert.IsType<string>(result);
        Assert.Contains("Denied (ResourceTooLarge)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("could not be decoded", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a path outside the permitted location is refused.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_PathOutsideRoot_IsRefused()
    {
        // Arrange: the family composed over a permitted location, and an image outside it
        using var fixture = new TempDirectoryFixture();
        var outsideFile = WriteBytes(fixture.Outside, "secret.png", SampleBytes);
        var tools = Compose(fixture.Root);

        // Act: request the file outside the permitted location
        var result = await InvokeAsync(
            tools,
            ImageReadTool.ToolName,
            new AIFunctionArguments { ["path"] = outsideFile });

        // Assert: refused on its real location
        Assert.Contains(
            "Denied (PathNotPermitted)",
            Assert.IsType<string>(result),
            StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a refused request returns a result rather than throwing.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_DeniedRequest_ReturnsAResultWithoutThrowing()
    {
        // Arrange: the family composed over a permitted location, and a path outside it
        using var fixture = new TempDirectoryFixture();
        var outsideFile = WriteBytes(fixture.Outside, "secret.png", SampleBytes);
        var tools = Compose(fixture.Root);

        // Act: request the refused file
        var result = await InvokeAsync(
            tools,
            ImageReadTool.ToolName,
            new AIFunctionArguments { ["path"] = outsideFile });

        // Assert: a returned refusal naming its reason, because an exception would end the turn
        var text = Assert.IsType<string>(result);
        Assert.StartsWith("Denied (", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves every refusal the family produces discloses the permitted location.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_DenialText_DisclosesPermittedLocation()
    {
        // Arrange: the family composed over a permitted location, and a path outside it
        using var fixture = new TempDirectoryFixture();
        var outsideFile = WriteBytes(fixture.Outside, "secret.png", SampleBytes);
        var tools = Compose(fixture.Root);
        var permitted = RealPathResolver.Resolve(fixture.Root);

        // Act: request the refused file
        var result = await InvokeAsync(
            tools,
            ImageReadTool.ToolName,
            new AIFunctionArguments { ["path"] = outsideFile });

        // Assert: the refusal names the permitted location so the model can re-address
        var text = Assert.IsType<string>(result);
        Assert.Contains(outsideFile, text, StringComparison.Ordinal);
        Assert.Contains("  - . (", text, StringComparison.Ordinal);
        Assert.DoesNotContain(permitted, text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an unsupported type is refused with a redirect where a better tool exists.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_UnsupportedType_IsRefusedWithRedirectWhereUseful()
    {
        // Arrange: the family composed over a permitted location holding a vector file
        using var fixture = new TempDirectoryFixture();
        var file = WriteBytes(fixture.Root, "diagram.svg", SampleBytes);
        var tools = Compose(fixture.Root);

        // Act: request the .svg file
        var result = await InvokeAsync(
            tools,
            ImageReadTool.ToolName,
            new AIFunctionArguments { ["path"] = file });

        // Assert: refused as an unsupported type and pointed at the tool that draws it
        var text = Assert.IsType<string>(result);
        Assert.Contains("Denied (UnsupportedMediaType)", text, StringComparison.Ordinal);
        Assert.Contains("'" + ImageViewTool.ToolName + "'", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a file beyond the policy's binary ceiling is refused rather than truncated.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_FileBeyondTheBinaryCeiling_IsRefusedNotTruncated()
    {
        // Arrange: the family composed under a policy carrying a sixteen-byte binary ceiling
        using var fixture = new TempDirectoryFixture();
        var file = WriteBytes(fixture.Root, "big.png", new byte[128]);
        var policy = new PathPolicy(
            fixture.Root,
            [PathRule.ReadWrite(fixture.Root)],
            new ToolLimits(maxBinaryBytes: 16));
        var tools = new ToolPackBuilder(policy)
            .WithHostCapabilities(HostCapabilities.Vision)
            .Add(new ImagePack())
            .Build();

        // Act: read the oversized file
        var result = await InvokeAsync(
            tools,
            ImageReadTool.ToolName,
            new AIFunctionArguments { ["path"] = file });

        // Assert: a refusal naming the ceiling, never content
        var text = Assert.IsType<string>(result);
        Assert.Contains("Denied (ResourceTooLarge)", text, StringComparison.Ordinal);
        Assert.Contains("16-byte", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a path stated the way a model states it is resolved against the workspace.
    /// </summary>
    /// <remarks>
    ///     The image family shares the same access policy the text file family does, so a bare
    ///     name a listing reported is directly usable here. An image family that read names
    ///     differently would make a discovered name unusable.
    /// </remarks>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_RelativePathFromAModel_IsResolvedAgainstTheWorkspace()
    {
        // Arrange: the family composed over a workspace holding one image
        using var fixture = new TempDirectoryFixture();
        WriteBytes(fixture.Root, "picture.png", SampleBytes);
        var tools = Compose(fixture.Root);

        // Act: read the image by name alone
        var result = await InvokeAsync(
            tools,
            ImageReadTool.ToolName,
            new AIFunctionArguments { ["path"] = "picture.png" });

        // Assert: the real bytes, reached from the workspace
        var content = Assert.IsType<List<AIContent>>(result);
        Assert.Equal(SampleBytes, Assert.IsType<DataContent>(content[1]).Data.ToArray());
    }

    /// <summary>
    ///     Proves the family writes a cropped region to a destination a read-write grant permits
    ///     and confirms it in text.
    /// </summary>
    /// <remarks>
    ///     The composed counterpart of the unit's write scenario: the capability is reached
    ///     through the pack the application attaches, under the one policy the application
    ///     configured, rather than through a tool constructed in isolation.
    /// </remarks>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_CroppedRegion_WrittenToAPermittedDestination_ConfirmsInText()
    {
        // Arrange: the family composed over a permitted location holding a real image
        using var fixture = new TempDirectoryFixture();
        var file = WriteBytes(fixture.Root, "diagram.png", ImageTestImages.Png(40, 30));
        var tools = Compose(fixture.Root);

        // Act: ask for a region and name where to produce it
        var result = await InvokeAsync(
            tools,
            ImageCropTool.ToolName,
            new AIFunctionArguments
            {
                ["path"] = file,
                ["x"] = 4,
                ["y"] = 5,
                ["width"] = 12,
                ["height"] = 9,
                ["destination"] = "figure.png"
            });

        // Assert: a confirmation naming the file, and a real PNG of that region on disk
        var text = Assert.IsType<string>(result);
        Assert.Contains("figure.png", text, StringComparison.Ordinal);

        using var decoded = ImageTestImages.Decode(
            await System.IO.File.ReadAllBytesAsync(
                Path.Join(fixture.Root, "figure.png"), TestContext.Current.CancellationToken));
        Assert.Equal(12, decoded.Width);
        Assert.Equal(9, decoded.Height);
    }

    /// <summary>
    ///     Proves one composed call is judged by both of the policy's decisions independently.
    /// </summary>
    /// <remarks>
    ///     <b>The increment's thesis, in one scenario.</b> The image is admitted by the read
    ///     decision and the destination beside it refused by the write decision, in a single
    ///     call — which is what keeps a read-wide, write-narrow configuration meaningful rather
    ///     than decorative, and it is exactly the configuration an application that grants a
    ///     read-only workspace and a writable session folder produces.
    /// </remarks>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_CropDestinationUnderAReadOnlyGrant_IsRefusedNamingTheWritableLocation()
    {
        // Arrange: the family composed over a read-only workspace and a writable session folder
        using var fixture = new TempDirectoryFixture();
        var file = WriteBytes(fixture.Root, "diagram.png", ImageTestImages.Png(40, 30));
        var policy = new PathPolicy(
            fixture.Root,
            [PathRule.ReadOnly(fixture.Root), PathRule.ReadWrite(fixture.Outside)]);
        var tools = new ToolPackBuilder(policy)
            .WithHostCapabilities(HostCapabilities.Vision)
            .Add(new ImagePack())
            .Build();

        // Act: read the image the workspace grant admits, and try to write beside it
        var result = await InvokeAsync(
            tools,
            ImageCropTool.ToolName,
            new AIFunctionArguments
            {
                ["path"] = file,
                ["x"] = 4,
                ["y"] = 5,
                ["width"] = 12,
                ["height"] = 9,
                ["destination"] = "figure.png"
            });

        // Assert: refused by the write decision, naming the location that is writable, with
        // nothing left behind in the location that is not
        var text = Assert.IsType<string>(result);
        Assert.Contains("Denied (PathNotPermitted)", text, StringComparison.Ordinal);
        Assert.Contains("  - ../outside (read-write)", text, StringComparison.Ordinal);
        Assert.False(System.IO.File.Exists(Path.Join(fixture.Root, "figure.png")));
    }

    /// <summary>
    ///     Proves the family returns the region an image's own content occupies, as image
    ///     content, when the caller names no region at all.
    /// </summary>
    /// <remarks>
    ///     <b>The capability a composed family offers that neither reading nor a named region
    ///     can.</b> The model can see that a picture is mostly margin; it cannot measure where
    ///     the margin stops, so a region it named would be a guess. Asserting the exact returned
    ///     size — and that it is smaller than the source on both axes — is what makes "trimmed to
    ///     its content" observable rather than asserted. The background here is dark, so a
    ///     composition that assumed white would return the whole picture and fail.
    /// </remarks>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_TrimmedImage_IsReturnedAsImageContent()
    {
        // Arrange: the family composed over a permitted location holding a mostly-empty image
        using var fixture = new TempDirectoryFixture();
        var file = WriteBytes(
            fixture.Root,
            "diagram.png",
            ImageTestImages.ContentOnBackgroundPng(
                40,
                30,
                new Rgba32(32, 32, 40, 255),
                new ImageTestImages.Rectangle(12, 9, 10, 8),
                new Rgba32(250, 250, 250, 255)));
        var tools = Compose(fixture.Root);

        // Act: ask the family to trim it, naming no region and no destination
        var result = await InvokeAsync(
            tools,
            ImageAutoCropTool.ToolName,
            new AIFunctionArguments { ["path"] = file, ["padding"] = 0 });

        // Assert: image content carrying exactly the content block, not the whole picture
        var content = Assert.IsType<List<AIContent>>(result);
        var data = Assert.IsType<DataContent>(content[1]);
        Assert.Equal(ImageMediaTypes.Png, data.MediaType);

        using var decoded = ImageTestImages.Decode(data.Data.ToArray());
        Assert.Equal(10, decoded.Width);
        Assert.Equal(8, decoded.Height);
    }

    /// <summary>
    ///     Proves the family refuses an image that is entirely background, and writes nothing
    ///     even when a destination was named.
    /// </summary>
    /// <remarks>
    ///     There is no honest content region for such an image, and returning the whole picture
    ///     would answer a different question while reporting success — the substitution this
    ///     family exists to refuse. The destination named here would have been permitted, so a
    ///     file left behind would prove the write was not genuinely the last step.
    /// </remarks>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task Image_Family_EntirelyBackgroundImage_IsRefusedWithoutWriting()
    {
        // Arrange: the family composed over a permitted location holding a featureless image
        using var fixture = new TempDirectoryFixture();
        var file = WriteBytes(
            fixture.Root, "blank.png", ImageTestImages.UniformPng(24, 18, new Rgba32(32, 32, 40, 255)));
        var tools = Compose(fixture.Root);

        // Act: ask the family to trim it into a destination the policy would permit
        var result = await InvokeAsync(
            tools,
            ImageAutoCropTool.ToolName,
            new AIFunctionArguments { ["path"] = file, ["destination"] = "figure.png" });

        // Assert: refused with the reason stated, and nothing produced
        var text = Assert.IsType<string>(result);
        Assert.Contains("Denied (InvalidRequest)", text, StringComparison.Ordinal);
        Assert.Contains("no content region to trim to", text, StringComparison.Ordinal);
        Assert.False(System.IO.File.Exists(Path.Join(fixture.Root, "figure.png")));
    }

    /// <summary>
    ///     Composes the family under a policy rooted at one location, on a vision host.
    /// </summary>
    /// <param name="root">The permitted read and write location.</param>
    /// <returns>The composed tool list.</returns>
    private static IReadOnlyList<AIFunction> Compose(string root)
    {
        var policy = new PathPolicy(root, [PathRule.ReadWrite(root)]);
        return new ToolPackBuilder(policy)
            .WithHostCapabilities(HostCapabilities.Vision)
            .Add(new ImagePack())
            .Build();
    }

    /// <summary>
    ///     Writes a file with known bytes into a directory of the temporary tree.
    /// </summary>
    /// <param name="directory">The directory to write into; created when it does not exist.</param>
    /// <param name="fileName">The name of the file to write.</param>
    /// <param name="content">The bytes to write.</param>
    /// <returns>The full path of the written file.</returns>
    private static string WriteBytes(string directory, string fileName, byte[] content)
    {
        Directory.CreateDirectory(directory);

        var filePath = Path.Join(directory, fileName);
        System.IO.File.WriteAllBytes(filePath, content);
        return filePath;
    }

    /// <summary>
    ///     Invokes one composed tool by name, exactly as a runtime would.
    /// </summary>
    /// <param name="tools">The composed tool list.</param>
    /// <param name="name">The name of the tool to invoke.</param>
    /// <param name="arguments">The arguments to supply.</param>
    /// <returns>The result the tool returned.</returns>
    private static async Task<object?> InvokeAsync(
        IReadOnlyList<AIFunction> tools,
        string name,
        AIFunctionArguments arguments)
    {
        var tool = tools.Single(candidate =>
            string.Equals(candidate.Name, name, StringComparison.Ordinal));
        return await tool.InvokeAsync(arguments, TestContext.Current.CancellationToken);
    }
}
