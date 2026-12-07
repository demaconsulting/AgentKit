using System.Text.RegularExpressions;
using DemaConsulting.AgentKit.Tools.Visual.Diagram;
using DemaConsulting.HelpCards.Catalog;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Tools.Visual.Tests.Diagram;

/// <summary>
///     Unit tests for the <see cref="DiagramHelpTool"/> class.
/// </summary>
/// <remarks>
///     Every scenario invokes the constructed tool exactly as a runtime would, over the rendering
///     library's real help catalog filtered as a pack filters it, because what the tool promises is
///     the text a model reads.
/// </remarks>
public partial class DiagramHelpToolTests
{
    /// <summary>
    ///     Proves the published tool name is the family-qualified name the pack claims.
    /// </summary>
    [Fact]
    public void DiagramHelpTool_ToolName_Constant_IsTheFamilyQualifiedName()
    {
        // Arrange / Act: read the published constant
        var name = DiagramHelpTool.ToolName;

        // Assert: the name is qualified by the family prefix the pack claims
        Assert.Equal("diagram_help", name);
        Assert.StartsWith(DiagramPack.FamilyPrefix + "_", name, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the constructed tool carries the published name and a description naming the
    ///     offered languages, and that a missing catalog or format list is a programming error.
    /// </summary>
    [Fact]
    public void DiagramHelpTool_Create_ConstructedTool_CarriesTheToolNameAndADescription()
    {
        // Arrange: a catalog for two languages
        string[] formats = ["mermaid", "svg"];
        var catalog = DiagramHelpTool.CatalogFor(formats);

        // Act: construct the tool
        var tool = DiagramHelpTool.Create(catalog, formats);

        // Assert: the model sees the name and a description naming the languages
        Assert.Equal(DiagramHelpTool.ToolName, tool.Name);
        Assert.Contains("mermaid, svg", tool.Description, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => DiagramHelpTool.Create(null!, formats));
        Assert.Throws<ArgumentNullException>(() => DiagramHelpTool.Create(catalog, null!));
    }

    /// <summary>
    ///     Proves the index lists every top-level topic the pack serves with its summary, and
    ///     neither the topics below them nor the cards hidden from the model.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task DiagramHelpTool_Help_NoTopic_ReturnsTheIndexOfTopLevelTopics()
    {
        // Arrange: the tool for every language, and the catalog it serves
        var formats = DiagramPackOptions.Default.Formats;
        var catalog = DiagramHelpTool.CatalogFor(formats);
        var tool = DiagramHelpTool.Create(catalog, formats);

        // Act: ask with no topic
        var index = Assert.IsType<string>(await tool.InvokeAsync([], TestContext.Current.CancellationToken));

        // Assert: one line per served top-level topic with its summary, nothing below the top level,
        // no host-oriented card or unoffered format, and a pointer to topics
        var lines = index.Split('\n');
        Assert.NotEmpty(catalog.Roots);
        foreach (var root in catalog.Roots)
        {
            Assert.Contains(lines, line => line.StartsWith(root.Id + " ", StringComparison.Ordinal) && line.EndsWith(root.Summary, StringComparison.Ordinal));
        }

        Assert.Contains(lines, line => line.StartsWith("mermaid ", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("scad ", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("mermaid/flowchart", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("files ", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("limits ", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("pdf ", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.StartsWith("mathml ", StringComparison.Ordinal));
        Assert.Contains("with a topic id", index, StringComparison.Ordinal);
        Assert.True(index.Length < 4_000, $"The index was {index.Length} characters.");
    }

    /// <summary>
    ///     Proves a topic returns its card, headed by its title, with the full text of each example
    ///     source in a fenced block, and an alias finds the same card.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task DiagramHelpTool_Help_Topic_ReturnsTheCardWithItsExampleSources()
    {
        // Arrange: the tool for every language, and the card it should serve
        var formats = DiagramPackOptions.Default.Formats;
        var catalog = DiagramHelpTool.CatalogFor(formats);
        var tool = DiagramHelpTool.Create(catalog, formats);
        var expected = Assert.IsType<HelpCard>(catalog.Find("mermaid/flowchart"));

        // Act: ask for the card by its id, and by an alias in another case with white space around it
        var card = Assert.IsType<string>(await InvokeAsync(tool, "mermaid/flowchart"));
        var alias = Assert.IsType<string>(await InvokeAsync(tool, " Mermaid/Graph "));

        // Assert: the card's title and summary, every example's whole source as the body of a
        // fenced block of its language, and the same card by alias
        Assert.StartsWith("# " + expected.Title + "\n", card, StringComparison.Ordinal);
        Assert.Contains(expected.Summary, card, StringComparison.Ordinal);
        Assert.NotEmpty(expected.Examples);
        var blocks = FencedBlocks(card);
        foreach (var example in expected.Examples)
        {
            var source = Normalize(example.Content);
            Assert.Contains(blocks, block => block.Language == example.Language && block.Body == source);
        }

        Assert.Contains(blocks, block => block.Language == "mermaid" && block.Body.Contains("flowchart LR", StringComparison.Ordinal));
        Assert.Equal(card, alias);
    }

    /// <summary>
    ///     Proves a card lists the topics below it, and the cards written for the application are
    ///     hidden from that list and cannot be found.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task DiagramHelpTool_Help_HostOrientedCards_AreHidden()
    {
        // Arrange: the tool for every language
        var tool = CreateTool(DiagramPackOptions.Default.Formats);

        // Act: read a language's card, and ask for host-oriented cards
        var mermaid = Assert.IsType<string>(await InvokeAsync(tool, "mermaid"));
        var options = Assert.IsType<string>(await InvokeAsync(tool, "mermaid/options"));
        var files = Assert.IsType<string>(await InvokeAsync(tool, "files"));

        // Assert: the card's own list of the topics below it names the flowchart card, the options
        // card appears nowhere on the card, and host cards are refused
        var below = Section(mermaid, "Subtopics");
        Assert.Contains("- mermaid/flowchart\n", below, StringComparison.Ordinal);
        Assert.DoesNotContain("mermaid/options", mermaid, StringComparison.Ordinal);
        Assert.StartsWith("Denied (TargetNotFound)", options, StringComparison.Ordinal);
        Assert.StartsWith("Denied (TargetNotFound)", files, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an unknown topic is refused with suggestions of served topics, or with a pointer
    ///     to the index when nothing resembles it.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task DiagramHelpTool_Help_UnknownTopic_IsRefusedWithSuggestions()
    {
        // Arrange: the tool for every language
        var tool = CreateTool(DiagramPackOptions.Default.Formats);

        // Act: ask for a misplaced topic, and a topic nothing resembles
        var near = Assert.IsType<string>(await InvokeAsync(tool, "flowchart"));
        var far = Assert.IsType<string>(await InvokeAsync(tool, "zzzz"));

        // Assert: the first suggests the served card; the second points to the index
        Assert.StartsWith("Denied (TargetNotFound)", near, StringComparison.Ordinal);
        Assert.Contains("Did you mean: mermaid/flowchart", near, StringComparison.Ordinal);
        Assert.StartsWith("Denied (TargetNotFound)", far, StringComparison.Ordinal);
        Assert.Contains("with no topic for the index", far, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the help of a language the pack does not offer is not served.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task DiagramHelpTool_Help_UnofferedLanguage_IsNotServed()
    {
        // Arrange: the tool for Mermaid alone
        var tool = CreateTool(["mermaid"]);

        // Act: read the index, and ask for another language's card
        var index = Assert.IsType<string>(await tool.InvokeAsync([], TestContext.Current.CancellationToken));
        var plantuml = Assert.IsType<string>(await InvokeAsync(tool, "plantuml"));

        // Assert: the other language is absent from the index and refused by id
        Assert.Contains("Diagram help topics for mermaid:", index, StringComparison.Ordinal);
        Assert.DoesNotContain("plantuml", index, StringComparison.Ordinal);
        Assert.DoesNotContain("\nscad ", index, StringComparison.Ordinal);
        Assert.DoesNotContain("mathml", index, StringComparison.Ordinal);
        Assert.StartsWith("Denied (TargetNotFound)", plantuml, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Builds the tool as a pack offering the given languages builds it.
    /// </summary>
    /// <param name="formats">The offered languages.</param>
    /// <returns>The tool.</returns>
    private static AIFunction CreateTool(IReadOnlyList<string> formats)
    {
        return DiagramHelpTool.Create(DiagramHelpTool.CatalogFor(formats), formats);
    }

    /// <summary>
    ///     Finds every fenced code block of a card: its info string and its body, without the fence
    ///     lines and with line endings normalized.
    /// </summary>
    /// <param name="card">The card text.</param>
    /// <returns>The blocks, in the order they appear.</returns>
    private static List<(string Language, string Body)> FencedBlocks(string card)
    {
        return FencedBlock().Matches(Normalize(card))
            .Select(match => (match.Groups["lang"].Value.Trim(), Normalize(match.Groups["body"].Value)))
            .ToList();
    }

    /// <summary>
    ///     Gets the text of one second-level section of a card, from its heading to the next
    ///     second-level heading or the end.
    /// </summary>
    /// <param name="card">The card text.</param>
    /// <param name="heading">The heading text, without the leading <c>## </c>.</param>
    /// <returns>The section's text after its heading line, ending with a line feed.</returns>
    private static string Section(string card, string heading)
    {
        var text = Normalize(card) + "\n";
        var marker = "\n## " + heading + "\n";
        var start = text.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"The card has no '## {heading}' section.");
        start += marker.Length;
        var end = text.IndexOf("\n## ", start, StringComparison.Ordinal);
        return end < 0 ? text[start..] : text[start..(end + 1)];
    }

    /// <summary>
    ///     Normalizes line endings to line feeds and removes trailing white space, so a block body
    ///     can be compared with an example's content exactly.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The normalized text.</returns>
    private static string Normalize(string text)
    {
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
    }

    /// <summary>
    ///     Matches a fenced code block: an opening fence of three or more backticks with an info
    ///     string, the body, and a closing fence of the same length on its own line.
    /// </summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"^(?<fence>`{3,})(?<lang>[^`\n]*)\n(?<body>.*?)\n\k<fence>[ \t]*$", RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex FencedBlock();

    /// <summary>
    ///     Invokes the tool for one topic exactly as a runtime would.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="topic">The topic.</param>
    /// <returns>The result.</returns>
    private static async Task<object?> InvokeAsync(AIFunction tool, string topic)
    {
        return await tool.InvokeAsync(new AIFunctionArguments { ["topic"] = topic }, TestContext.Current.CancellationToken);
    }
}
