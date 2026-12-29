using DemaConsulting.FileScope;

namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     Unit tests for the <see cref="PathSecurity"/> record and the way a <see cref="PathPolicy"/>
///     carries it.
/// </summary>
public class PathSecurityTests
{
    /// <summary>
    ///     Proves the default is level 3 with no opt-in: links refused, hard links refused, reduced
    ///     guarantees refused.
    /// </summary>
    [Fact]
    public void PathSecurity_Default_IsLevel3WithNoOptIn()
    {
        // Act: read the shared default and a freshly constructed instance
        var shared = PathSecurity.Default;
        var created = new PathSecurity();

        // Assert: both are the strictest level and equal by value
        Assert.Equal(LinkMode.Block, shared.LinkMode);
        Assert.False(shared.AllowHardLinks);
        Assert.False(shared.AcceptReducedGuarantees);
        Assert.Equal(created, shared);
    }

    /// <summary>
    ///     Proves the three levels map onto the file system library's link modes and are carried by a
    ///     policy as stated.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    [Theory]
    [InlineData(LinkMode.Block)]
    [InlineData(LinkMode.Within)]
    public void PathSecurity_Policy_ContainedLevels_AreCarriedByThePolicy(LinkMode mode)
    {
        // Arrange: a security level and a rooted policy at it
        using var scratch = ScratchDirectory.Create("agentkit-");
        var security = new PathSecurity { LinkMode = mode, AllowHardLinks = true };

        // Act: construct the policy
        var policy = new PathPolicy(scratch.Path, [PathRule.ReadOnly(scratch.Path)], ToolLimits.Default, security);

        // Assert: the policy reports exactly that security
        Assert.Same(security, policy.Security);
    }

    /// <summary>
    ///     Proves a policy built without a security level is level 3.
    /// </summary>
    [Fact]
    public void PathSecurity_Policy_NoSecurityStated_IsTheDefault()
    {
        // Arrange & Act: both shorter constructors
        using var scratch = ScratchDirectory.Create("agentkit-");
        var withoutLimits = new PathPolicy(scratch.Path, [PathRule.ReadOnly(scratch.Path)]);
        var withLimits = new PathPolicy(scratch.Path, [PathRule.ReadOnly(scratch.Path)], ToolLimits.Default);

        // Assert: each is the default level
        Assert.Same(PathSecurity.Default, withoutLimits.Security);
        Assert.Same(PathSecurity.Default, withLimits.Security);
    }

