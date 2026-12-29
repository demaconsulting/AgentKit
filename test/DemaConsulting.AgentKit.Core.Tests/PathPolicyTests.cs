using DemaConsulting.FileScope;

namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     Unit tests for the <see cref="PathPolicy"/> class.
/// </summary>
/// <remarks>
///     <para>
///     A policy separates two orthogonal ideas: the single <see cref="PathPolicy.WorkingDirectory"/>
///     a relative path anchors to, and zero-or-more <see cref="PathPolicy.Grants"/> that permit
///     locations. These tests state paths the way a model states them — a bare file name, a nested
///     relative name, a placeholder, and no path at all — because those spellings are how a request
///     actually arrives. A suite that only ever passed fixture-absolute paths from a granted root let
///     the library ship unusable by a real agent while 768 tests and four reviews passed; the
///     scenarios below deliberately send the bare relative forms a model sends.
///     </para>
///     <para>
///     Where the scenario is about containment, request paths are built from a grant's resolved root
///     so the tests describe what a caller holds after resolution, and so a host whose temporary
///     directory is spelled differently from the path handed in does not perturb the expectations.
///     </para>
/// </remarks>
[Collection("ProcessEnvironment")]
public class PathPolicyTests
{
    // ---------------------------------------------------------------------------------------------
    // Containment (regression): the normalization and deny logic are unchanged.
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    ///     Proves that a path which passes a naive string prefix check is still refused once it
    ///     is normalized.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_NaivePrefixCheckWouldPass_StillDenied()
    {
        // Arrange: a request whose text starts inside the root but whose location is not
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(fixture.Outside, "secret.txt", "outside-content");
        var policy = CreateRootedPolicy(fixture.Root);
        var requested = Path.Join(
            policy.WorkingDirectory,
            "sub",
            "..",
            "..",
            "outside",
            "secret.txt");

        // Act: evaluate the naive check and the real policy decision
        var naiveCheckPasses = requested.StartsWith(
            policy.WorkingDirectory + Path.DirectorySeparatorChar,
            StringComparison.Ordinal);
        var permitted = policy.TryResolveRead(requested, out _, out _);

        // Assert: the naive check is satisfied and the policy refuses anyway
        Assert.True(naiveCheckPasses);
        Assert.False(permitted);
    }

    /// <summary>
    ///     Proves that a relative path climbing out of the working directory is refused.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_RelativeParentTraversal_ReturnsDenial()
    {
        // Arrange: a secret in the sibling directory outside the working directory
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(fixture.Outside, "secret.txt", "outside-content");
        var policy = CreateRootedPolicy(fixture.Root);

        // Act: climb out of the working directory with a relative path
        var permitted = policy.TryResolveRead("../outside/secret.txt", out var realPath, out var denial);

        // Assert: refused, with no location handed back
        Assert.False(permitted);
        Assert.Null(realPath);
        Assert.NotNull(denial);
    }

    /// <summary>
    ///     Proves that a permitted path is reported together with its real location.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_PermittedPath_ReturnsRealPath()
    {
        // Arrange: a policy confined to the root, and an ordinary file inside it
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(fixture.Root, "notes.txt", "inside-content");
        var policy = CreateRootedPolicy(fixture.Root);
        var requested = Path.Join(policy.WorkingDirectory, "notes.txt");

        // Act: resolve a contained path
        var permitted = policy.TryResolveRead(requested, out var realPath, out var denialMessage);

        // Assert: the caller receives the real location and no denial
        Assert.True(permitted);
        Assert.Null(denialMessage);
        Assert.Equal("inside-content", File.ReadAllText(realPath!));
    }

    /// <summary>
    ///     Proves that a refused path produces a returned denial rather than an exception.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_DeniedPath_ReturnsFalseWithoutThrowing()
    {
        // Arrange: a policy confined to the root, and a location outside it
        using var fixture = new TempDirectoryFixture();
        var policy = CreateRootedPolicy(fixture.Root);
        var requested = Path.Join(fixture.Outside, "elsewhere.txt");

        // Act: resolve a path outside the permitted location
        var permitted = policy.TryResolveRead(requested, out var realPath, out var denialMessage);

        // Assert: refusal is reported by the return value, with a reason
        Assert.False(permitted);
        Assert.Null(realPath);
        Assert.NotEmpty(denialMessage!);
    }

    /// <summary>
    ///     Proves that a path whose real location cannot be determined is refused rather than allowed
    ///     to throw.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_MalformedPath_ReturnsDenial()
    {
        // Arrange: a policy confined to the root, and a path no platform can resolve
        using var fixture = new TempDirectoryFixture();
        var policy = CreateRootedPolicy(fixture.Root);
        const string malformed = "a\0b";

        // Act: resolve the malformed path
        var permitted = policy.TryResolveRead(malformed, out var realPath, out var denialMessage);

        // Assert: the request is refused, with no exception escaping
        Assert.False(permitted);
        Assert.Null(realPath);
        Assert.NotNull(denialMessage);
    }

    // ---------------------------------------------------------------------------------------------
    // Working directory + grant combinations (the agent's viewpoint).
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    ///     Proves that a working directory granted read-write reads, writes, and lists relative
    ///     paths, and reports them in the relative dialect.
    /// </summary>
    [Fact]
    public void PathPolicy_WorkingDirectoryGrantedReadWrite_RelativeRequestsSucceed()
    {
        // Arrange: the one common shape — the working directory is also a read-write grant
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(fixture.Root, "notes.txt", "inside-content");
        var policy = CreateRootedPolicy(fixture.Root);

        // Act: read a bare name, write a bare name, and ask whether output would be relative
        var read = policy.TryResolveRead("notes.txt", out var readPath, out _);
        var write = policy.TryResolveWrite("new-file.txt", out var writePath, out _);
        var relative = policy.EmitRelative(readPath!, "notes.txt");

        // Assert: both succeed beneath the anchor, and the dialect is relative
        Assert.True(read);
        Assert.Equal("inside-content", File.ReadAllText(readPath!));
        Assert.True(write);
        Assert.Equal(Path.Join(policy.WorkingDirectory, "new-file.txt"), writePath);
        Assert.True(relative);
    }

