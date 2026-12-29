using DemaConsulting.FileScope;

namespace DemaConsulting.AgentKit.Core;

/// <summary>
///     States how strictly a <see cref="PathPolicy"/> confines the files a tool reads: whether links
///     are followed, whether hard-linked files are readable, and whether a location that cannot be
///     checked as strictly (a network share, a FAT file system or a file system not known to be
///     local) is accepted.
/// </summary>
/// <remarks>
///     <para>
///     <b>Three levels, one setting.</b> The <see cref="LinkMode"/> chooses the level, and the same
///     three levels apply to every tool the policy governs:
///     </para>
///     <list type="number">
///         <item>
///             <description>
///             <b>Level 1, unrestricted</b> (<see cref="DemaConsulting.FileScope.LinkMode.Follow"/>):
///             the host trusts the whole file system. Links are followed and there are no roots. It
///             is created with <see cref="PathPolicy.Unrestricted"/>, never from grants.
///             </description>
///         </item>
///         <item>
///             <description>
///             <b>Level 2, contained</b> (<see cref="DemaConsulting.FileScope.LinkMode.Within"/>): a
///             link is followed only when it leads to another granted location, and a hard-linked
///             file is refused unless <see cref="AllowHardLinks"/> is set.
///             </description>
///         </item>
///         <item>
///             <description>
///             <b>Level 3, contained and blocking</b> (<see cref="DemaConsulting.FileScope.LinkMode.Block"/>,
///             the default): any link is refused, and so is a hard-linked file unless
///             <see cref="AllowHardLinks"/> is set.
///             </description>
///         </item>
///     </list>
///     <para>
///     Grants carry access only (read-only or read-write); the level is a property of the policy, not
///     of a grant. A sub-agent inherits the level of its parent and may only be stricter.
///     </para>
///     <para>
///     The level is judged by the file system on the file a tool actually opens, so a link created
///     after the policy was built is still refused. The deny patterns of a grant are an AgentKit
///     filter that only narrows what the level allows, applied to the path as written and to the
///     real path of the opened file.
///     </para>
/// </remarks>
/// <example>
///     <code>
///     var workspace = Path.GetFullPath("workspace");
///     var session = Path.GetFullPath("session");
///
///     // Level 2: follow a link only when it leads to another granted location.
///     var policy = new PathPolicy(
///         workspace,
///         [PathRule.ReadOnly(workspace), PathRule.ReadWrite(session)],
///         ToolLimits.Default,
///         new PathSecurity { LinkMode = DemaConsulting.FileScope.LinkMode.Within });
///     </code>
/// </example>
public sealed record PathSecurity
{
    /// <summary>
    ///     Gets the policy applied by default: level 3, links and hard-linked files refused, reduced
    ///     guarantees refused.
    /// </summary>
    /// <value>A shared instance with the default values.</value>
    public static PathSecurity Default { get; } = new();

    /// <summary>
    ///     Gets how links (symbolic links and junctions) are treated; this chooses the level.
    /// </summary>
    /// <remarks>
    ///     <see cref="DemaConsulting.FileScope.LinkMode.Block"/> (the default) is level 3,
    ///     <see cref="DemaConsulting.FileScope.LinkMode.Within"/> is level 2, and
    ///     <see cref="DemaConsulting.FileScope.LinkMode.Follow"/> is level 1, which is created only by
    ///     <see cref="PathPolicy.Unrestricted"/> because it has no roots.
    /// </remarks>
    public LinkMode LinkMode { get; init; } = LinkMode.Block;

    /// <summary>
    ///     Gets whether a file with more than one hard link may be read at levels 2 and 3.
    /// </summary>
    /// <remarks>
    ///     A hard link has no path that points outside a grant, so it cannot be recognized as an
    ///     escape; it is refused unless the host opts in. The default is <see langword="false"/>.
    /// </remarks>
    public bool AllowHardLinks { get; init; }

    /// <summary>
    ///     Gets whether a location that cannot be checked as strictly may be read at levels 2 and 3.
    /// </summary>
    /// <remarks>
    ///     A network share, a FAT or exFAT file system and a file system not known to be local give
    ///     weaker guarantees and are refused unless the host opts in; a result read under the opt-in
    ///     is marked as having reduced guarantees. The default is <see langword="false"/>.
    /// </remarks>
    public bool AcceptReducedGuarantees { get; init; }

    /// <summary>
    ///     Determines whether this policy is at least as strict as another, which is the only
    ///     direction a child policy may differ from its parent.
    /// </summary>
    /// <remarks>
    ///     Level 3 is stricter than level 2, which is stricter than level 1. Not allowing hard links
    ///     and not accepting reduced guarantees are each stricter than allowing them.
    /// </remarks>
    /// <param name="other">The policy to compare with, typically the parent's.</param>
    /// <returns>
    ///     <see langword="true"/> when no setting here is looser than the same setting of
    ///     <paramref name="other"/>; otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="other"/> is <see langword="null"/>.</exception>
    public bool IsAtLeastAsStrictAs(PathSecurity other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return Rank(LinkMode) >= Rank(other.LinkMode)
               && (!AllowHardLinks || other.AllowHardLinks)
               && (!AcceptReducedGuarantees || other.AcceptReducedGuarantees);
    }

    /// <summary>
    ///     Orders the link modes by strictness, so the comparison does not depend on the numeric
    ///     values of the enumeration.
    /// </summary>
    /// <param name="mode">The link mode.</param>
    /// <returns>1 for level 1, 2 for level 2 and 3 for level 3.</returns>
    private static int Rank(LinkMode mode)
    {
        return mode switch
        {
            LinkMode.Block => 3,
            LinkMode.Within => 2,
            _ => 1
        };
    }
}