    /// <summary>
    ///     Proves level 1 has no roots: a security level that follows links is refused for a rooted
    ///     policy, and the message names the way to get level 1.
    /// </summary>
    /// <param name="withGrants">Whether the policy states any grant.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PathSecurity_Policy_FollowWithRoots_IsRefusedAndNamesTheFactory(bool withGrants)
    {
        // Arrange: a security level that follows links
        using var scratch = ScratchDirectory.Create("agentkit-");
        var security = new PathSecurity { LinkMode = LinkMode.Follow };
        PathRule[] grants = withGrants ? [PathRule.ReadOnly(scratch.Path)] : [];

        // Act & Assert: refused, stating how to resolve it
        var exception = Assert.Throws<ArgumentException>(
            () => new PathPolicy(scratch.Path, grants, ToolLimits.Default, security));
        Assert.Contains("PathPolicy.Unrestricted", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a missing security level is a programming error.
    /// </summary>
    [Fact]
    public void PathSecurity_Policy_NullSecurity_ThrowsArgumentNullException()
    {
        // Act & Assert: a policy cannot be built without a level
        using var scratch = ScratchDirectory.Create("agentkit-");
        Assert.Throws<ArgumentNullException>(
            () => new PathPolicy(scratch.Path, [PathRule.ReadOnly(scratch.Path)], ToolLimits.Default, null!));
    }

    /// <summary>
    ///     Proves the strictness order: level 3 is stricter than level 2, which is stricter than level 1,
    ///     and each opt-in is looser than its absence.
    /// </summary>
    /// <param name="mode">The mode of the candidate.</param>
    /// <param name="hardLinks">Whether the candidate allows hard links.</param>
    /// <param name="reduced">Whether the candidate accepts reduced guarantees.</param>
    /// <param name="otherMode">The mode of the policy compared with.</param>
    /// <param name="otherHardLinks">Whether the other allows hard links.</param>
    /// <param name="otherReduced">Whether the other accepts reduced guarantees.</param>
    /// <param name="expected">Whether the candidate is at least as strict.</param>
    [Theory]
    [InlineData(LinkMode.Block, false, false, LinkMode.Block, false, false, true)]
    [InlineData(LinkMode.Block, false, false, LinkMode.Within, false, false, true)]
    [InlineData(LinkMode.Block, false, false, LinkMode.Follow, false, false, true)]
    [InlineData(LinkMode.Within, false, false, LinkMode.Within, false, false, true)]
    [InlineData(LinkMode.Within, false, false, LinkMode.Follow, false, false, true)]
    [InlineData(LinkMode.Within, false, false, LinkMode.Block, false, false, false)]
    [InlineData(LinkMode.Follow, false, false, LinkMode.Within, false, false, false)]
    [InlineData(LinkMode.Follow, false, false, LinkMode.Block, false, false, false)]
    [InlineData(LinkMode.Follow, false, false, LinkMode.Follow, false, false, true)]
    [InlineData(LinkMode.Block, false, false, LinkMode.Block, true, false, true)]
    [InlineData(LinkMode.Block, true, false, LinkMode.Block, false, false, false)]
    [InlineData(LinkMode.Block, true, false, LinkMode.Block, true, false, true)]
    [InlineData(LinkMode.Block, false, false, LinkMode.Block, false, true, true)]
    [InlineData(LinkMode.Block, false, true, LinkMode.Block, false, false, false)]
    [InlineData(LinkMode.Block, false, true, LinkMode.Block, false, true, true)]
    [InlineData(LinkMode.Block, true, true, LinkMode.Within, false, false, false)]
    public void PathSecurity_IsAtLeastAsStrictAs_ComparesLevelAndOptIns(
        LinkMode mode,
        bool hardLinks,
        bool reduced,
        LinkMode otherMode,
        bool otherHardLinks,
        bool otherReduced,
        bool expected)
    {
        // Arrange: two settings
        var candidate = new PathSecurity { LinkMode = mode, AllowHardLinks = hardLinks, AcceptReducedGuarantees = reduced };
        var other = new PathSecurity
        {
            LinkMode = otherMode,
            AllowHardLinks = otherHardLinks,
            AcceptReducedGuarantees = otherReduced
        };

        // Act & Assert: the candidate is at least as strict only when no setting is looser
        Assert.Equal(expected, candidate.IsAtLeastAsStrictAs(other));
    }

    /// <summary>
    ///     Proves comparing with a missing setting is a programming error.
    /// </summary>
    [Fact]
    public void PathSecurity_IsAtLeastAsStrictAs_NullOther_ThrowsArgumentNullException()
    {
        // Act & Assert: there is nothing to compare with
        Assert.Throws<ArgumentNullException>(() => PathSecurity.Default.IsAtLeastAsStrictAs(null!));
    }

    /// <summary>
    ///     Proves a level-1 policy carries read-write or read-only access, the deny patterns and the
    ///     limits it was given, follows links and reports the whole policy's write question.
    /// </summary>
    /// <param name="access">The access level.</param>
    [Theory]
    [InlineData(AccessLevel.ReadOnly)]
    [InlineData(AccessLevel.ReadWrite)]
    public void PathSecurity_Unrestricted_CarriesAccessPatternsAndLimits(AccessLevel access)
    {
        // Arrange: a level-1 policy with a deny pattern and custom limits
        using var scratch = ScratchDirectory.Create("agentkit-");
        var limits = new ToolLimits(maxBinaryBytes: 2048);

        // Act: create it through the factory
        var policy = PathPolicy.Unrestricted(scratch.Path, access, ["*.key"], limits);

        // Assert: it follows links, has one rootless rule carrying the access and the pattern
        Assert.Equal(LinkMode.Follow, policy.Security.LinkMode);
        var rule = Assert.Single(policy.Grants);
        Assert.Null(rule.Root);
        Assert.Equal(access, rule.Access);
        Assert.Equal(["*.key"], rule.DenyPatterns);
        Assert.Same(limits, policy.Limits);
        Assert.Equal(access == AccessLevel.ReadWrite, policy.AnyLocationIsWritable);
        Assert.True(policy.WorkingDirectoryIsGranted);
        Assert.False(policy.TryResolveRead(Path.Join(scratch.Path, "secret.key"), out _, out _));
        Assert.Equal(
            access == AccessLevel.ReadWrite,
            policy.TryResolveWrite(Path.Join(scratch.Path, "notes.txt"), out _, out _));
    }

    /// <summary>
    ///     Proves a level-1 policy created without limits has the default ones, and without a working
    ///     directory is a programming error.
    /// </summary>
    [Fact]
    public void PathSecurity_Unrestricted_DefaultsAndGuards()
    {
        // Act: create one with no limits
        using var scratch = ScratchDirectory.Create("agentkit-");
        var policy = PathPolicy.Unrestricted(scratch.Path, AccessLevel.ReadOnly);

        // Assert: the default limits, and a missing working directory is refused
        Assert.Same(ToolLimits.Default, policy.Limits);
        Assert.ThrowsAny<ArgumentException>(() => PathPolicy.Unrestricted(string.Empty, AccessLevel.ReadOnly));
        Assert.Throws<ArgumentException>(
            () => PathPolicy.Unrestricted(scratch.Path, AccessLevel.ReadOnly, [string.Empty]));
    }
}
