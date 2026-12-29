namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     Unit tests for the <see cref="PathRule"/> class.
/// </summary>
/// <remarks>
///     <see cref="PathRule.Allows"/> is documented to take a location that has already been
///     resolved, so these tests build candidate locations from the grant's own
///     <see cref="PathRule.Root"/>. That keeps the tests independent of whether the temporary
///     directory itself happens to sit beneath a link on the host platform.
///     <para>
///     A grant carries an <see cref="AccessLevel"/> that is permission only: it decides whether a
///     location may be written as well as read, and never affects containment, which
///     <see cref="PathRule.Allows"/> judges identically at either level.
///     </para>
/// </remarks>
public class PathRuleTests
{
    /// <summary>
    ///     Proves that an unrestricted grant permits an arbitrary location.
    /// </summary>
    [Fact]
    public void PathRule_Allows_UnrestrictedGrant_AnyPath_ReturnsTrue()
    {
        // Arrange: a grant with no location constraint and no denied patterns
        var rule = PathRule.Unrestricted(AccessLevel.ReadOnly);
        var candidate = RealPathResolver.Resolve(Path.Join(Path.GetTempPath(), "anywhere.txt"));

        // Act: test an arbitrary location
        var allowed = rule.Allows(candidate);

        // Assert: no location constraint means the location is permitted
        Assert.Null(rule.Root);
        Assert.True(allowed);
    }

    /// <summary>
    ///     Proves that an unrestricted grant carries the access level it was created with.
    /// </summary>
    [Theory]
    [InlineData(AccessLevel.ReadOnly)]
    [InlineData(AccessLevel.ReadWrite)]
    public void PathRule_Unrestricted_CarriesRequestedAccessLevel(AccessLevel access)
    {
        // Arrange & Act: an unrestricted grant of the requested level
        var rule = PathRule.Unrestricted(access);

        // Assert: the level is carried, and permission never implies a location
        Assert.Equal(access, rule.Access);
        Assert.Null(rule.Root);
    }

    /// <summary>
    ///     Proves that an unrestricted grant still refuses a location matching a denied pattern.
    /// </summary>
    /// <remarks>
    ///     Wide read access is only safe if credential material can still be excluded, so an
    ///     unrestricted grant must remain able to carry denied patterns.
    /// </remarks>
    [Fact]
    public void PathRule_Allows_UnrestrictedGrantWithDenyPattern_MatchingPath_ReturnsFalse()
    {
        // Arrange: an unrestricted grant that nonetheless excludes key material
        var rule = PathRule.Unrestricted(AccessLevel.ReadOnly, ["*.key"]);
        var candidate = RealPathResolver.Resolve(Path.Join(Path.GetTempPath(), "server.key"));

        // Act: test a location matching the denied pattern
        var allowed = rule.Allows(candidate);

        // Assert: the pattern overrides the absence of a location constraint
        Assert.False(allowed);
        Assert.Equal("*.key", Assert.Single(rule.DenyPatterns));
    }

    /// <summary>
    ///     Proves that <see cref="PathRule.ReadOnly"/> grants read-only access and
    ///     <see cref="PathRule.ReadWrite"/> grants read-write access.
    /// </summary>
    [Fact]
    public void PathRule_RootedFactories_CarryTheirAccessLevel()
    {
        // Arrange: one grant from each rooted factory over the same location
        using var fixture = new TempDirectoryFixture();

        // Act: create a read-only and a read-write grant
        var readOnly = PathRule.ReadOnly(fixture.Root);
        var readWrite = PathRule.ReadWrite(fixture.Root);

        // Assert: each carries the level named by the factory that made it
        Assert.Equal(AccessLevel.ReadOnly, readOnly.Access);
        Assert.Equal(AccessLevel.ReadWrite, readWrite.Access);
    }

    /// <summary>
    ///     Proves the access level enumeration declares exactly two levels: read-only and
    ///     read-write.
    /// </summary>
    /// <remarks>
    ///     "There are exactly two levels and no more" is a premise the library reasons from
    ///     rather than a matter of taste. The file family's publication rule rests on it — a grant
    ///     is read-only or read-write, so permission to write always carries permission to read,
    ///     which is why only the writing tools are ever withheld. Adding a write-only level would
    ///     make that documented reasoning false with nothing failing to say so, so the premise is
    ///     pinned here and a third level breaks this test rather than the prose.
    /// </remarks>
    [Fact]
    public void PathRule_AccessLevel_DeclaredLevels_AreExactlyReadOnlyAndReadWrite()
    {
        // Arrange & Act: read the levels the enumeration actually declares
        var levels = Enum.GetValues<AccessLevel>();

        // Assert: exactly two, and exactly these two
        Assert.Equal(2, levels.Length);
        Assert.Contains(AccessLevel.ReadOnly, levels);
        Assert.Contains(AccessLevel.ReadWrite, levels);
    }

