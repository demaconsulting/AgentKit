using DemaConsulting.FileScope;

namespace DemaConsulting.AgentKit.Tests.Shared;

/// <summary>
///     Creates the links a containment test needs inside a <see cref="ScratchDirectory"/>: a link to a
///     folder, a symbolic link to a file and a hard link.
/// </summary>
/// <remarks>
///     <para>
///     <b>A link the machine cannot create skips the test, unless the run requires it.</b> A symbolic
///     link on Windows needs Developer Mode or an administrator, so a developer machine without either
///     cannot create one, and a test that failed there would block local work. A skipped test in CI
///     gives no evidence, so the CI build sets <c>FILESCOPE_REQUIRE_LINKS=1</c>, and then a link that
///     cannot be created fails the test instead (<see cref="ScratchDirectory.RequireLink"/>).
///     </para>
///     <para>
///     <b>The folder link is a junction on Windows</b>, which needs no privilege and is the same kind
///     of reparse point an attacker would use, and a symbolic link elsewhere.
///     </para>
///     <para>
///     Linked into each test project that needs it rather than referenced, so no test assembly
///     depends on another.
///     </para>
/// </remarks>
internal static class LinkFixture
{
    /// <summary>
    ///     Gets the kind of folder link this platform creates without privilege.
    /// </summary>
    public static LinkKind FolderLinkKind =>
        OperatingSystem.IsWindows() ? LinkKind.Junction : LinkKind.SymbolicLinkFolder;

    /// <summary>
    ///     Creates a link to a folder: a junction on Windows, a symbolic link elsewhere.
    /// </summary>
    /// <param name="scratch">The scratch folder both paths are relative to.</param>
    /// <param name="linkRelative">The link to create, relative to the scratch folder.</param>
    /// <param name="targetRelative">The existing folder it points at, relative to the scratch folder.</param>
    /// <returns>The full path of the link.</returns>
    public static string CreateFolderLink(ScratchDirectory scratch, string linkRelative, string targetRelative)
    {
        return Create(scratch, FolderLinkKind, linkRelative, targetRelative);
    }

    /// <summary>
    ///     Creates a symbolic link to a file; skips the test where the machine cannot.
    /// </summary>
    /// <param name="scratch">The scratch folder both paths are relative to.</param>
    /// <param name="linkRelative">The link to create, relative to the scratch folder.</param>
    /// <param name="targetRelative">The existing file it points at, relative to the scratch folder.</param>
    /// <returns>The full path of the link.</returns>
    public static string CreateFileLink(ScratchDirectory scratch, string linkRelative, string targetRelative)
    {
        return Create(scratch, LinkKind.SymbolicLinkFile, linkRelative, targetRelative);
    }

    /// <summary>
    ///     Creates a second name (a hard link) for an existing file.
    /// </summary>
    /// <param name="scratch">The scratch folder both paths are relative to.</param>
    /// <param name="linkRelative">The new name to create, relative to the scratch folder.</param>
    /// <param name="targetRelative">The existing file, relative to the scratch folder.</param>
    /// <returns>The full path of the new name.</returns>
    public static string CreateHardLink(ScratchDirectory scratch, string linkRelative, string targetRelative)
    {
        return Create(scratch, LinkKind.HardLink, linkRelative, targetRelative);
    }

    /// <summary>
    ///     Creates one link, skipping the test when the machine cannot and the run does not require it.
    /// </summary>
    /// <param name="scratch">The scratch folder both paths are relative to.</param>
    /// <param name="kind">The kind of link.</param>
    /// <param name="linkRelative">The link to create.</param>
    /// <param name="targetRelative">The existing target.</param>
    /// <returns>The full path of the link.</returns>
    private static string Create(ScratchDirectory scratch, LinkKind kind, string linkRelative, string targetRelative)
    {
        try
        {
            scratch.RequireLink(kind);
        }
        catch (LinkUnavailableException exception)
        {
            Assert.Skip(exception.Message);
        }

        if (!scratch.TryCreateLink(kind, linkRelative, targetRelative, out var fullLinkPath, out var reason))
        {
            Assert.Fail($"The {kind} '{linkRelative}' could not be created: {reason}");
        }

        return fullLinkPath;
    }
}