    /// <summary>
    ///     Proves that a working directory granted read-only reads and lists relative paths but
    ///     refuses a relative write, enumerating the location as read-only.
    /// </summary>
    [Fact]
    public void PathPolicy_WorkingDirectoryGrantedReadOnly_RelativeWriteDenied()
    {
        // Arrange: the working directory is granted, but read-only
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(fixture.Root, "notes.txt", "inside-content");
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Root)]);

        // Act: read a bare name, then attempt to write one
        var read = policy.TryResolveRead("notes.txt", out _, out _);
        var write = policy.TryResolveWrite("notes.txt", out var writePath, out var denial);

        // Assert: reads succeed; writes are refused with the read-only location enumerated
        Assert.True(read);
        Assert.False(write);
        Assert.Null(writePath);
        Assert.Contains("(read-only)", denial, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that a working directory granted nothing resolves a relative path against itself
    ///     and then denies it, stating that no location is permitted.
    /// </summary>
    /// <remarks>
    ///     This is the app-folder anchor case: the working directory is a coherent relative anchor
    ///     even though it grants nothing. A bare name resolves against it correctly and is then
    ///     correctly denied, and the denial names what is permitted — here, nothing.
    /// </remarks>
    [Fact]
    public void PathPolicy_WorkingDirectoryGrantedNothing_RelativeReadDenied_NamesNoLocations()
    {
        // Arrange: an anchor with an empty grant set
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(fixture.Root, "notes.txt", "inside-content");
        var policy = new PathPolicy(fixture.Root, []);

        // Act: ask for a file that really is beneath the anchor
        var permitted = policy.TryResolveRead("notes.txt", out var realPath, out var denial);

        // Assert: refused, and the denial says plainly that nothing is permitted
        Assert.False(permitted);
        Assert.Null(realPath);
        Assert.Contains("No locations are permitted.", denial, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that an ungranted working directory with grants elsewhere denies a relative path
    ///     and enumerates the granted locations.
    /// </summary>
    [Fact]
    public void PathPolicy_UngrantedWorkingDirectory_RelativeReadDenied_EnumeratesElsewhere()
    {
        // Arrange: anchor at Root (ungranted); grant Outside instead
        using var fixture = new TempDirectoryFixture();
        var outsideReal = RealPathResolver.Resolve(fixture.Outside);
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Outside)]);

        // Act: a bare name resolves under the ungranted anchor and is denied
        var permitted = policy.TryResolveRead("notes.txt", out _, out var denial);

        // Assert: the denial enumerates the location that IS permitted, relative to the anchor
        Assert.False(permitted);
        Assert.Contains("  - ../outside (read-only)", denial, StringComparison.Ordinal);
        Assert.DoesNotContain(outsideReal, denial, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------
    // Multiple grants and a cross-location task.
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    ///     Proves that two grants of different levels each govern their own location: a cross-location
    ///     task reads the read-only location and writes the read-write one.
    /// </summary>
    [Fact]
    public void PathPolicy_TwoGrants_CrossLocationTask_ReadOnlyReadsAndReadWriteWrites()
    {
        // Arrange: work is read-only, session is read-write, anchored at work
        using var fixture = new TempDirectoryFixture();
        var work = Path.Join(fixture.Root, "work");
        var session = Path.Join(fixture.Root, "session");
        TempDirectoryFixture.WriteFile(work, "input.txt", "source");
        Directory.CreateDirectory(session);
        var policy = new PathPolicy(
            work,
            [PathRule.ReadOnly(work), PathRule.ReadWrite(session)]);

        var workFile = Path.Join(RealPathResolver.Resolve(work), "input.txt");
        var sessionFile = Path.Join(RealPathResolver.Resolve(session), "summary.txt");

        // Act: read from work, write to session, and try to write into read-only work
        var readWork = policy.TryResolveRead(workFile, out _, out _);
        var writeSession = policy.TryResolveWrite(sessionFile, out _, out _);
        var writeWork = policy.TryResolveWrite(workFile, out _, out var workDenial);

        // Assert: read-only reads, read-write writes, and a write into read-only work is refused
        Assert.True(readWork);
        Assert.True(writeSession);
        Assert.False(writeWork);
        Assert.Contains("(read-only)", workDenial, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that a write into a file inside a granted read-only location is headlined as a
    ///     permission fact, not as a location fact.
    /// </summary>
    /// <remarks>
    ///     The grant list beneath a denial already carries <c>(read-only)</c>, but a headline of
    ///     "outside every permitted location" contradicts it about a path that is squarely inside
    ///     one. The headline is what the model reads first, so it is asserted here.
    /// </remarks>
    [Fact]
    public void PathPolicy_TryResolveWrite_InsideReadOnlyGrant_DenialHeadlineNamesThePermission()
    {
        // Arrange: a single read-only grant over the anchor
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(fixture.Root, "input.txt", "source");
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Root)]);
        var requested = Path.Join(RealPathResolver.Resolve(fixture.Root), "input.txt");

        // Act: write to a file that lies inside the permitted location
        var permitted = policy.TryResolveWrite(requested, out _, out var denial);

        // Assert: the headline states the permission fact, not a location that would be untrue
        Assert.False(permitted);
        Assert.StartsWith(
            "Denied: inside a permitted location, but no grant there permits this access.",
            denial,
            StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that a location readable through a read-only grant is not thereby writable, while a
    ///     wider read grant still authorizes the read.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveWrite_ReadableButNotWritablePath_ReturnsDenial()
    {
        // Arrange: reads are wide (a read-only grant over the whole fixture), writes confined to the root
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(
            fixture.Root,
            [PathRule.ReadOnly(Path.GetDirectoryName(fixture.Root)!), PathRule.ReadWrite(fixture.Root)]);
        var requested = TempDirectoryFixture.WriteFile(fixture.Outside, "readable.txt", "content");

        // Act: read and then attempt to write the same outside location
        var readPermitted = policy.TryResolveRead(requested, out _, out _);
        var writePermitted = policy.TryResolveWrite(requested, out _, out var denialMessage);

        // Assert: readable does not imply writable
        Assert.True(readPermitted);
        Assert.False(writePermitted);
        Assert.NotNull(denialMessage);
    }

    // ---------------------------------------------------------------------------------------------
    // Constructor guards.
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    ///     Proves that a missing working directory is a programming error, not a guessed default.
    /// </summary>
    /// <param name="workingDirectory">The absent spelling of the working directory.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void PathPolicy_Constructor_MissingWorkingDirectory_ThrowsArgumentException(
        string? workingDirectory)
    {
        // Act & Assert: the library will not anchor relative paths at a value nobody supplied
        Assert.ThrowsAny<ArgumentException>(
            () => PathPolicy.Unrestricted(workingDirectory!, AccessLevel.ReadWrite));
    }

    /// <summary>
    ///     Proves that a null grant collection is rejected.
    /// </summary>
    [Fact]
    public void PathPolicy_Constructor_NullGrants_ThrowsArgumentNullException()
    {
        // Act & Assert: a null grant set is a programming error
        using var fixture = new TempDirectoryFixture();
        Assert.Throws<ArgumentNullException>(() => new PathPolicy(fixture.Root, null!));
    }

    /// <summary>
    ///     Proves that a null grant within the collection is rejected.
    /// </summary>
    [Fact]
    public void PathPolicy_Constructor_NullGrantEntry_ThrowsArgumentNullException()
    {
        // Act & Assert: a half-built grant set cannot be used
        using var fixture = new TempDirectoryFixture();
        Assert.Throws<ArgumentNullException>(
            () => new PathPolicy(fixture.Root, [null!]));
    }

    /// <summary>
    ///     Proves that an empty grant set is a valid, fully-confined policy that permits nothing.
    /// </summary>
    [Fact]
    public void PathPolicy_Constructor_EmptyGrants_IsValidAndPermitsNothing()
    {
        // Arrange & Act: a policy that grants nothing
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, []);

        // Assert: it constructs, exposes its anchor, and refuses even its own anchor
        Assert.Empty(policy.Grants);
        Assert.False(policy.TryResolveRead(null, out _, out _));
    }

    /// <summary>
    ///     Proves that a policy created without explicit ceilings carries the library's documented
    ///     ones by reference.
    /// </summary>
    [Fact]
    public void PathPolicy_Constructor_NoLimits_UsesDefaultLimits()
    {
        // Arrange & Act: construct a policy without stating any ceilings
        using var fixture = new TempDirectoryFixture();
        var policy = PathPolicy.Unrestricted(fixture.Root, AccessLevel.ReadWrite);

        // Assert: the shared default instance, not a copy of it
        Assert.Same(ToolLimits.Default, policy.Limits);
    }

    /// <summary>
    ///     Proves that a policy exposes the ceilings the host supplied.
    /// </summary>
    [Fact]
    public void PathPolicy_Constructor_CustomLimits_ExposesSuppliedLimits()
    {
        // Arrange: a host that tightens the binary-content ceiling
        using var fixture = new TempDirectoryFixture();
        var limits = new ToolLimits(maxBinaryBytes: 1024);

        // Act: construct a policy carrying those ceilings
        var policy = PathPolicy.Unrestricted(
            fixture.Root, AccessLevel.ReadWrite, limits: limits);

        // Assert: the tools this policy governs observe the host's budget
        Assert.Same(limits, policy.Limits);
    }

    /// <summary>
    ///     Proves that a policy cannot be created with a missing set of ceilings.
    /// </summary>
    [Fact]
    public void PathPolicy_Constructor_NullLimits_ThrowsArgumentNullException()
    {
        // Act & Assert: ceilings are required whenever they are stated explicitly
        using var fixture = new TempDirectoryFixture();
        Assert.Throws<ArgumentNullException>(
            () => new PathPolicy(fixture.Root, [PathRule.ReadWrite(fixture.Root)], null!));
    }

    /// <summary>
    ///     Proves that a working directory spelled with relative segments is held normalized.
    /// </summary>
    [Fact]
    public void PathPolicy_WorkingDirectory_SpelledWithRelativeSegments_IsReportedNormalized()
    {
        // Arrange: an anchor spelled through a redundant parent-directory detour
        using var fixture = new TempDirectoryFixture();
        var detour = Path.Join(fixture.Root, "..", "root");

        // Act: name the detour as the working directory
        var policy = new PathPolicy(detour, [PathRule.ReadWrite(detour)]);

        // Assert: the normalized location is what the policy holds
        Assert.Equal(RealPathResolver.Resolve(fixture.Root), policy.WorkingDirectory);
    }

    // ---------------------------------------------------------------------------------------------
    // Relative addressing (the paths a model actually sends).
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    ///     Proves that a name prefixed with the current-directory token resolves beneath the anchor.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_DotSlashFileName_ResolvesBeneathTheAnchor()
    {
        // Arrange: a working directory holding one file
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(fixture.Root, "notes.txt", "inside-content");
        var policy = CreateRootedPolicy(fixture.Root);

        // Act: ask for the file with the leading current-directory token a model often adds
        var permitted = policy.TryResolveRead("./notes.txt", out var realPath, out _);

        // Assert: the same file the bare name reaches
        Assert.True(permitted);
        Assert.Equal("inside-content", File.ReadAllText(realPath!));
    }

    /// <summary>
    ///     Proves that a nested relative path resolves beneath the anchor.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_NestedRelativePath_ResolvesBeneathTheAnchor()
    {
        // Arrange: a file one level below the working directory
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(Path.Join(fixture.Root, "sub"), "child.txt", "nested");
        var policy = CreateRootedPolicy(fixture.Root);

        // Act: ask for it the way a model writes a nested path
        var permitted = policy.TryResolveRead("sub/child.txt", out var realPath, out _);

        // Assert: the nested file, reached from the working directory
        Assert.True(permitted);
        Assert.Equal("nested", File.ReadAllText(realPath!));
    }

    /// <summary>
    ///     Proves that a relative path is not measured from the process working directory.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_RelativePath_IsNotResolvedAgainstTheProcessDirectory()
    {
        // Arrange: a working directory that is deliberately not the process working directory
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(fixture.Root, "notes.txt", "inside-content");
        var policy = CreateRootedPolicy(fixture.Root);

        // Act: ask for the file by name alone
        policy.TryResolveRead("notes.txt", out var realPath, out _);

        // Assert: the working directory supplied the location, not wherever this process started
        Assert.NotNull(realPath);
        Assert.StartsWith(policy.WorkingDirectory, realPath, StringComparison.Ordinal);
        Assert.NotEqual(Path.Join(Environment.CurrentDirectory, "notes.txt"), realPath);
    }

    /// <summary>
    ///     Proves that an absolute path inside the working directory remains expressible.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_AbsolutePathInsideRoot_ReturnsRealPath()
    {
        // Arrange: a working directory holding one file, addressed absolutely
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(fixture.Root, "notes.txt", "inside-content");
        var policy = CreateRootedPolicy(fixture.Root);
        var requested = Path.Join(policy.WorkingDirectory, "notes.txt");

        // Act: ask for the file by its absolute location
        var permitted = policy.TryResolveRead(requested, out var realPath, out _);

        // Assert: permitted, and the same file the bare name reaches
        Assert.True(permitted);
        Assert.Equal("inside-content", File.ReadAllText(realPath!));
    }

    /// <summary>
    ///     Proves that an absolute path outside the working directory is refused.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_AbsolutePathOutsideRoot_ReturnsDenial()
    {
        // Arrange: a file in the sibling directory outside the working directory
        using var fixture = new TempDirectoryFixture();
        var requested = TempDirectoryFixture.WriteFile(fixture.Outside, "secret.txt", "outside");
        var policy = CreateRootedPolicy(fixture.Root);

        // Act: ask for it by its absolute location
        var permitted = policy.TryResolveRead(requested, out _, out var denialMessage);

        // Assert: containment is unchanged by the anchor
        Assert.False(permitted);
        Assert.NotNull(denialMessage);
    }

    /// <summary>
    ///     Proves that an omitted path denotes the working directory itself rather than raising an
    ///     error.
    /// </summary>
    /// <param name="path">The spelling of "no path" the caller supplied.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void PathPolicy_TryResolveRead_OmittedPath_ResolvesToTheAnchor(string? path)
    {
        // Arrange: a working directory a model has not yet named
        using var fixture = new TempDirectoryFixture();
        var policy = CreateRootedPolicy(fixture.Root);

        // Act: resolve the omitted request
        var permitted = policy.TryResolveRead(path, out var realPath, out _);

        // Assert: the working directory itself, with no exception escaping
        Assert.True(permitted);
        Assert.Equal(policy.WorkingDirectory, realPath);
    }

    /// <summary>
    ///     Proves that the literal words a model sends for "no path" denote the working directory.
    /// </summary>
    /// <param name="path">The placeholder spelling the caller supplied.</param>
    [Theory]
    [InlineData("None")]
    [InlineData("null")]
    [InlineData("NONE")]
    public void PathPolicy_TryResolveRead_PlaceholderPath_ResolvesToTheAnchor(string path)
    {
        // Arrange: a working directory a model has not yet named
        using var fixture = new TempDirectoryFixture();
        var policy = CreateRootedPolicy(fixture.Root);

        // Act: resolve the placeholder request
        var permitted = policy.TryResolveRead(path, out var realPath, out _);

        // Assert: the working directory itself, exactly as an omitted argument produces
        Assert.True(permitted);
        Assert.Equal(policy.WorkingDirectory, realPath);
    }

    /// <summary>
    ///     Proves that a bare file name resolves beneath the anchor for writing too.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveWrite_BareFileName_ResolvesBeneathTheAnchor()
    {
        // Arrange: a working directory and a file that does not exist yet
        using var fixture = new TempDirectoryFixture();
        var policy = CreateRootedPolicy(fixture.Root);

        // Act: ask to write the file by name alone
        var permitted = policy.TryResolveWrite("new-file.txt", out var realPath, out _);

        // Assert: the location beneath the working directory the caller may create
        Assert.True(permitted);
        Assert.Equal(Path.Join(policy.WorkingDirectory, "new-file.txt"), realPath);
    }

    // ---------------------------------------------------------------------------------------------
    // Dialect mirroring (EmitRelative) and discovery roots.
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    ///     Proves the dialect rule: relative-eligible in and within the granted anchor emits relative;
    ///     absolute in, or a result outside the anchor, or an ungranted anchor emits absolute.
    /// </summary>
    [Fact]
    public void PathPolicy_EmitRelative_MirrorsTheCallerAndTheResultLocation()
    {
        // Arrange: a granted anchor and a result inside it, plus one outside it
        using var fixture = new TempDirectoryFixture();
        var policy = CreateRootedPolicy(fixture.Root);
        var inside = Path.Join(policy.WorkingDirectory, "notes.txt");
        var outside = RealPathResolver.Resolve(Path.Join(fixture.Outside, "x.txt"));

        // Act & Assert: relative in, within anchor -> relative
        Assert.True(policy.EmitRelative(inside, "notes.txt"));

        // Absolute in -> absolute, even for a result within the anchor
        Assert.False(policy.EmitRelative(inside, inside));

        // Discovery (no path) establishes the dialect; a granted anchor makes it relative
        Assert.True(policy.EmitRelative(policy.WorkingDirectory, null));

        // A result outside the anchor cannot be named relatively
        Assert.False(policy.EmitRelative(outside, "notes.txt"));
    }

    /// <summary>
    ///     Proves that an ungranted working directory establishes the absolute dialect even for a
    ///     discovery request.
    /// </summary>
    [Fact]
    public void PathPolicy_EmitRelative_UngrantedAnchor_IsAlwaysAbsolute()
    {
        // Arrange: the anchor is not among the grants
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Outside)]);

        // Act & Assert: nothing is relative-eligible when the anchor is ungranted
        Assert.False(policy.WorkingDirectoryIsGranted);
        Assert.False(policy.EmitRelative(policy.WorkingDirectory, null));
    }

    /// <summary>
    ///     Proves that discovery roots list one location per grant, and that a level-1 policy, which has
    ///     no roots, lists the working directory instead.
    /// </summary>
    [Fact]
    public void PathPolicy_DiscoveryRoots_ListOneLocationPerGrant()
    {
        // Arrange: a rooted policy with two grants, and a level-1 policy
        using var fixture = new TempDirectoryFixture();
        var rooted = new PathPolicy(
            fixture.Root,
            [PathRule.ReadWrite(fixture.Root), PathRule.ReadOnly(fixture.Outside)]);
        var unrestricted = PathPolicy.Unrestricted(fixture.Root, AccessLevel.ReadOnly);

        // Act: enumerate the discovery roots of each
        var rootedRoots = rooted.DiscoveryRoots();
        var unrestrictedRoots = unrestricted.DiscoveryRoots();

        // Assert: one location per rooted grant, and the anchor standing in for the unrestricted one
        Assert.Contains(RealPathResolver.Resolve(fixture.Root), rootedRoots);
        Assert.Contains(RealPathResolver.Resolve(fixture.Outside), rootedRoots);
        Assert.Equal([unrestricted.WorkingDirectory], unrestrictedRoots);
    }

    // ---------------------------------------------------------------------------------------------
    // The last-segment grant alias.
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    ///     Proves that a bare segment equal to one grant's final folder name resolves to that grant.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_LastSegmentAlias_ResolvesToTheGrant()
    {
        // Arrange: anchor at Root (ungranted); grant Outside, whose final segment is "outside"
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(fixture.Outside, "file.txt", "content");
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Outside)]);

        // Act: name the grant by its final folder name alone
        var permitted = policy.TryResolveRead("outside", out var realPath, out _);

        // Assert: the alias resolves to the granted location, not to Root\outside
        Assert.True(permitted);
        Assert.Equal(RealPathResolver.Resolve(fixture.Outside), realPath);
    }

    /// <summary>
    ///     Proves that a bare segment matching two grants is not aliased, and the denial enumerates
    ///     both same-named locations.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_AmbiguousAlias_IsNotAliased_EnumeratesBoth()
    {
        // Arrange: two grants whose final segment is the same word "shared", neither of which is
        // the anchor-relative interpretation of the input (so the fallthrough is genuinely denied)
        using var fixture = new TempDirectoryFixture();
        var firstShared = Path.Join(fixture.Outside, "a", "shared");
        var secondShared = Path.Join(fixture.Outside, "b", "shared");
        Directory.CreateDirectory(firstShared);
        Directory.CreateDirectory(secondShared);
        var policy = new PathPolicy(
            fixture.Root,
            [PathRule.ReadOnly(firstShared), PathRule.ReadOnly(secondShared)]);

        // Act: name the ambiguous segment; it must not silently pick one
        var permitted = policy.TryResolveRead("shared", out var realPath, out var denial);

        // Assert: denied (it resolved under the anchor, Root\shared is not granted itself), and
        // both same-named locations are named, relative to the anchor, so the model can address one
        Assert.False(permitted);
        Assert.Null(realPath);
        Assert.Contains("  - ../outside/a/shared (read-only)", denial, StringComparison.Ordinal);
        Assert.Contains("  - ../outside/b/shared (read-only)", denial, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that a bare segment naming a real subfolder of the working directory resolves to
    ///     that subfolder, even when a different granted location has the same final folder name.
    ///     The working-directory interpretation is the documented mechanism and wins; the alias is
    ///     only a fallback.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_WorkingDirectorySubfolderShadowsSameNamedGrant()
    {
        // Arrange: the working directory contains a real "docs" subfolder, AND a second granted
        // location also ends in "docs". The model asks for "docs" meaning its own subfolder.
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(Path.Join(fixture.Root, "docs"), "a.txt", "inside");
        TempDirectoryFixture.WriteFile(Path.Join(fixture.Outside, "docs"), "b.txt", "elsewhere");
        var policy = new PathPolicy(
            fixture.Root,
            [PathRule.ReadOnly(fixture.Root), PathRule.ReadOnly(Path.Join(fixture.Outside, "docs"))]);

        // Act: name the bare segment "docs"
        var permitted = policy.TryResolveRead("docs", out var realPath, out _);

        // Assert: the working-directory subfolder wins over the same-named grant
        Assert.True(permitted);
        Assert.Equal(RealPathResolver.Resolve(Path.Join(fixture.Root, "docs")), realPath);
    }

    /// <summary>
    ///     Proves that the alias still fires as a fallback when the working-directory interpretation
    ///     of a bare segment does not name an existing path (the original ergonomic case, e.g.
    ///     <c>file_list("work")</c> with no <c>work</c> subfolder under the working directory).
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_BareSegmentNotUnderWorkingDirectory_FallsBackToAlias()
    {
        // Arrange: the working directory has no "work" subfolder; a granted location ends in "work"
        using var fixture = new TempDirectoryFixture();
        var grantedWork = Path.Join(fixture.Outside, "work");
        TempDirectoryFixture.WriteFile(grantedWork, "input.txt", "source");
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(grantedWork)]);

        // Act: name the grant by its final folder name alone
        var permitted = policy.TryResolveRead("work", out var realPath, out _);

        // Assert: with no Root\work to interpret against, the alias resolves to the granted location
        Assert.True(permitted);
        Assert.Equal(RealPathResolver.Resolve(grantedWork), realPath);
    }

    /// <summary>
    ///     Proves that a bare segment naming a real subfolder of the working directory that matches
    ///     no grant uses the working-directory interpretation rather than any alias, and is judged
    ///     against the containing grant.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_BareSegmentUnderWorkingDirectory_UsesWorkingDirectoryNotAlias()
    {
        // Arrange: the working directory (itself granted) contains a real "notes" subfolder; no
        // grant ends in "notes"
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(Path.Join(fixture.Root, "notes"), "n.txt", "inside");
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Root)]);

        // Act: name the bare segment "notes"
        var permitted = policy.TryResolveRead("notes", out var realPath, out _);

        // Assert: it resolves to Root\notes, within the Root grant
        Assert.True(permitted);
        Assert.Equal(RealPathResolver.Resolve(Path.Join(fixture.Root, "notes")), realPath);
    }

    /// <summary>
    ///     Proves that a relative request containing a separator is never aliased even when its
    ///     final segment matches a grant: the separator disqualifies the alias and the request is
    ///     joined to the working directory.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_NonBareRelativeSameNameAsGrant_IsNotAliased()
    {
        // Arrange: a granted location ends in "shared"; the request "sub/shared" contains a
        // separator and must be joined to the working directory, not aliased
        using var fixture = new TempDirectoryFixture();
        var grantedShared = Path.Join(fixture.Outside, "shared");
        TempDirectoryFixture.WriteFile(grantedShared, "s.txt", "elsewhere");
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(grantedShared)]);

        // Act: a non-bare relative request whose final segment matches the grant
        var permitted = policy.TryResolveRead(
            "sub" + Path.DirectorySeparatorChar + "shared", out var realPath, out var denial);

        // Assert: it is joined to the working directory (Root\sub\shared), not aliased to the
        // granted location, and is therefore denied
        Assert.False(permitted);
        Assert.Null(realPath);
        Assert.NotNull(denial);
    }

    // ---------------------------------------------------------------------------------------------
    // Denial construction (echo, interpretation, enumeration).
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    ///     Proves that a relative denial echoes the input, states the interpretation, and enumerates
    ///     the permitted locations with their access levels.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_RelativeDenial_EchoesInterpretsAndEnumerates()
    {
        // Arrange: a granted read-only anchor, and a request that climbs out of it
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Root)]);

        // Act: a relative request that escapes the anchor
        policy.TryResolveRead("../outside/secret.txt", out _, out var denial);

        // Assert: (a) the input is echoed verbatim
        Assert.NotNull(denial);
        Assert.Contains("Requested: \"../outside/secret.txt\"", denial, StringComparison.Ordinal);

        // (b) the interpretation is stated, relative to the anchor, because the request was relative
        Assert.Contains(
            "Interpreted as: ../outside/secret.txt (relative to the working directory)",
            denial,
            StringComparison.Ordinal);

        // (c) the permitted locations are enumerated with their level, the anchor itself as "."
        Assert.Contains("Permitted locations (relative to the working directory):", denial, StringComparison.Ordinal);
        Assert.Contains("  - . (read-only)", denial, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that a denial for a relative request never states the working directory, or any
    ///     location beneath it, as a host absolute path.
    /// </summary>
    /// <remarks>
    ///     The denial joins the transcript, which leaves this process; the relative map it carries
    ///     is fully addressable, so the absolute layout of the host adds nothing the model can use.
    /// </remarks>
    [Fact]
    public void PathPolicy_TryResolveRead_RelativeDenial_NeverStatesTheWorkingDirectoryAbsolutely()
    {
        // Arrange: a granted anchor and a sibling grant, and a request escaping to a third place
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(
            fixture.Root,
            [PathRule.ReadOnly(fixture.Root), PathRule.ReadWrite(fixture.Outside)]);

        // Act: a relative request that is refused
        policy.TryResolveRead("../elsewhere/secret.txt", out _, out var denial);

        // Assert: no absolute location of the anchor, the grant or the temporary base appears
        Assert.NotNull(denial);
        Assert.DoesNotContain(policy.WorkingDirectory, denial, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(RealPathResolver.Resolve(fixture.Outside), denial, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Path.GetTempPath().TrimEnd('\\', '/'), denial, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Proves that every rooted grant is described in the form a model addresses it relative to
    ///     the working directory: <c>.</c> for the anchor, a plain name beneath it, and a
    ///     <c>..</c> path beside it.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_Denial_DescribesGrantsRelativeToTheWorkingDirectory()
    {
        // Arrange: the anchor, a folder inside it, and a folder beside it, each granted
        using var fixture = new TempDirectoryFixture();
        var inside = Path.Join(fixture.Root, "session");
        var beside = Path.Join(fixture.Outside, "session");
        Directory.CreateDirectory(inside);
        Directory.CreateDirectory(beside);
        var policy = new PathPolicy(
            fixture.Root,
            [PathRule.ReadOnly(fixture.Root), PathRule.ReadWrite(inside), PathRule.ReadWrite(beside)]);

        // Act: a write the read-only anchor refuses, so the denial enumerates the map
        policy.TryResolveWrite("notes.txt", out _, out var denial);

        // Assert: each location appears in its relative, forward-slash form
        Assert.NotNull(denial);
        Assert.Contains("  - . (read-only)", denial, StringComparison.Ordinal);
        Assert.Contains("  - session (read-write)", denial, StringComparison.Ordinal);
        Assert.Contains("  - ../outside/session (read-write)", denial, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that a relative path stated in a denial's grant map is directly usable: a request
    ///     spelled the way the map spells a sibling grant is permitted.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_RelativeGrantDescription_IsAddressable()
    {
        // Arrange: an ungranted anchor and a granted sibling holding a file
        using var fixture = new TempDirectoryFixture();
        TempDirectoryFixture.WriteFile(fixture.Outside, "notes.txt", "content");
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Outside)]);
        policy.TryResolveRead("notes.txt", out _, out var denial);

        // Act: address the file through the relative location the denial named
        var permitted = policy.TryResolveRead("../outside/notes.txt", out var realPath, out _);

        // Assert: the map named the location the model can actually reach
        Assert.Contains("  - ../outside (read-only)", denial, StringComparison.Ordinal);
        Assert.True(permitted);
        Assert.Equal("content", File.ReadAllText(realPath!));
    }

    /// <summary>
    ///     Proves that a denial for an absolute request echoes only the request the model supplied,
    ///     adding no absolute location of its own.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_AbsoluteDenial_EchoesOnlyTheRequest()
    {
        // Arrange: a granted anchor and an absolute request outside it
        using var fixture = new TempDirectoryFixture();
        var requested = Path.Join(fixture.Outside, "secret.txt");
        var policy = CreateRootedPolicy(fixture.Root);

        // Act: an absolute request outside the anchor
        policy.TryResolveRead(requested, out _, out var denial);

        // Assert: the echo is the only absolute text, and the anchor is described as "."
        Assert.NotNull(denial);
        Assert.Contains($"Requested: \"{requested}\"", denial, StringComparison.Ordinal);
        Assert.DoesNotContain(policy.WorkingDirectory, denial, StringComparison.Ordinal);
        Assert.Contains("  - . (read-write)", denial, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that an absolute denial echoes the input and enumerates locations but does not
    ///     report an interpretation, because none occurred.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_AbsoluteDenial_HasNoInterpretationClause()
    {
        // Arrange: a granted anchor and an absolute request outside it
        using var fixture = new TempDirectoryFixture();
        var requested = TempDirectoryFixture.WriteFile(fixture.Outside, "secret.txt", "x");
        var policy = CreateRootedPolicy(fixture.Root);

        // Act: an absolute request outside the anchor
        policy.TryResolveRead(requested, out _, out var denial);

        // Assert: the input is echoed, but no interpretation is reported for an absolute request
        Assert.NotNull(denial);
        Assert.Contains($"Requested: \"{requested}\"", denial, StringComparison.Ordinal);
        Assert.DoesNotContain("Interpreted as:", denial, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the worked example: <c>file_list("work")</c> under an ungranted anchor is no longer
    ///     baffling — it names the input, the interpretation, and the empty grant set.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_BareSegmentUnderEmptyGrants_ProducesTheWorkedExample()
    {
        // Arrange: an ungranted anchor and the bare word "work"
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, []);

        // Act: the model asks to list "work"
        policy.TryResolveRead("work", out _, out var denial);

        // Assert: the input, the "work/work" interpretation, and the empty grant set all appear
        Assert.NotNull(denial);
        Assert.Contains("Requested: \"work\"", denial, StringComparison.Ordinal);
        Assert.Contains("Interpreted as: work (relative to the working directory)", denial, StringComparison.Ordinal);
        Assert.Contains("No locations are permitted.", denial, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that an omitted request is echoed with a stand-in rather than an empty quotation.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_OmittedDenial_EchoesAStandIn()
    {
        // Arrange: an ungranted anchor so that even the anchor itself is refused
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, []);

        // Act: resolve with no path at all
        policy.TryResolveRead(null, out _, out var denial);

        // Assert: the echo names the working directory rather than quoting nothing
        Assert.NotNull(denial);
        Assert.Contains("(no path", denial, StringComparison.Ordinal);
        Assert.DoesNotContain("Interpreted as:", denial, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that a parent-traversal relative request denied for escaping the anchor reports a
    ///     normalized interpreted location, with the <c>..</c> segment collapsed rather than echoed
    ///     verbatim, so the reported location names a real place.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_RelativeParentTraversalDenial_InterpretedPathIsNormalized()
    {
        // Arrange: a granted read-only anchor, and a request that climbs out of it
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Root)]);

        // Act: a relative request that escapes the anchor via a parent segment
        policy.TryResolveRead("../outside.md", out _, out var denial);

        // Assert: the interpretation is reported relative to the anchor, as the place it names
        Assert.NotNull(denial);
        Assert.Equal("Interpreted as: ../outside.md (relative to the working directory)", InterpretedLine(denial));
    }

    /// <summary>
    ///     Proves that a <c>./</c>-prefixed relative request that still escapes is reported with both
    ///     the <c>.</c> and the <c>..</c> segments collapsed.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_DotSlashDenial_InterpretedPathIsNormalized()
    {
        // Arrange: a granted read-only anchor, and a "./"-prefixed escaping request
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Root)]);

        // Act: a relative request that begins with "./" and then escapes the anchor
        policy.TryResolveRead("./../outside.md", out _, out var denial);

        // Assert: the "./" navigation is collapsed and only the one necessary ".." remains
        Assert.NotNull(denial);
        Assert.Equal("Interpreted as: ../outside.md (relative to the working directory)", InterpretedLine(denial));
    }

    /// <summary>
    ///     Proves that a nested traversal request collapses correctly, reporting exactly the
    ///     lexically normalized location the resolver would be asked about.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_NestedTraversalDenial_InterpretedPathIsNormalized()
    {
        // Arrange: a granted read-only anchor, and a nested traversal request that escapes it
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Root)]);
        const string requested = "a/../../b/outside.md";

        // Act: a nested relative traversal request
        policy.TryResolveRead(requested, out _, out var denial);

        // Assert: the reported interpretation is the lexically normalized location, relative to
        // the anchor: "a/.." collapses and only the one ".." that leaves the anchor remains
        Assert.NotNull(denial);
        Assert.Equal("Interpreted as: ../b/outside.md (relative to the working directory)", InterpretedLine(denial));
    }

    /// <summary>
    ///     Proves the no-regression case: a plain relative request needing no normalization is still
    ///     reported as the working-directory-combined location, exactly as before the normalization
    ///     was introduced.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_PlainRelativeDenial_InterpretedPathReportedVerbatim()
    {
        // Arrange: an ungranted anchor and a plain relative name with nothing to collapse
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, []);

        // Act: the model asks for a plain relative segment
        policy.TryResolveRead("work", out _, out var denial);

        // Assert: the interpretation is the request itself, relative to the working directory
        Assert.NotNull(denial);
        Assert.Equal("Interpreted as: work (relative to the working directory)", InterpretedLine(denial));
    }

    /// <summary>
    ///     Proves that a relative request whose normalization would throw still yields a denial —
    ///     never an exception — and the denial still echoes the request and enumerates the permitted
    ///     locations, confirming the non-throwing fallback in the interpreted-path helper.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveRead_InterpretedPathNormalizationThrows_StillDeniesAndDiscloses()
    {
        // Arrange: a granted read-only anchor, and a relative path whose normalization throws
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Root)]);
        const string malformed = "../a\0b";

        // Act: resolve a malformed relative request whose normalization would throw
        var permitted = policy.TryResolveRead(malformed, out var realPath, out var denial);

        // Assert: the request is refused with no exception escaping, and the denial still discloses
        Assert.False(permitted);
        Assert.Null(realPath);
        Assert.NotNull(denial);
        Assert.Contains($"Requested: \"{malformed}\"", denial, StringComparison.Ordinal);
        Assert.Contains("Permitted locations (relative to the working directory):", denial, StringComparison.Ordinal);
        Assert.Contains("  - . (read-only)", denial, StringComparison.Ordinal);
        Assert.DoesNotContain(policy.WorkingDirectory, denial, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that a write aliased to a read-only grant is denied without reporting an
    ///     interpretation, because the alias branch performs no working-directory interpretation.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolveWrite_AliasToReadOnlyGrant_DeniedWithoutInterpretationClause()
    {
        // Arrange: anchor at Root (nothing named "outside" beneath it); grant Outside read-only,
        // whose final segment is "outside" so the bare segment aliases to it
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Outside)]);

        // Act: a write to the bare alias, which resolves to a read-only grant
        var permitted = policy.TryResolveWrite("outside", out var realPath, out var denial);

        // Assert: denied because it is read-only, and no interpretation is reported for an alias
        Assert.False(permitted);
        Assert.Null(realPath);
        Assert.NotNull(denial);
        Assert.DoesNotContain("Interpreted as:", denial, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------
    // Whole-policy write visibility: the question a pack asks before it has any path to test.
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    ///     Proves that a policy holding no grants at all reports that nothing is writable, so a
    ///     fully-confined policy withholds every write-performing tool.
    /// </summary>
    [Fact]
    public void PathPolicy_AnyLocationIsWritable_NoGrants_IsFalse()
    {
        // Arrange: a valid, fully-confined policy that permits nothing anywhere
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, []);

        // Act: ask the whole-policy write question
        var writable = policy.AnyLocationIsWritable;

        // Assert: an empty grant set permits no writing
        Assert.False(writable);
    }

    /// <summary>
    ///     Proves that write access is never inferred from read access, however many read-only
    ///     grants the policy holds.
    /// </summary>
    [Fact]
    public void PathPolicy_AnyLocationIsWritable_OnlyReadOnlyGrants_IsFalse()
    {
        // Arrange: two read-only grants, one of them the anchor itself
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(
            fixture.Root,
            [PathRule.ReadOnly(fixture.Root), PathRule.ReadOnly(fixture.Outside)]);

        // Act: ask the whole-policy write question
        var writable = policy.AnyLocationIsWritable;

        // Assert: reading everywhere still permits writing nowhere
        Assert.False(writable);
    }

    /// <summary>
    ///     Proves that a read-only workspace paired with a writable session location reports that
    ///     writing is possible, because the question is asked of the policy as a whole and not of
    ///     the working directory.
    /// </summary>
    [Fact]
    public void PathPolicy_AnyLocationIsWritable_ReadOnlyWorkspaceAndReadWriteSession_IsTrue()
    {
        // Arrange: the common mixed shape — read the user's documents, write artifacts elsewhere
        using var fixture = new TempDirectoryFixture();
        var session = Path.Join(fixture.Outside, "session");
        Directory.CreateDirectory(session);
        var policy = new PathPolicy(
            fixture.Root,
            [PathRule.ReadOnly(fixture.Root), PathRule.ReadWrite(session)]);

        // Act: ask the whole-policy write question, and confirm the anchor itself is not writable
        var writable = policy.AnyLocationIsWritable;
        var anchorIsWritable = policy.TryResolveWrite(policy.WorkingDirectory, out _, out _);

        // Assert: the policy can write, even though the location relative names land in cannot
        Assert.True(writable);
        Assert.False(anchorIsWritable);
    }

    /// <summary>
    ///     Proves that a rootless read-write grant counts, so a policy permitting writing with no
    ///     root restriction is not mistaken for one permitting nothing.
    /// </summary>
    [Fact]
    public void PathPolicy_AnyLocationIsWritable_UnrestrictedReadWriteGrant_IsTrue()
    {
        // Arrange: a grant with no root that permits reading and writing anywhere
        using var fixture = new TempDirectoryFixture();
        var policy = PathPolicy.Unrestricted(fixture.Root, AccessLevel.ReadWrite);

        // Act: ask the whole-policy write question
        var writable = policy.AnyLocationIsWritable;

        // Assert: a rootless read-write grant is still a read-write grant
        Assert.True(writable);
    }

    /// <summary>
    ///     Proves that a read-write grant on a root unrelated to the anchor answers true even when
    ///     the anchor is granted nothing, because the question is not about the working directory.
    /// </summary>
    [Fact]
    public void PathPolicy_AnyLocationIsWritable_ReadWriteGrantOutsideTheAnchor_IsTrue()
    {
        // Arrange: anchor at Root granting it nothing; the single grant is elsewhere
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadWrite(fixture.Outside)]);

        // Act: ask the whole-policy write question alongside the anchor's own grant status
        var writable = policy.AnyLocationIsWritable;
        var anchorIsGranted = policy.WorkingDirectoryIsGranted;

        // Assert: the two whole-policy facts are independent of one another
        Assert.True(writable);
        Assert.False(anchorIsGranted);
    }

    /// <summary>
    ///     Proves a read or a write refused by a deny pattern states what the model can do next and
    ///     names no host path.
    /// </summary>
    [Fact]
    public void PathPolicy_TryResolve_ProtectedPattern_DenialStatesRemedy()
    {
        // Arrange: a read-write grant withholding *.pem
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(fixture.Root, [PathRule.ReadWrite(fixture.Root, ["*.pem"])]);

        // Act: read and write a protected name
        var readable = policy.TryResolveRead("key.pem", out _, out var readDenial);
        var writable = policy.TryResolveWrite("key.pem", out _, out var writeDenial);

        // Assert: both refusals carry the reason and the remedy, and no host path
        Assert.False(readable);
        Assert.False(writable);
        foreach (var denial in new[] { readDenial, writeDenial })
        {
            Assert.Contains("matches a protected pattern", denial, StringComparison.Ordinal);
            Assert.Contains("Ask the host to narrow the pattern", denial, StringComparison.Ordinal);
            Assert.DoesNotContain(fixture.Root, denial, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    ///     Proves narrowing with nothing to change returns the same policy, so a profile that states
    ///     nothing adds no level to the chain.
    /// </summary>
    [Fact]
    public void PathPolicy_Narrowed_NothingStated_ReturnsTheSamePolicy()
    {
        // Arrange: a contained policy
        using var fixture = new TempDirectoryFixture();
        var policy = CreateRootedPolicy(fixture.Root);

        // Act & Assert: no grants, the same security and no cap change nothing
        Assert.Same(policy, policy.Narrowed());
        Assert.Same(policy, policy.Narrowed([], PathSecurity.Default, AccessLevel.ReadWrite));
    }

    /// <summary>
    ///     Proves a narrowed policy may not be looser than its parent, in the level or in either opt-in.
    /// </summary>
    /// <param name="mode">The link mode of the parent.</param>
    /// <param name="allowHardLinks">Whether the parent allows hard links.</param>
    /// <param name="childMode">The link mode asked for.</param>
    /// <param name="childAllowsHardLinks">Whether the child asks to allow hard links.</param>
    [Theory]
    [InlineData(LinkMode.Block, false, LinkMode.Within, false)]
    [InlineData(LinkMode.Block, false, LinkMode.Block, true)]
    [InlineData(LinkMode.Within, false, LinkMode.Follow, false)]
    public void PathPolicy_Narrowed_LooserSecurity_ThrowsArgumentException(
        LinkMode mode,
        bool allowHardLinks,
        LinkMode childMode,
        bool childAllowsHardLinks)
    {
        // Arrange: a contained parent
        using var fixture = new TempDirectoryFixture();
        var policy = new PathPolicy(
            fixture.Root,
            [PathRule.ReadWrite(fixture.Root)],
            ToolLimits.Default,
            new PathSecurity { LinkMode = mode, AllowHardLinks = allowHardLinks });

        // Act & Assert: a looser level is refused
        Assert.Throws<ArgumentException>(
            () => policy.Narrowed(security: new PathSecurity { LinkMode = childMode, AllowHardLinks = childAllowsHardLinks }));
    }

    /// <summary>
    ///     Proves a policy with no roots (level 1) is narrowed to a contained one only with grants and a
    ///     stricter level together, and that the result is confined by both its grants and the parent's
    ///     deny patterns.
    /// </summary>
    [Fact]
    public void PathPolicy_Narrowed_UnrestrictedParent_NeedsGrantsAndLevelTogether()
    {
        // Arrange: a level-1 parent withholding *.key, and a folder to confine a child to
        using var fixture = new TempDirectoryFixture();
        var parent = PathPolicy.Unrestricted(fixture.Root, AccessLevel.ReadWrite, ["*.key"]);
        PathRule[] grants = [PathRule.ReadOnly(fixture.Root)];
        var strict = new PathSecurity { LinkMode = LinkMode.Block };

        // Act: the three shapes that do not fit, and the one that does
        Assert.Throws<ArgumentException>(() => parent.Narrowed(grants));
        Assert.Throws<ArgumentException>(() => parent.Narrowed(security: strict));
        Assert.Throws<ArgumentException>(
            () => parent.Narrowed(grants, new PathSecurity { LinkMode = LinkMode.Follow }));
        var child = parent.Narrowed(grants, strict);

        // Assert: rooted and read-only, and the parent's pattern still withholds
        Assert.Equal(LinkMode.Block, child.Security.LinkMode);
        Assert.True(child.TryResolveRead(Path.Join(fixture.Root, "notes.txt"), out _, out _));
        Assert.False(child.TryResolveRead(Path.Join(fixture.Root, "server.key"), out _, out var denial));
        Assert.Contains("matches a protected pattern", denial, StringComparison.Ordinal);
        Assert.False(child.TryResolveRead(Path.Join(fixture.Outside, "notes.txt"), out _, out _));
    }

    /// <summary>
    ///     Proves a read-only cap makes the whole narrowed policy read-only, inherited and stated grants
    ///     alike, and under a level-1 parent yields a level-1 read-only policy.
    /// </summary>
    [Fact]
    public void PathPolicy_Narrowed_ReadOnlyAccess_CapsTheWholePolicy()
    {
        // Arrange: a read-write contained parent with an exclusion, and a read-write level-1 parent
        using var fixture = new TempDirectoryFixture();
        var contained = new PathPolicy(fixture.Root, [PathRule.ReadWrite(fixture.Root, [".git"])]);
        var unrestricted = PathPolicy.Unrestricted(fixture.Root, AccessLevel.ReadWrite);

        // Act: cap each, and cap the contained one with a stated grant too
        var inherited = contained.Narrowed(access: AccessLevel.ReadOnly);
        var stated = contained.Narrowed([PathRule.ReadWrite(fixture.Root)], access: AccessLevel.ReadOnly);
        var level1 = unrestricted.Narrowed(access: AccessLevel.ReadOnly);

        // Assert: nothing is writable, reads still work, and the level-1 policy keeps following links
        foreach (var policy in new[] { inherited, stated, level1 })
        {
            Assert.False(policy.AnyLocationIsWritable);
            Assert.False(policy.TryResolveWrite(Path.Join(fixture.Root, "notes.txt"), out _, out _));
            Assert.True(policy.TryResolveRead(Path.Join(fixture.Root, "notes.txt"), out _, out _));
        }

        Assert.Equal([".git"], Assert.Single(inherited.Grants).DenyPatterns);
        Assert.Equal(LinkMode.Follow, level1.Security.LinkMode);
        Assert.True(level1.TryResolveRead(Path.Join(fixture.Outside, "notes.txt"), out _, out _));
    }

    /// <summary>
    ///     Proves a narrowed policy cannot be asked to write where its parent cannot, and that a stated
    ///     read-write grant under a read-only parent writes nowhere.
    /// </summary>
    [Fact]
    public void PathPolicy_Narrowed_ReadWriteWhereTheParentCannotWrite_IsRefusedOrInert()
    {
        // Arrange: a read-only parent
        using var fixture = new TempDirectoryFixture();
        var parent = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Root)]);

        // Act: ask for write access, and state a read-write grant
        Assert.Throws<ArgumentException>(() => parent.Narrowed(access: AccessLevel.ReadWrite));
        var child = parent.Narrowed([PathRule.ReadWrite(fixture.Root)]);

        // Assert: the stated grant writes nowhere, because the parent decides every write too
        Assert.False(child.AnyLocationIsWritable);
        Assert.False(child.TryResolveWrite(Path.Join(fixture.Root, "notes.txt"), out _, out _));
        Assert.True(child.TryResolveRead(Path.Join(fixture.Root, "notes.txt"), out _, out _));
    }

    /// <summary>
    ///     Proves a stated read-write grant on a root that does not exist yet writes nowhere when its
    ///     parent is read-only, under it or outside it, so a grant the composition-time probe skips
    ///     because it cannot be asked about is still never writable.
    /// </summary>
    [Fact]
    public void PathPolicy_Narrowed_ReadWriteGrantOnAMissingRootUnderAReadOnlyParent_IsNotWritable()
    {
        // Arrange: a read-only parent, and read-write grants on roots that do not exist, below and outside it
        using var fixture = new TempDirectoryFixture();
        var parent = new PathPolicy(fixture.Root, [PathRule.ReadOnly(fixture.Root)]);
        var below = Path.Join(fixture.Root, "later");
        var outside = Path.Join(fixture.Outside, "later");
        Assert.False(Path.Exists(below));
        Assert.False(Path.Exists(outside));

        // Act
        var child = parent.Narrowed([PathRule.ReadWrite(below), PathRule.ReadWrite(outside)]);

        // Assert: neither is writable, because the read-only parent decides every write too
        Assert.False(child.AnyLocationIsWritable);
        Assert.False(child.TryResolveWrite(Path.Join(below, "new.txt"), out _, out _));
        Assert.False(child.TryResolveWrite(Path.Join(outside, "new.txt"), out _, out _));
    }

    /// <summary>
    ///     Proves a grant a narrowed policy states outside its parent is inert: the parent refuses what
    ///     the grant permits, so the narrowed policy never reaches further than its parent.
    /// </summary>
    [Fact]
    public void PathPolicy_Narrowed_GrantOutsideTheParent_IsRefusedByTheParent()
    {
        // Arrange: a parent over Root, and a child stating a grant over Outside
        using var fixture = new TempDirectoryFixture();
        var parent = CreateRootedPolicy(fixture.Root);
        var child = parent.Narrowed([PathRule.ReadWrite(fixture.Outside)]);

        // Act: read and write inside the stated grant
        var readable = child.TryResolveRead(Path.Join(fixture.Outside, "notes.txt"), out _, out var denial);
        var writable = child.TryResolveWrite(Path.Join(fixture.Outside, "notes.txt"), out _, out _);

        // Assert: refused, and as being outside what is permitted
        Assert.False(readable);
        Assert.False(writable);
        Assert.Contains("outside every permitted location", denial, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the parent's deny pattern withholds in a narrowed policy that states its own grant
    ///     without it, so a pattern can be neither dropped nor replaced.
    /// </summary>
    [Fact]
    public void PathPolicy_Narrowed_ParentDenyPattern_StillWithholds()
    {
        // Arrange: a parent withholding "secret", and a child grant over the same root with no patterns
        using var fixture = new TempDirectoryFixture();
        var parent = new PathPolicy(fixture.Root, [PathRule.ReadWrite(fixture.Root, ["secret"])]);
        var child = parent.Narrowed([PathRule.ReadWrite(fixture.Root)]);

        // Act: read a file in the withheld folder, and one beside it
        var withheld = child.TryResolveRead(Path.Join(fixture.Root, "secret", "key.txt"), out _, out var denial);
        var ordinary = child.TryResolveRead(Path.Join(fixture.Root, "open.txt"), out _, out _);

        // Assert: the pattern keeps withholding, with its remedy
        Assert.False(withheld);
        Assert.Contains("Ask the host to narrow the pattern", denial, StringComparison.Ordinal);
        Assert.True(ordinary);
    }

    /// <summary>
    ///     Creates a policy whose working directory is also its single read-write grant — the common
    ///     shape, where one folder is both the relative anchor and the permitted location.
    /// </summary>
    /// <param name="root">The location that is both the anchor and the grant.</param>
    /// <returns>A policy anchored at and granting <paramref name="root"/>.</returns>
    private static PathPolicy CreateRootedPolicy(string root)
    {
        return new PathPolicy(root, [PathRule.ReadWrite(root)]);
    }

    /// <summary>
    ///     Extracts the single "Interpreted as:" line from a denial message, so an assertion can
    ///     examine the reported interpretation without matching text in the echoed request or the
    ///     enumerated locations.
    /// </summary>
    /// <param name="denial">The denial message to search.</param>
    /// <returns>The "Interpreted as:" line, or an empty string when the denial has none.</returns>
    private static string InterpretedLine(string denial)
    {
        return denial
            .Split('\n')
            .FirstOrDefault(line => line.StartsWith("Interpreted as:", StringComparison.Ordinal))
            ?? string.Empty;
    }
}