    /// <summary>
    ///     Proves that a rooted grant permits a location inside its root, at either access level.
    /// </summary>
    [Fact]
    public void PathRule_Allows_RootedGrant_PathInsideRoot_ReturnsTrue()
    {
        // Arrange: a grant confined to a temporary root
        using var fixture = new TempDirectoryFixture();
        var rule = PathRule.ReadOnly(fixture.Root);
        var candidate = Path.Join(rule.Root!, "nested", "file.txt");

        // Act: test a location beneath the root
        var allowed = rule.Allows(candidate);

        // Assert: contained locations are permitted
        Assert.True(allowed);
    }

    /// <summary>
    ///     Proves that a rooted grant permits the root location itself.
    /// </summary>
    [Fact]
    public void PathRule_Allows_RootedGrant_RootItself_ReturnsTrue()
    {
        // Arrange: a grant confined to a temporary root
        using var fixture = new TempDirectoryFixture();
        var rule = PathRule.ReadWrite(fixture.Root);

        // Act: test the root itself, which a listing operation needs to reach
        var allowed = rule.Allows(rule.Root!);

        // Assert: the root is part of the permitted location, not merely its boundary
        Assert.True(allowed);
    }

    /// <summary>
    ///     Proves that a rooted grant refuses a location outside its root.
    /// </summary>
    [Fact]
    public void PathRule_Allows_RootedGrant_PathOutsideRoot_ReturnsFalse()
    {
        // Arrange: a grant confined to the root, and a location in the sibling directory
        using var fixture = new TempDirectoryFixture();
        var rule = PathRule.ReadOnly(fixture.Root);
        var candidate = RealPathResolver.Resolve(Path.Join(fixture.Outside, "file.txt"));

        // Act: test a location outside the root
        var allowed = rule.Allows(candidate);

        // Assert: locations outside the root are refused
        Assert.False(allowed);
    }

    /// <summary>
    ///     Proves that a sibling location whose name merely starts with the root's name is not
    ///     treated as contained.
    /// </summary>
    /// <remarks>
    ///     Without the trailing separator in the containment test, a root of
    ///     <c>allowed-root</c> would wrongly contain <c>allowed-root-evil</c>.
    /// </remarks>
    [Fact]
    public void PathRule_Allows_RootedGrant_SiblingWithSharedPrefix_ReturnsFalse()
    {
        // Arrange: a grant confined to the root, and a sibling sharing the root's name prefix
        using var fixture = new TempDirectoryFixture();
        var rule = PathRule.ReadOnly(fixture.Root);
        var candidate = rule.Root + "-evil" + Path.DirectorySeparatorChar + "file.txt";

        // Act: test the sibling location
        var allowed = rule.Allows(candidate);

        // Assert: a shared name prefix is not containment
        Assert.False(allowed);
    }

    /// <summary>
    ///     Proves that a denied pattern matching an enclosing directory name refuses the whole
    ///     subtree beneath it.
    /// </summary>
    [Fact]
    public void PathRule_Allows_DenyPatternMatchingDirectorySegment_ReturnsFalse()
    {
        // Arrange: a rooted grant that excludes a repository metadata directory
        using var fixture = new TempDirectoryFixture();
        var rule = PathRule.ReadOnly(fixture.Root, [".git"]);
        var candidate = Path.Join(rule.Root!, ".git", "config");

        // Act: test a location inside the excluded directory
        var allowed = rule.Allows(candidate);

        // Assert: excluding a directory excludes everything within it
        Assert.False(allowed);
    }

    /// <summary>
    ///     Proves that a denied pattern matching a file name refuses that file even inside the
    ///     permitted location.
    /// </summary>
    [Fact]
    public void PathRule_Allows_DenyPatternMatchingFileName_ReturnsFalse()
    {
        // Arrange: a rooted grant that excludes key material by name
        using var fixture = new TempDirectoryFixture();
        var rule = PathRule.ReadWrite(fixture.Root, ["*.key"]);
        var candidate = Path.Join(rule.Root!, "nested", "server.key");

        // Act: test a contained location that matches the denied pattern
        var allowed = rule.Allows(candidate);

        // Assert: the pattern overrides containment
        Assert.False(allowed);
    }

