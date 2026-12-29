using System.Text.RegularExpressions;
using DemaConsulting.AgentKit.Core;
using DemaConsulting.AgentKit.Tools.Visual.Tests.Image;
using DemaConsulting.CanvasNet.Canvas;
using DemaConsulting.FileScope;

namespace DemaConsulting.AgentKit.Tools.Visual.Tests;

/// <summary>
///     Shared arrangement for the link-confinement tests of the visual tools: one scratch layout and
///     one policy per security level, so every input path and every referenced file is proved
///     against the same scenarios.
/// </summary>
/// <remarks>
///     <para>
///     The layout is a working directory <c>ws</c> (the granted location every request is relative
///     to), a sibling <c>outside</c> that no policy grants, and a sibling <c>other</c> that the
///     level-2 and level-3 policies may grant in addition. A test links from inside <c>ws</c> to one of
///     the two siblings and asserts what each level does with the link.
///     </para>
///     <para>
///     The same helper serves several test classes because the scenarios (not the tools) are the
///     thing being varied.
///     </para>
/// </remarks>
internal static class VisualLinkConfinement
{
    /// <summary>
    ///     The remedy a level-3 refusal of a link carries.
    /// </summary>
    public const string Level3LinkRemedy = "level 3 refuses links";

    /// <summary>
    ///     The remedy a level-2 refusal of a link that leaves every granted location carries.
    /// </summary>
    public const string Level2LinkRemedy = "outside every permitted location";

    /// <summary>
    ///     The remedy a refusal of a hard-linked file carries.
    /// </summary>
    public const string HardLinkRemedy = "more than one hard link";

    /// <summary>
    ///     Gets the working directory of the layout.
    /// </summary>
    /// <param name="scratch">The scratch folder holding the layout.</param>
    /// <returns>The full path of <c>ws</c>.</returns>
    public static string Workspace(ScratchDirectory scratch)
    {
        return scratch.PathOf("ws");
    }

    /// <summary>
    ///     Builds a small PNG with content on a background, which every image tool can take as input.
    /// </summary>
    /// <returns>The PNG bytes.</returns>
    public static byte[] Picture()
    {
        return ImageTestImages.ContentOnBackgroundPng(
            40,
            30,
            new Rgba32(255, 255, 255, 255),
            new ImageTestImages.Rectangle(12, 9, 10, 8),
            new Rgba32(0, 0, 0, 255));
    }

    /// <summary>
    ///     Composes the policy of one security level over the layout, read-only.
    /// </summary>
    /// <param name="level">1 for unrestricted, 2 for links followed only within granted locations, 3 for links refused.</param>
    /// <param name="scratch">The scratch folder holding the layout.</param>
    /// <param name="grantOther">Whether the sibling <c>other</c> is granted as well (levels 2 and 3).</param>
    /// <param name="allowHardLinks">Whether a file with more than one hard link may be read (levels 2 and 3).</param>
    /// <param name="denyPatterns">The deny patterns of the grant over <c>ws</c>, or null for none.</param>
    /// <returns>The policy.</returns>
    public static PathPolicy Policy(
        int level,
        ScratchDirectory scratch,
        bool grantOther = false,
        bool allowHardLinks = false,
        IEnumerable<string>? denyPatterns = null)
    {
        var workspace = Workspace(scratch);

        // Level 1 has no roots, so the grants and the hard-link switch do not apply to it.
        if (level == 1)
        {
            return PathPolicy.Unrestricted(workspace, AccessLevel.ReadOnly, denyPatterns);
        }

        var grants = new List<PathRule> { PathRule.ReadOnly(workspace, denyPatterns) };
        if (grantOther)
        {
            grants.Add(PathRule.ReadOnly(scratch.PathOf("other")));
        }

        var security = new PathSecurity
        {
            LinkMode = level == 2 ? LinkMode.Within : LinkMode.Block,
            AllowHardLinks = allowHardLinks
        };

        return new PathPolicy(workspace, grants, ToolLimits.Default, security);
    }

    /// <summary>
    ///     Asserts a tool result is a path denial that names the remedy, and that it discloses no
    ///     host absolute path.
    /// </summary>
    /// <param name="result">The result the tool returned.</param>
    /// <param name="remedy">The remedy text the refusal must carry.</param>
    /// <param name="scratch">The scratch folder whose path must never be disclosed.</param>
    public static void AssertRefusal(object? result, string remedy, ScratchDirectory scratch)
    {
        var text = Assert.IsType<string>(result);
        Assert.StartsWith("Denied (PathNotPermitted)", text, StringComparison.Ordinal);
        Assert.Contains(remedy, text, StringComparison.Ordinal);
        AssertDisclosesNoPath(text, scratch);
    }

    /// <summary>
    ///     Asserts a render result is the failure of a refused reference, stated without a host
    ///     absolute path.
    /// </summary>
    /// <param name="result">The result the tool returned.</param>
    /// <param name="scratch">The scratch folder whose path must never be disclosed.</param>
    /// <param name="sourceEchoAllowed">
    ///     Whether the document spells the host path itself, so the quoted source line that the failure
    ///     shows may repeat it; the rest of the text must still carry no host path.
    /// </param>
    public static void AssertReferenceRefused(object? result, ScratchDirectory scratch, bool sourceEchoAllowed = false)
    {
        var text = Assert.IsType<string>(result);
        Assert.StartsWith("Render failed (file-access-denied", text, StringComparison.Ordinal);
        Assert.DoesNotContain("file-access policy '", text, StringComparison.Ordinal);

        // A quoted source line is numbered, as in "  2 | !include ...".
        var shown = sourceEchoAllowed
            ? string.Join('\n', text.Split('\n').Where(line => !Regex.IsMatch(line, @"^\s*\d+ \| ")))
            : text;
        AssertDisclosesNoPath(shown, scratch);
    }

    /// <summary>
    ///     Asserts a text carries no host absolute path.
    /// </summary>
    /// <param name="text">The result text.</param>
    /// <param name="scratch">The scratch folder whose path must never be disclosed.</param>
    public static void AssertDisclosesNoPath(string text, ScratchDirectory scratch)
    {
        Assert.DoesNotContain(scratch.Path, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(scratch.Path.Replace('\\', '/'), text, StringComparison.OrdinalIgnoreCase);
    }
}