    /// <summary>
    ///     Proves that a root spelled with relative segments still permits its own contents.
    /// </summary>
    /// <remarks>
    ///     Containment is judged between normalized locations, so the root must be normalized
    ///     when the grant is created; otherwise a grant spelled relatively would permit nothing.
    /// </remarks>
    [Fact]
    public void PathRule_Rooted_RootWithRelativeSegments_AllowsContainedPath()
    {
        // Arrange: a grant whose configured root detours through a parent segment
        using var fixture = new TempDirectoryFixture();
        var detour = Path.Join(fixture.Root, "..", "outside");
        var rule = PathRule.ReadOnly(detour);
        var candidate = RealPathResolver.Resolve(Path.Join(fixture.Outside, "file.txt"));

        // Act: test a location inside the grant's normalized root
        var allowed = rule.Allows(candidate);

        // Assert: the grant normalized its root and permits that location's contents
        Assert.Equal(RealPathResolver.Resolve(fixture.Outside), rule.Root);
        Assert.True(allowed);
    }

    /// <summary>
    ///     Proves that a null root is rejected as a programming error.
    /// </summary>
    [Fact]
    public void PathRule_ReadOnly_NullRoot_ThrowsArgumentNullException()
    {
        // Act & Assert: a grant with no location cannot be silently treated as unrestricted
        Assert.Throws<ArgumentNullException>(() => PathRule.ReadOnly(null!));
    }

    /// <summary>
    ///     Proves that an empty root is rejected as a programming error.
    /// </summary>
    [Fact]
    public void PathRule_ReadWrite_EmptyRoot_ThrowsArgumentException()
    {
        // Act & Assert: the empty-string boundary is distinct from the null case
        Assert.Throws<ArgumentException>(() => PathRule.ReadWrite(string.Empty));
    }

    /// <summary>
    ///     Proves that a null denied pattern is rejected as a programming error.
    /// </summary>
    /// <remarks>
    ///     An empty or missing pattern cannot express a meaningful exclusion, so accepting one
    ///     would quietly weaken a grant the caller believed was tightened.
    /// </remarks>
    [Fact]
    public void PathRule_ReadOnly_NullDenyPattern_ThrowsArgumentException()
    {
        // Arrange: a valid root with an invalid pattern list
        using var fixture = new TempDirectoryFixture();

        // Act & Assert: the malformed grant is refused at construction
        Assert.Throws<ArgumentException>(() => PathRule.ReadOnly(fixture.Root, [null!]));
    }

    /// <summary>
    ///     Proves that denied patterns ignore case on every platform, so a protected name stays protected
    ///     whatever case a request or a case-insensitive file system gives it, and a pattern cannot be
    ///     defeated by a differently cased spelling.
    /// </summary>
    /// <param name="pattern">The denied pattern.</param>
    /// <param name="relative">A path beneath the root that the pattern matches in another case.</param>
    [Theory]
    [InlineData("*.pem", "KEY.PEM")]
    [InlineData(".git", ".GIT/config")]
    [InlineData("secret", "nested/SeCrEt/key.txt")]
    public void PathRule_Allows_DenyPatternDiffersInCaseOnly_ReturnsFalse(string pattern, string relative)
    {
        // Arrange: a rooted grant and a candidate whose matching name differs from the pattern in case
        using var fixture = new TempDirectoryFixture();
        var rule = PathRule.ReadOnly(fixture.Root, [pattern]);
        var candidate = Path.Join(rule.Root!, relative.Replace('/', Path.DirectorySeparatorChar));

        // Act: test the location
        var allowed = rule.Allows(candidate);

        // Assert: refused on every platform
        Assert.False(allowed);
    }

    /// <summary>
    ///     Proves that denied patterns are globs: a character set and a single-character wildcard work, a
    ///     star matches a dot name, and a pattern matches whole names only.
    /// </summary>
    /// <param name="pattern">The denied pattern.</param>
    /// <param name="relative">The path beneath the root.</param>
    /// <param name="denied">Whether the path is denied.</param>
    [Theory]
    [InlineData("[ab].txt", "a.txt", true)]
    [InlineData("[ab].txt", "c.txt", false)]
    [InlineData("key?.pem", "key1.pem", true)]
    [InlineData("key?.pem", "key12.pem", false)]
    [InlineData(".env*", ".env.local", true)]
    [InlineData("*.pem", "pem", false)]
    public void PathRule_Allows_DenyPatternIsAGlob_MatchesWholeNames(string pattern, string relative, bool denied)
    {
        // Arrange: a rooted grant with one pattern
        using var fixture = new TempDirectoryFixture();
        var rule = PathRule.ReadOnly(fixture.Root, [pattern]);

        // Act: test the path
        var allowed = rule.Allows(Path.Join(rule.Root!, relative));

        // Assert: denied exactly when the glob matches a name
        Assert.Equal(!denied, allowed);
    }

    /// <summary>
    ///     Proves that a pattern that is not a valid glob is rejected when the rule is created, not when
    ///     it is first used.
    /// </summary>
    [Fact]
    public void PathRule_ReadOnly_InvalidGlobPattern_ThrowsArgumentException()
    {
        // Arrange: a valid root with an unterminated character class
        using var fixture = new TempDirectoryFixture();

        // Act & Assert: the malformed grant is refused at construction
        Assert.Throws<ArgumentException>(() => PathRule.ReadOnly(fixture.Root, ["[abc"]));
    }

    /// <summary>
    ///     Proves that a rooted grant describes its location relative to the working directory, with
    ///     its access level, and never as the host absolute path.
    /// </summary>
    [Fact]
    public void PathRule_Describe_RootedGrant_NamesLocationAndLevel()
    {
        // Arrange: a read-only grant over a folder beneath a working directory
        using var fixture = new TempDirectoryFixture();
        var session = Path.Join(fixture.Root, "session");
        Directory.CreateDirectory(session);
        var rule = PathRule.ReadOnly(session);

        // Act: describe the grant as a denial would
        var description = rule.Describe(Path.GetFullPath(fixture.Root));

        // Assert: the relative location and the access level, and no absolute location
        Assert.Equal("session (read-only)", description);
        Assert.DoesNotContain(fixture.Root, description, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that a grant over the working directory itself is described as <c>.</c>, and one
    ///     beside it by the relative path a model would use to reach it.
    /// </summary>
    [Fact]
    public void PathRule_Describe_WorkingDirectoryAndSibling_AreRelative()
    {
        // Arrange: a working directory and a sibling location, both granted
        using var fixture = new TempDirectoryFixture();
        Directory.CreateDirectory(fixture.Root);
        Directory.CreateDirectory(fixture.Outside);
        var workingDirectory = Path.GetFullPath(fixture.Root);
        var own = PathRule.ReadWrite(fixture.Root);
        var sibling = PathRule.ReadOnly(fixture.Outside);

        // Act: describe both against the working directory
        var ownDescription = own.Describe(workingDirectory);
        var siblingDescription = sibling.Describe(workingDirectory);

        // Assert: "." for the working directory, a forward-slash relative path for the sibling
        Assert.Equal(". (read-write)", ownDescription);
        Assert.Equal("../outside (read-only)", siblingDescription);
    }

    /// <summary>
    ///     Proves that a grant on another volume, which has no relative spelling, is described by
    ///     its absolute location so the map stays complete.
    /// </summary>
    [Fact]
    public void PathRule_Describe_RootOnAnotherVolume_IsAbsolute()
    {
        // Only a platform with drive letters has a location with no relative spelling.
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Volumes without a relative path exist only on Windows.");

        // Arrange: a working directory on one drive and a grant on another
        var rule = PathRule.ReadOnly(@"Z:\data");

        // Act: describe the grant against a working directory on a different drive
        var description = rule.Describe(@"Y:\work");

        // Assert: the absolute location, because there is no other way to name it
        Assert.Equal(@"Z:\data (read-only)", description);
    }

    /// <summary>
    ///     Proves that an unrestricted grant describes itself as "anywhere" with its level.
    /// </summary>
    [Fact]
    public void PathRule_Describe_UnrestrictedGrant_SaysAnywhere()
    {
        // Arrange: an unrestricted read-write grant
        var rule = PathRule.Unrestricted(AccessLevel.ReadWrite);

        // Act: describe the grant as a denial would
        var description = rule.Describe(Path.GetTempPath());

        // Assert: an unrestricted grant names no location and states its level
        Assert.Equal("anywhere (read-write)", description);
    }
}
