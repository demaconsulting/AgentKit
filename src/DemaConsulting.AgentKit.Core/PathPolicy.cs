using System.Diagnostics.CodeAnalysis;
using System.Security;
using System.Text;
using DemaConsulting.FileScope;

namespace DemaConsulting.AgentKit.Core;

/// <summary>
///     Holds the one working directory relative paths are anchored to and the zero-or-more access
///     grants that permit locations, and provides the single containment decision used both by
///     direct path access and by directory enumeration.
/// </summary>
/// <remarks>
///     <para>
///     <b>Working directory and grants are orthogonal.</b> A policy separates two ideas that are
///     easy to conflate. The <see cref="WorkingDirectory"/> is the single anchor a relative path
///     is resolved against, and nothing more — it carries no permission of its own. A grant (see
///     <see cref="PathRule"/>) is a permitted location carrying an <see cref="AccessLevel"/>, and
///     nothing more — it says a location may be read, or read and written, but says nothing about
///     addressing. The working directory is often also granted, but it need not be: a valid policy
///     may anchor relative paths at an application folder it grants nothing, while granting three
///     absolute locations elsewhere; another may grant the working directory read-only. The
///     application decides what permission the working directory should have by granting it, exactly
///     as it grants any other location. There is no implicit access.
///     </para>
///     <para>
///     <b>The working directory is required and explicit.</b> There is no fallback to the process
///     working directory. That value is a process-global any code can change and every agent in the
///     process shares, yet one application may run several agents or sub-agents each needing a
///     different anchor. A missing working directory is therefore a programming error: the
///     constructor throws rather than guessing an anchor no caller asked for.
///     </para>
///     <para>
///     <b>An ungranted working directory is coherent, not a special case.</b> When the working
///     directory is granted nothing, a bare relative name still resolves against it correctly — and
///     is then correctly denied, because no grant permits that location. The denial names the
///     locations that are permitted, so the model can re-address its request.
///     </para>
///     <para>
///     <b>The resolution order is part of the contract.</b> A requested path is first made absolute
///     against the working directory, then normalized through
///     <see cref="RealPathResolver.Resolve"/>, and only then tested for containment. Making the
///     path absolute first is what lets a relative path be expressed at all; normalizing before
///     the containment test is what ensures a relative path climbing out of a granted location
///     with <c>..</c> is refused exactly as an absolute one is.
///     </para>
///     <para>
///     <b>Two checks decide a read, and links are the file system's business.</b> The lexical
///     decision (<see cref="TryResolveRead"/>) is made on the normalized path as written: grants,
///     deny patterns and the denial map. It does not look at the file system, so it cannot see a
///     link. A read therefore goes through <see cref="Open"/>, which has the file system open the
///     file under the policy's <see cref="PathSecurity"/> level and judge the file it actually
///     opened: level 3 (the default) refuses links, level 2 follows a link only to a granted
///     location, level 1 (<see cref="Unrestricted"/>) trusts the whole file system. The write side
///     still uses the lexical decision alone until a later release; a link inside a write grant is
///     not yet a boundary.
///     </para>
///     <para>
///     <b>A delegated policy is composed with its parent.</b> <see cref="Narrowed"/> derives the
///     policy of a sub-agent that keeps this policy as its parent: a decision of the derived policy
///     is also the parent's, and the access opened for it has each parent's scope confirm the
///     file it opened. What the sub-agent can reach is therefore the intersection of independent
///     decisions, and no comparison of grant locations or deny patterns exists to be bypassed.
///     </para>
///     <para>
///     <b>Denial is a return value, not an exception.</b> A refused path is reported by returning
///     <see langword="false"/> with a denial message. An exception thrown at a model's tool call
///     ends the agent's turn and strands it with no way forward, whereas a returned denial lets the
///     model read the reason and choose a different path. No path a caller supplies — including none
///     at all — is reported as an exception; only programming errors such as a null grant are.
///     </para>
///     <para>
///     <b>Denials state what was asked, how it was interpreted, and what is permitted.</b> A denial
///     echoes the caller's input verbatim; when the input was a relative path it also states the
///     location that input was interpreted as, normalized and relative to the working directory, so
///     a silent wrong-target is impossible to miss; and it enumerates the granted locations with
///     their access levels, relative to the working directory, so the model learns the complete,
///     truthful map of where it may go instead of guessing. A denial never states the working
///     directory or a resolved target as a host absolute path: the relative map is fully
///     addressable, because relative requests are joined to the working directory and normalized
///     before containment is judged, and the transcript a denial joins leaves this process. Only a
///     grant with no relative form — one on another volume — is named absolutely.
///     </para>
///     <para>
///     <b>Two questions are answered of the policy as a whole.</b> Most of this type decides
///     individual paths, but a tool pack is handed the policy before it has any path to test.
///     <see cref="WorkingDirectoryIsGranted"/> tells it whether relative addressing is meaningful
///     at all here, and <see cref="AnyLocationIsWritable"/> tells it whether writing is possible
///     anywhere at all. Both are computed once at construction, and neither is a statement about
///     any particular path.
///     </para>
///     <para>
///     Instances are immutable after construction and are safe for concurrent use.
///     </para>
/// </remarks>
/// <example>
///     <para>
///     The common application shape: one working directory to anchor relative paths, and two
///     granted locations with different access. The workspace is granted read-only while a
///     separate session location is granted read-write, so the agent can read the user's documents
///     and write its artifacts somewhere else entirely.
///     </para>
///     <para>
///     <b>Note the dialect consequence, and read the transition hazard on the constructor
///     (<see cref="PathPolicy(string, IEnumerable{PathRule}, ToolLimits)"/>) before adding a second
///     location to an existing single-location application.</b> Because the working directory is
///     granted, results inside it are still reported as relative names; results in the session
///     location lie outside the anchor and are therefore reported as absolute paths. An application
///     that previously granted only its working directory will see that switch happen silently the
///     moment a second location is added, and nothing else warns it.
///     </para>
///     <code>
///     var workspace = Path.GetFullPath("workspace");
///     var session = Path.GetFullPath("session");
///
///     // The anchor grants nothing on its own; the read-only grant below is what permits reads.
///     var policy = new PathPolicy(
///         workingDirectory: workspace,
///         grants:
///         [
///             PathRule.ReadOnly(workspace),
///             PathRule.ReadWrite(session)
///         ]);
///
///     // Relative names anchor at the workspace whether or not the workspace is granted.
///     policy.TryResolveRead("notes.txt", out var readable, out var readDenial);
///
///     // A read opens the file under the policy's security level (level 3 by default).
///     using var access = policy.Open();
///     access.TryOpenRead("notes.txt", out var file, out var refusal);
///
///     // A write into the read-only workspace is denied; the denial enumerates the writable
///     // session location so the model can re-address the request rather than guess.
///     policy.TryResolveWrite("notes.txt", out _, out var writeDenial);
///
///     // Relative output is emitted only when the anchor is granted and the result lies within it.
///     var emitsRelative = policy.EmitRelative(readable ?? workspace, "notes.txt");
///     </code>
/// </example>
public sealed class PathPolicy
{
    /// <summary>
    ///     The literal strings a model supplies when it means "no path at all", which are
    ///     treated exactly as an omitted path is.
    /// </summary>
    /// <remarks>
    ///     A model whose tool schema marks an argument optional frequently sends the word its
    ///     own runtime uses for absence — observed in practice as the literal <c>"None"</c> —
    ///     rather than omitting the argument. Reading that as a file name refuses a request that
    ///     was well formed in every way the model could tell, so the recognized spellings are
    ///     named here once and treated as absence.
    /// </remarks>
    private static readonly string[] PlaceholderPaths = ["None", "null"];

    /// <summary>
    ///     The reason phrase of a refusal caused by a deny pattern.
    /// </summary>
    internal const string ProtectedPatternReason = "matches a protected pattern";

    /// <summary>
    ///     The remedy every deny-pattern refusal states, so the model knows what it can do next: choose
    ///     another file, or have the host narrow the pattern. It names no host path and no pattern.
    /// </summary>
    internal const string ProtectedPatternRemedy =
        "Choose a different file; a deny pattern the host configured withholds this name. "
        + "Ask the host to narrow the pattern if you need it.";

    /// <summary>
    ///     The grants, stored as an array so the exposed list cannot be mutated by a caller.
    /// </summary>
    private readonly PathRule[] _grants;

    /// <summary>
    ///     <see cref="WorkingDirectory"/> with a trailing directory separator, precomputed so the
    ///     "within the working directory" test performs no string arithmetic per request.
    /// </summary>
    private readonly string _workingDirectoryPrefix;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PathPolicy"/> class with the library's
    ///     documented resource ceilings.
    /// </summary>
    /// <remarks>
    ///     Delegates to the three-argument constructor with <see cref="ToolLimits.Default"/>, so a
    ///     host that has no opinion about ceilings still gets bounded ones.
    /// </remarks>
    /// <param name="workingDirectory">
    ///     The single location relative paths are anchored to. Required and non-empty; it carries
    ///     no permission of its own. Need not exist.
    /// </param>
    /// <param name="grants">
    ///     The permitted locations, each carrying its own access level. May be empty; individual
    ///     grants must be non-null.
    /// </param>
    /// <exception cref="ArgumentException">
    ///     Thrown when <paramref name="workingDirectory"/> is <see langword="null"/> or empty — a
    ///     programming error, because the application must supply the anchor and the library will
    ///     not guess one.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="grants"/> is <see langword="null"/> or contains a
    ///     <see langword="null"/> grant.
    /// </exception>
    public PathPolicy(string workingDirectory, IEnumerable<PathRule> grants)
        : this(workingDirectory, grants, ToolLimits.Default)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="PathPolicy"/> class with explicit resource
    ///     ceilings.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The working directory is required rather than defaulted. Anchoring a relative path at
    ///     the process working directory — a process-global value any code can mutate and every
    ///     agent in the process shares — would refuse legitimate requests while looking like a
    ///     containment decision, and would break the moment one application ran two agents needing
    ///     different anchors. A missing anchor is a programming error, so the constructor throws.
    ///     </para>
    ///     <para>
    ///     Grants may be empty. An empty grant set is a valid, fully-confined policy that permits
    ///     nothing; its denials say so plainly. The ceilings ride with the policy rather than being
    ///     passed per call so that every tool a host governs observes the same budget.
    ///     </para>
    ///     <para>
    ///     <b>Transition hazard.</b> An application that starts with a single granted working
    ///     directory gets the relative path dialect from its tools: a listing reports bare relative
    ///     names and the model imitates them. If that application later adds a second granted
    ///     location, paths under the second location can no longer be named relative to the working
    ///     directory, so tool output for them switches to the absolute dialect — and nothing else
    ///     warns the application that the move happened. This is by design (see the dialect rules on
    ///     the tools), but it is the one behavioral change an otherwise additive configuration
    ///     change causes, so it is called out here.
    ///     </para>
    /// </remarks>
    /// <param name="workingDirectory">
    ///     The single location relative paths are anchored to. Required and non-empty; it carries
    ///     no permission of its own. Need not exist.
    /// </param>
    /// <param name="grants">
    ///     The permitted locations, each carrying its own access level. May be empty; individual
    ///     grants must be non-null.
    /// </param>
    /// <param name="limits">
    ///     The ceilings every tool governed by this policy observes. Must not be null.
    /// </param>
    /// <exception cref="ArgumentException">
    ///     Thrown when <paramref name="workingDirectory"/> is <see langword="null"/> or empty.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="grants"/> or <paramref name="limits"/> is
    ///     <see langword="null"/>, or when <paramref name="grants"/> contains a
    ///     <see langword="null"/> grant.
    /// </exception>
    public PathPolicy(string workingDirectory, IEnumerable<PathRule> grants, ToolLimits limits)
        : this(workingDirectory, grants, limits, PathSecurity.Default)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="PathPolicy"/> class at a chosen security
    ///     level (2 or 3).
    /// </summary>
    /// <remarks>
    ///     Level 3 (<see cref="DemaConsulting.FileScope.LinkMode.Block"/>) is the default of the
    ///     shorter constructors. Level 2 follows a link only to a granted location. Level 1 has no
    ///     roots and is created with <see cref="Unrestricted"/>, so a
    ///     <see cref="PathSecurity"/> that follows links is refused here.
    /// </remarks>
    /// <param name="workingDirectory">
    ///     The single location relative paths are anchored to. Required and non-empty; it carries
    ///     no permission of its own. Need not exist.
    /// </param>
    /// <param name="grants">
    ///     The permitted locations, each carrying its own access level. May be empty; individual
    ///     grants must be non-null.
    /// </param>
    /// <param name="limits">
    ///     The ceilings every tool governed by this policy observes. Must not be null.
    /// </param>
    /// <param name="security">
    ///     How links, hard links and reduced guarantees are treated. Must not be null, and its
    ///     <see cref="PathSecurity.LinkMode"/> must not be <see cref="DemaConsulting.FileScope.LinkMode.Follow"/>.
    /// </param>
    /// <exception cref="ArgumentException">
    ///     Thrown when <paramref name="workingDirectory"/> is <see langword="null"/> or empty, or when
    ///     <paramref name="security"/> follows links (level 1 has no roots; use
    ///     <see cref="Unrestricted"/>).
    /// </exception>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="grants"/>, <paramref name="limits"/> or
    ///     <paramref name="security"/> is <see langword="null"/>, or when <paramref name="grants"/>
    ///     contains a <see langword="null"/> grant.
    /// </exception>
    public PathPolicy(
        string workingDirectory,
        IEnumerable<PathRule> grants,
        ToolLimits limits,
        PathSecurity security)
        : this(workingDirectory, grants, limits, RequireContained(security), unrestricted: false)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="PathPolicy"/> class; the one construction
    ///     path every public constructor and factory funnels through.
    /// </summary>
    /// <param name="workingDirectory">The single relative anchor.</param>
    /// <param name="grants">The permitted locations.</param>
    /// <param name="limits">The ceilings.</param>
    /// <param name="security">The security level.</param>
    /// <param name="unrestricted">Whether this is a level-1 policy.</param>
    /// <param name="parent">The policy this one narrows, or <see langword="null"/>.</param>
    private PathPolicy(
        string workingDirectory,
        IEnumerable<PathRule> grants,
        ToolLimits limits,
        PathSecurity security,
        bool unrestricted,
        PathPolicy? parent = null)
    {
        // A missing working directory is a programming error: the application must supply the
        // anchor, and there is no safe process-global value to assume in its place.
        ArgumentException.ThrowIfNullOrEmpty(workingDirectory);
        ArgumentNullException.ThrowIfNull(grants);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(security);

        // Copy the grants into private storage and reject a null grant, so a half-built policy
        // cannot exist and a caller cannot mutate the set after it is granted.
        _grants = grants.ToArray();
        if (Array.Exists(_grants, grant => grant is null))
        {
            throw new ArgumentNullException(nameof(grants), "Grants must not contain a null entry.");
        }

        Limits = limits;
        Security = security;
        IsUnrestricted = unrestricted;
        Parent = parent;
        HasDenyPatterns = Array.Exists(_grants, grant => grant.DenyPatterns.Count > 0);

        // Resolve the working directory once, here, so every later request pays only for
        // resolving its own path, and every comparison is real location against real location.
        WorkingDirectory = RealPathResolver.Resolve(workingDirectory);
        _workingDirectoryPrefix = WorkingDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? WorkingDirectory
            : WorkingDirectory + Path.DirectorySeparatorChar;

        // Whether the working directory is itself a permitted read location decides the output
        // dialect: relative names are emitted only when the anchor is granted. Computed once.
        WorkingDirectoryIsGranted = Permits(WorkingDirectory, requireWrite: false);

        // Whether any grant permits writing at all is a property of the policy as a whole, not of a
        // path. It decides whether a pack can usefully publish a tool that performs a write; a
        // policy that grants a read-only workspace and a writable session folder genuinely can
        // write, so it answers true. A narrowed policy can write only where its parent can too.
        AnyLocationIsWritable = Array.Exists(_grants, grant => grant.Access == AccessLevel.ReadWrite)
                                && (parent?.AnyLocationIsWritable ?? true);
    }

    /// <summary>
    ///     Gets the single location a relative request is anchored to.
    /// </summary>
    /// <remarks>
    ///     The sole relative anchor, and nothing else: it carries no permission. A relative path
    ///     resolves against this location whether or not this location is granted, and is then
    ///     subject to the grants like any other path. Exposed so a host can report the anchor to a
    ///     user and tests can state what a bare name resolves to. Resolved to its real location at
    ///     construction. Never null.
    /// </remarks>
    public string WorkingDirectory { get; }

    /// <summary>
    ///     Gets the permitted locations, each carrying its own access level.
    /// </summary>
    /// <remarks>
    ///     Zero or more grants. A read is permitted when any grant permits it; a write only when a
    ///     <see cref="AccessLevel.ReadWrite"/> grant permits it. The returned list is a read-only
    ///     view over internal storage and never changes for the lifetime of the policy.
    /// </remarks>
    public IReadOnlyList<PathRule> Grants => _grants;

    /// <summary>
    ///     Gets the ceilings every tool governed by this policy observes.
    /// </summary>
    /// <remarks>
    ///     Carried with the policy rather than supplied per call, so that every pack a host
    ///     attaches observes one budget rather than each inventing its own. Never null.
    /// </remarks>
    public ToolLimits Limits { get; }

    /// <summary>
    ///     Gets how strictly reads are confined: links, hard links and reduced guarantees.
    /// </summary>
    /// <remarks>
    ///     One level for the whole policy. A sub-agent inherits it and may only be stricter. Never
    ///     null; <see cref="PathSecurity.Default"/> (level 3) unless chosen otherwise.
    /// </remarks>
    public PathSecurity Security { get; }

    /// <summary>
    ///     Gets whether this is a level-1 policy: no roots, links followed.
    /// </summary>
    internal bool IsUnrestricted { get; }

    /// <summary>
    ///     Gets the policy this one was narrowed from, or <see langword="null"/> for a policy created
    ///     directly. Every decision of this policy is also a decision of its parent.
    /// </summary>
    internal PathPolicy? Parent { get; }

    /// <summary>
    ///     Gets whether any grant carries a denied pattern, so a read can skip the real-path filter
    ///     when none does.
    /// </summary>
    internal bool HasDenyPatterns { get; }

    /// <summary>
    ///     Creates a level-1 policy: the host trusts the whole file system, so there are no roots and
    ///     links are followed.
    /// </summary>
    /// <remarks>
    ///     Use it for a tool that runs as the user on their own files. The access level says whether
    ///     the agent may write as well as read; the denied patterns, which only narrow, are the one
    ///     way to keep credential material out of a wide read. The <see cref="Security"/> of the
    ///     result follows links and is the loosest level, so a child can only be as loose or
    ///     stricter.
    /// </remarks>
    /// <param name="workingDirectory">
    ///     The single location relative paths are anchored to. Required and non-empty.
    /// </param>
    /// <param name="access">Whether the agent may read only, or read and write.</param>
    /// <param name="denyPatterns">
    ///     Patterns denying any path whose file name or enclosing directory name matches; may be
    ///     <see langword="null"/>.
    /// </param>
    /// <param name="limits">
    ///     The ceilings every tool governed by this policy observes; omitted,
    ///     <see cref="ToolLimits.Default"/>.
    /// </param>
    /// <returns>A new level-1 policy.</returns>
    /// <exception cref="ArgumentException">
    ///     Thrown when <paramref name="workingDirectory"/> is <see langword="null"/> or empty, or when
    ///     a denied pattern is <see langword="null"/> or empty.
    /// </exception>
    public static PathPolicy Unrestricted(
        string workingDirectory,
        AccessLevel access,
        IEnumerable<string>? denyPatterns = null,
        ToolLimits? limits = null)
    {
        return new PathPolicy(
            workingDirectory,
            [PathRule.Unrestricted(access, denyPatterns)],
            limits ?? ToolLimits.Default,
            new PathSecurity { LinkMode = LinkMode.Follow },
            unrestricted: true);
    }

    /// <summary>
    ///     Derives a policy for a delegated agent that can reach nothing this policy cannot: every
    ///     read and write it permits is also permitted by this policy.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     <b>Narrowing is composition, not comparison.</b> The result keeps this policy as its parent,
    ///     and a request must pass the result's own grants and security level <em>and</em> this
    ///     policy's, each decided on the file the file system opened (see <see cref="Open"/>). Nothing
    ///     compares grant locations or deny patterns between the two, so a grant that lies outside the
    ///     parent, or leads there through a link, is inert and never wider; a deny pattern of the
    ///     parent keeps withholding in the child whether or not the child repeats it.
    ///     </para>
    ///     <para>
    ///     <b>What may change.</b> The result keeps the working directory and the limits. A security
    ///     level must be at least as strict as this policy's. Under a level-1 policy (no roots), stated
    ///     grants and a stricter level go together, or neither is stated. An <paramref name="access"/>
    ///     of <see cref="AccessLevel.ReadOnly"/> caps the whole result, stated grants included, at read
    ///     access; read-write may only be asked where this policy can write.
    ///     </para>
    /// </remarks>
    /// <param name="grants">
    ///     The locations the result permits, or <see langword="null"/> or empty to keep this policy's
    ///     grants. Each is still bounded by this policy's.
    /// </param>
    /// <param name="security">
    ///     The security level of the result, or <see langword="null"/> to keep this policy's.
    /// </param>
    /// <param name="access">
    ///     A cap on the access of the whole result, or <see langword="null"/> for none.
    /// </param>
    /// <returns>This policy when nothing differs; otherwise the narrowed policy.</returns>
    /// <exception cref="ArgumentException">
    ///     Thrown when <paramref name="security"/> is looser than this policy's, when stated grants and
    ///     a contained level do not go together under a level-1 policy, or when read-write access is
    ///     asked where this policy cannot write.
    /// </exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="grants"/> holds a null grant.</exception>
    public PathPolicy Narrowed(
        IEnumerable<PathRule>? grants = null,
        PathSecurity? security = null,
        AccessLevel? access = null)
    {
        PathRule[] stated = grants is null ? [] : [.. grants];
        var level = security ?? Security;

        if (!level.IsAtLeastAsStrictAs(Security))
        {
            throw new ArgumentException(
                "A narrowed policy may only be as strict as its parent or stricter, and this security "
                + "level is looser.",
                nameof(security));
        }

        // A level-1 policy has no roots, so a contained level needs the grants it is confined to, and
        // stated grants need a contained level to be confined by.
        if (IsUnrestricted && (stated.Length > 0) != (level.LinkMode != LinkMode.Follow))
        {
            throw new ArgumentException(
                "Under a policy that follows links (level 1), state grants together with a stricter "
                + "security level, or neither.",
                nameof(security));
        }

        if (access == AccessLevel.ReadWrite && !AnyLocationIsWritable)
        {
            throw new ArgumentException(
                "A narrowed policy cannot write where its parent cannot.",
                nameof(access));
        }

        var capsWrite = access == AccessLevel.ReadOnly && AnyLocationIsWritable;
        if (stated.Length == 0 && level.Equals(Security) && !capsWrite)
        {
            return this;
        }

        var narrowed = stated.Length == 0 ? _grants : stated;
        return new PathPolicy(
            WorkingDirectory,
            access == AccessLevel.ReadOnly ? narrowed.Select(grant => grant.AsReadOnly()) : narrowed,
            Limits,
            level,
            unrestricted: level.LinkMode == LinkMode.Follow,
            parent: this);
    }

    /// <summary>
    ///     Gets whether the working directory is itself a permitted read location.
    /// </summary>
    /// <remarks>
    ///     Decides the output dialect: a tool emits a name relative to the working directory only
    ///     when the anchor is granted and the result lies within it. When the anchor is not granted,
    ///     a relative name would name a location the model cannot actually reach, so output is
    ///     absolute instead. It is the standalone precondition <see cref="EmitRelative"/> applies
    ///     internally, and — unlike the other three helpers — it has no built-in consumer of its own
    ///     today: the built-in <c>file_list</c> tool reaches this same fact through
    ///     <see cref="EmitRelative"/>. It stays public as part of that same extensibility contract so
    ///     a third-party tool pack can inspect up front — before it has any result path to test —
    ///     whether relative addressing is meaningful at all in the current configuration, for example
    ///     to shape its tool description or to decide whether to offer the model relative examples.
    ///     That the built-in tools cross a package boundary to consume the rest of this contract is
    ///     what puts these members on the public surface; the exposure is not for any test or build
    ///     reason.
    /// </remarks>
    public bool WorkingDirectoryIsGranted { get; }

    /// <summary>
    ///     Gets whether any grant permits writing, anywhere.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     <b>The question is asked of the whole policy, never of a path.</b> It answers
    ///     <see langword="true"/> when at least one grant carries
    ///     <see cref="AccessLevel.ReadWrite"/>, whatever its root, whether or not that root is the
    ///     working directory, and whether or not that root exists. A policy granting a read-only
    ///     workspace and a read-write session location therefore answers <see langword="true"/>,
    ///     because it genuinely can write — just not where relative names land. The per-path form
    ///     of this question already exists as <see cref="TryResolveWrite"/>; asking that about the
    ///     working directory would be a different and, for this purpose, wrong question.
    ///     </para>
    ///     <para>
    ///     <b>Why it exists.</b> A tool pack receives the policy in
    ///     <c>IToolPack.CreateTools</c> before it has any path to test, and can use this to decide
    ///     which of its tools are worth publishing at all: a tool that can act only by writing,
    ///     under a policy holding no read-write grant anywhere, could only ever return a refusal,
    ///     so the pack withholds it rather than spending a declaration on it. There is
    ///     deliberately no companion question about reading. A grant is read-only or read-write,
    ///     so write access always implies read access, and a read tool could therefore be judged
    ///     unusable only under a policy carrying no grant at all — a policy that yields an agent
    ///     unable to touch a file however its tool list is trimmed. This is the
    ///     extensibility contract <see cref="WorkingDirectoryIsGranted"/> serves for the output
    ///     dialect, applied to publication.
    ///     </para>
    ///     <para>
    ///     <b>It is not a promise that any particular write will succeed.</b> A deny pattern,
    ///     containment, or the file system may still refuse a specific path. Deny patterns are
    ///     deliberately not consulted: whether they exclude everything a grant covers is not
    ///     statically decidable and depends on which files exist. Answering "the policy holds a
    ///     grant that could permit a write" is the correct conservative direction, because it can
    ///     only ever cause a tool to be published that a specific request might still be denied —
    ///     never the reverse. The failure mode is a denial the model can read and act on, not a
    ///     capability silently withheld.
    ///     </para>
    ///     <para>
    ///     <b>Write access is never inferred from read access.</b> The answer tests
    ///     <see cref="PathRule.Access"/> against <see cref="AccessLevel.ReadWrite"/> and nothing
    ///     else, so no number of read-only grants makes it <see langword="true"/>. An empty grant
    ///     set answers <see langword="false"/>. Computed once at construction and fixed for the
    ///     lifetime of the policy.
    ///     </para>
    /// </remarks>
    public bool AnyLocationIsWritable { get; }

    /// <summary>
    ///     Attempts to resolve a path for reading and to confirm some grant permits it.
    /// </summary>
    /// <remarks>
    ///     This is the single read decision in the library. Directory enumeration filters every
    ///     candidate through this same method, so a file that direct access would refuse can
    ///     never appear in a listing. A grant of either access level permits a read.
    /// </remarks>
    /// <param name="path">
    ///     The requested path. A relative path is interpreted against <see cref="WorkingDirectory"/>;
    ///     an absolute path is taken as given and remains subject to containment. An omitted, empty,
    ///     whitespace or placeholder path denotes the working directory itself. Need not exist.
    /// </param>
    /// <param name="realPath">
    ///     On success, the real location the caller may read; otherwise <see langword="null"/>.
    /// </param>
    /// <param name="denialMessage">
    ///     On refusal, a message stating what was asked for, how it was interpreted when it was
    ///     relative, and which locations are permitted; otherwise <see langword="null"/>.
    /// </param>
    /// <returns>
    ///     <see langword="true"/> when the read is permitted; otherwise <see langword="false"/>.
    /// </returns>
    public bool TryResolveRead(
        string? path,
        [NotNullWhen(true)] out string? realPath,
        [NotNullWhen(false)] out string? denialMessage)
    {
        return TryResolve(path, requireWrite: false, out realPath, out denialMessage);
    }

    /// <summary>
    ///     Attempts to resolve a path for writing and to confirm a read-write grant permits it.
    /// </summary>
    /// <remarks>
    ///     Consults only <see cref="AccessLevel.ReadWrite"/> grants. A path that is readable is not
    ///     thereby writable — the grants are independent, which is what makes a read-wide,
    ///     write-narrow configuration meaningful.
    /// </remarks>
    /// <param name="path">
    ///     The requested path, interpreted exactly as <see cref="TryResolveRead"/> interprets it.
    ///     Need not exist.
    /// </param>
    /// <param name="realPath">
    ///     On success, the real location the caller may write; otherwise <see langword="null"/>.
    /// </param>
    /// <param name="denialMessage">
    ///     On refusal, a message stating what was asked for, how it was interpreted when it was
    ///     relative, and which locations are permitted — including any read-only locations, shown
    ///     as such so the model learns why the write is refused there; otherwise
    ///     <see langword="null"/>.
    /// </param>
    /// <returns>
    ///     <see langword="true"/> when the write is permitted; otherwise <see langword="false"/>.
    /// </returns>
    public bool TryResolveWrite(
        string? path,
        [NotNullWhen(true)] out string? realPath,
        [NotNullWhen(false)] out string? denialMessage)
    {
        return TryResolve(path, requireWrite: true, out realPath, out denialMessage);
    }

    /// <summary>
    ///     Opens the read access of one tool call: the file system confines each file the tool opens
    ///     to the grants, at this policy's <see cref="PathSecurity"/> level.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Replaces the lexical listing and reading of earlier releases. The returned
    ///     <see cref="PathAccess"/> opens files (<see cref="PathAccess.TryOpenRead"/>), lists them
    ///     (<see cref="PathAccess.EnumerateFiles"/>) and resolves the references of a document
    ///     (<see cref="PathAccess.Resources"/>), and a listing never advertises a file that is
    ///     refused for its path, its link or its name; the same lexical decision
    ///     (<see cref="TryResolveRead"/>) runs first on every candidate. It is cheap to create and
    ///     is meant to be created per call and disposed. It never throws for a path or a file system
    ///     reason.
    ///     </para>
    /// </remarks>
    /// <param name="baseDirectory">
    ///     The folder relative references of a document resolve against; omitted, the working
    ///     directory.
    /// </param>
    /// <returns>The read access; the caller disposes it.</returns>
    public PathAccess Open(string? baseDirectory = null)
    {
        return new PathAccess(this, baseDirectory ?? WorkingDirectory, Scope.Create);
    }

    /// <summary>
    ///     Opens the read access with a caller-supplied scope factory, the seam a test uses to
    ///     simulate a file system (a network share, FAT) the machine does not have.
    /// </summary>
    /// <param name="baseDirectory">The folder relative references resolve against.</param>
    /// <param name="factory">Creates the file scope from the options the policy derives.</param>
    /// <returns>The read access; the caller disposes it.</returns>
    internal PathAccess OpenWith(string? baseDirectory, Func<ScopeOptions, Scope> factory)
    {
        return new PathAccess(this, baseDirectory ?? WorkingDirectory, factory);
    }

    /// <summary>
    ///     Lists the distinct locations a discovery listing (one made with no directory argument)
    ///     enumerates, one per grant.
    /// </summary>
    /// <remarks>
    ///     A rooted grant contributes its resolved location; an unrestricted grant, having no
    ///     bounded location to walk, contributes the working directory instead, so a discovery
    ///     listing against an unrestricted read grant still shows the anchor's contents. Duplicates
    ///     are removed so two grants over the same location produce one block. It is public because a
    ///     package boundary already crosses here: the built-in <c>file_list</c> tool
    ///     (<c>FileListTool</c>) consumes it from the separate Tools package to group a discovery
    ///     listing under one absolute header per location, and a third-party tool pack sits in
    ///     exactly the same position and needs the same grouping. Tools is only the first consumer,
    ///     not a privileged one, so the exposure follows from that design fact — not from any test or
    ///     build reason. See <see cref="EmitRelative"/> for the full extensibility contract.
    /// </remarks>
    /// <returns>The distinct real locations to enumerate for a discovery listing.</returns>
    public IReadOnlyList<string> DiscoveryRoots()
    {
        return _grants
            .Select(grant => grant.Root ?? WorkingDirectory)
            .Distinct(PathIdentity.Comparer)
            .ToList();
    }

    /// <summary>
    ///     Determines whether a tool should emit a result path relative to the working directory
    ///     rather than as an absolute path, mirroring the caller's dialect.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     <b>Part of the extensibility contract — a package boundary already crosses it.</b>
    ///     AgentKit's premise is that applications and third parties write their own tools, and any
    ///     tool that accepts or returns a path must follow the same dialect rules as the built-in
    ///     ones: mirror the caller, emit a relative name only when the working directory is granted
    ///     and the result lies within it, and treat a no-argument request as discovery. The evidence
    ///     that these rules belong on the public surface is that a package boundary already crosses
    ///     here: the built-in <c>file_list</c> tool (<c>FileListTool</c>) lives in the
    ///     separate Tools package and consumes Core's dialect rules from outside Core. Tools is not
    ///     privileged — it is simply the first consumer, and a third-party tool pack sits in exactly
    ///     the same position, needing exactly the same rules to stay consistent with the built-in
    ///     tools. Only tools that report locations need this contract: a tool that returns content
    ///     rather than paths — the built-in image reader, for one — has no dialect to mirror and
    ///     correctly consumes none of these members. The public exposure follows from that design
    ///     fact alone, not from any test or build reason.
    ///     </para>
    ///     <para>
    ///     A tool's output is a demonstration the model imitates, so a result is named in the
    ///     dialect of the request that produced it. A relative name is emitted only when three
    ///     things hold: the caller did not supply an absolute path (a relative or absent request),
    ///     the working directory is itself granted (so a relative name refers to a location the
    ///     model can actually reach), and the result lies within the working directory (so a
    ///     relative name can truthfully name it). When any fails, the absolute path is the only
    ///     truthful answer and the switch is visible.
    ///     </para>
    ///     <para>
    ///     The two edges are explicit rather than guessed. A request with no path at all establishes
    ///     the dialect — it is relative-eligible, so a single granted working directory establishes
    ///     the relative dialect. A result outside the anchor cannot be named relatively at all, so it
    ///     is emitted absolute even for a relative-style request.
    ///     </para>
    /// </remarks>
    /// <example>
    ///     A third-party tool emits paths in the same dialect as the built-in tools:
    ///     <code>
    ///     // A custom tool a host application composes into its own pack.
    ///     public string DescribeResult(PathPolicy policy, string? requested, string realResult)
    ///     {
    ///         // Treat a no-argument request as discovery, exactly as the built-in list tool does.
    ///         if (PathPolicy.IsDiscoveryRequest(requested))
    ///         {
    ///             return string.Join(", ", policy.DiscoveryRoots());
    ///         }
    ///
    ///         // Mirror the caller's dialect: a relative name only when it truthfully names a
    ///         // reachable location, otherwise the absolute path.
    ///         return policy.EmitRelative(realResult, requested)
    ///             ? Path.GetRelativePath(policy.WorkingDirectory, realResult)
    ///             : realResult;
    ///     }
    ///     </code>
    /// </example>
    /// <param name="resultRealPath">The resolved real location a tool is about to report.</param>
    /// <param name="callerInput">The path the caller supplied, or null when none was supplied.</param>
    /// <returns>
    ///     <see langword="true"/> to emit a working-directory-relative name; otherwise
    ///     <see langword="false"/> to emit an absolute path.
    /// </returns>
    public bool EmitRelative(string resultRealPath, string? callerInput)
    {
        return !IsAbsoluteRequest(callerInput)
               && WorkingDirectoryIsGranted
               && IsWithinWorkingDirectory(resultRealPath);
    }

    /// <summary>
    ///     Determines whether a request names an absolute path, which fixes the output dialect to
    ///     absolute regardless of what is granted.
    /// </summary>
    /// <remarks>
    ///     Absence (no path, or a placeholder) is deliberately <em>not</em> absolute: it is the
    ///     discovery case that establishes the dialect, and is relative-eligible.
    /// </remarks>
    /// <param name="callerInput">The path the caller supplied, or null when none was supplied.</param>
    /// <returns><see langword="true"/> when the request is an absolute path; otherwise <see langword="false"/>.</returns>
    private static bool IsAbsoluteRequest(string? callerInput)
    {
        return !IsAbsence(callerInput) && Path.IsPathRooted(callerInput!.Trim());
    }

    /// <summary>
    ///     Determines whether a resolved real path lies at or within the working directory.
    /// </summary>
    /// <param name="realPath">The resolved real location to test.</param>
    /// <returns><see langword="true"/> when the path is the working directory or beneath it.</returns>
    private bool IsWithinWorkingDirectory(string realPath)
    {
        return string.Equals(realPath, WorkingDirectory, PathIdentity.Comparison)
               || realPath.StartsWith(_workingDirectoryPrefix, PathIdentity.Comparison);
    }

    /// <summary>
    ///     Determines whether an exception represents a failure to resolve or reach a path, rather
    ///     than a defect that should be allowed to propagate.
    /// </summary>
    /// <remarks>
    ///     Enumerated explicitly rather than catching every exception so that genuine defects — a
    ///     null reference, an out-of-memory condition — still surface during development instead of
    ///     being silently reported to a model as a denied path.
    /// </remarks>
    /// <param name="exception">The exception to classify.</param>
    /// <returns>
    ///     <see langword="true"/> when the exception means the path could not be determined or
    ///     reached; otherwise <see langword="false"/>.
    /// </returns>
    private static bool IsResolutionFailure(Exception exception)
    {
        return exception is ArgumentException
            or IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or SecurityException;
    }

    /// <summary>
    ///     Resolves a path to its real location and confirms a grant of the required access permits
    ///     it, building a constructed denial when none does.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Both the read and write entry points funnel through this method so that resolution,
    ///     failure handling and denial construction exist in exactly one place. Sharing the
    ///     implementation is what guarantees that reads and writes differ only in which grants they
    ///     consult, and that read, write and list agree on aliasing and interpretation.
    ///     </para>
    ///     <para>
    ///     <b>The order of the steps is the contract.</b> The request is turned into an absolute
    ///     candidate (an absent request denotes the working directory; every relative request is
    ///     interpreted against the working directory first, with a bare segment matching one
    ///     grant's last path segment aliased to that grant only as a fallback, when the
    ///     working-directory interpretation does not name an existing path), normalized into an
    ///     absolute location with <c>.</c> and <c>..</c> collapsed, and only then tested for
    ///     containment. Making the path absolute before normalizing is what ensures a relative
    ///     path climbing out of a granted location with <c>..</c> is refused exactly as an
    ///     absolute one is.
    ///     </para>
    /// </remarks>
    /// <param name="path">The requested path; may be null, which denotes the working directory.</param>
    /// <param name="requireWrite">Whether a read-write grant is required; false consults every grant.</param>
    /// <param name="realPath">On success, the real location; otherwise <see langword="null"/>.</param>
    /// <param name="denialMessage">On refusal, the constructed reason; otherwise <see langword="null"/>.</param>
    /// <returns>
    ///     <see langword="true"/> when a grant of the required access permits the resolved path;
    ///     otherwise <see langword="false"/>.
    /// </returns>
    private bool TryResolve(
        string? path,
        bool requireWrite,
        [NotNullWhen(true)] out string? realPath,
        [NotNullWhen(false)] out string? denialMessage)
    {
        // Build the absolute candidate and remember how it was interpreted, so a denial can echo
        // the input and, when it was relative, state what it was interpreted as.
        var candidate = BuildCandidate(path, out var wasRelative, out var interpretedAbsolute);

        string resolved;
        try
        {
            // Normalize the absolute form so that containment is judged between two paths
            // spelled the same way; see RealPathResolver for what this does and does not do.
            resolved = RealPathResolver.Resolve(candidate);
        }
        catch (Exception exception) when (IsResolutionFailure(exception))
        {
            // A caller-supplied path the platform cannot express as a location - malformed
            // text, or a result longer than the platform permits - is refused. Denying the
            // unknown is the fail-safe reading, and it keeps the promise that no exception
            // escapes.
            realPath = null;
            denialMessage = BuildDenial(
                "could not be resolved to a real location",
                path,
                wasRelative,
                interpretedAbsolute);
            return false;
        }

        // Consult the grants: a read is permitted by any grant, a write only by a read-write one, and
        // a narrowed policy's parent must permit it too.
        if (Permits(resolved, requireWrite))
        {
            realPath = resolved;
            denialMessage = null;
            return true;
        }

        // No grant of the required access permits it. Classify the reason for the message, then
        // enumerate what is permitted so the model can re-address rather than guess.
        realPath = null;
        var reason = ClassifyDenial(resolved, requireWrite);
        denialMessage = BuildDenial(reason, path, wasRelative, interpretedAbsolute);
        return false;
    }

    /// <summary>
    ///     Determines whether a grant of the required access permits a resolved path, here and in every
    ///     parent policy.
    /// </summary>
    /// <param name="resolved">The resolved real path.</param>
    /// <param name="requireWrite">Whether a read-write grant is required.</param>
    /// <returns><see langword="true"/> when this policy and each of its parents permit the path.</returns>
    private bool Permits(string resolved, bool requireWrite)
    {
        return Applicable(requireWrite).Any(grant => grant.Allows(resolved))
               && (Parent?.Permits(resolved, requireWrite) ?? true);
    }

    /// <summary>
    ///     Selects the grants a decision consults: every grant for a read, only read-write grants
    ///     for a write.
    /// </summary>
    /// <param name="requireWrite">Whether a read-write grant is required.</param>
    /// <returns>The grants of the required access.</returns>
    private IEnumerable<PathRule> Applicable(bool requireWrite)
    {
        return _grants.Where(grant => !requireWrite || grant.Access == AccessLevel.ReadWrite);
    }

    /// <summary>
    ///     Chooses the reason phrase for a denial: a protected-pattern hit, a location that is
    ///     permitted but not for this access, or being outside every permitted location.
    /// </summary>
    /// <remarks>
    ///     A deny-pattern hit is reported as such because the file is withheld however it is
    ///     spelled. The remaining two are distinguished because they are different facts: a write
    ///     into a location a read-only grant covers is not "outside every permitted location", and
    ///     headlining it that way contradicts the grant list printed beneath it and hides the one
    ///     thing the model needs to know — that the place is right and the permission is not. Only
    ///     grants of the required access are consulted for the pattern test, matching which grants
    ///     the decision itself consulted; the containment test consults every grant, because that
    ///     is what makes "inside a permitted location" true.
    /// </remarks>
    /// <param name="resolved">The resolved real path that was refused.</param>
    /// <param name="requireWrite">Whether the decision required a read-write grant.</param>
    /// <returns>The reason phrase for the denial.</returns>
    private string ClassifyDenial(string resolved, bool requireWrite)
    {
        if (Applicable(requireWrite).Any(grant => grant.Deny.Matches(resolved)))
        {
            return ProtectedPatternReason;
        }

        // This policy's own grants permit it, so a parent is what refused it, and its reason applies.
        if (Parent is not null && Applicable(requireWrite).Any(grant => grant.Allows(resolved)))
        {
            return Parent.ClassifyDenial(resolved, requireWrite);
        }

        // Some grant permits this path, just not at the access the request needed. Reading is
        // permitted by any grant, so this can only arise for a write; stating it as a location
        // denial would be untrue.
        return _grants.Any(grant => grant.Allows(resolved))
            ? "inside a permitted location, but no grant there permits this access"
            : "outside every permitted location";
    }

    /// <summary>
    ///     Builds the absolute candidate path from the caller's request and records how it was
    ///     interpreted.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     An absent request denotes the working directory; an absolute request is taken as given.
    ///     Every relative request is first interpreted against the working directory — the
    ///     documented mechanism for interpreting a relative path — and that interpretation wins
    ///     whenever it resolves to an existing path. The bare-segment grant alias (a segment with
    ///     no separator that equals the last path segment of exactly one grant's location) is only
    ///     a fallback: it is considered solely for a bare segment whose working-directory
    ///     interpretation does not resolve to an existing path, so a model can still name a granted
    ///     location by its final folder name for input that could not have been a real relative
    ///     path. The alias is an ergonomic courtesy and must never override the documented
    ///     mechanism; demoting it eliminates the silent wrong-target case where a request for
    ///     <c>docs</c> — meaning the working directory's own <c>docs</c> folder — returned a
    ///     different granted <c>docs</c> location instead. An ambiguous bare segment matching two
    ///     or more grants is deliberately <em>not</em> aliased: <see cref="AliasGrant"/> returns
    ///     null, and the request falls through to the working-directory interpretation and is then
    ///     denied with every same-named location enumerated.
    ///     </para>
    ///     <para>
    ///     <paramref name="wasRelative"/> records whether an interpretation actually occurred — a
    ///     relative request joined to the working directory — so a denial reports the interpretation
    ///     only then, never for an absolute request and never for an alias that needs no
    ///     interpretation.
    ///     </para>
    /// </remarks>
    /// <param name="path">The caller's requested path; may be null.</param>
    /// <param name="wasRelative">
    ///     On return, true when the request was joined to the working directory (an interpretation
    ///     occurred); otherwise false.
    /// </param>
    /// <param name="interpretedAbsolute">
    ///     On return, the absolute location the request was interpreted as, used by a denial.
    /// </param>
    /// <returns>The absolute candidate path to resolve.</returns>
    private string BuildCandidate(string? path, out bool wasRelative, out string interpretedAbsolute)
    {
        // Absence, in every spelling: the working directory itself. No interpretation to report.
        if (IsAbsence(path))
        {
            wasRelative = false;
            interpretedAbsolute = WorkingDirectory;
            return WorkingDirectory;
        }

        var trimmed = path!.Trim();

        // An absolute request is taken as given; no interpretation occurred.
        if (Path.IsPathRooted(trimmed))
        {
            wasRelative = false;
            interpretedAbsolute = trimmed;
            return trimmed;
        }

        // Every relative request is FIRST interpreted against the working directory — the
        // documented mechanism for interpreting a relative path. This is the single "make
        // absolute against the anchor" step that lets a model say "notes.txt".
        var combined = Path.Combine(WorkingDirectory, trimmed);

        // The bare-segment grant alias is a FALLBACK only. The working-directory interpretation
        // is the documented mechanism, so it must win whenever it names a real path; a courtesy
        // for input a model guessed at must never override it. The alias is therefore considered
        // only for a bare segment whose working-directory interpretation does not resolve to an
        // existing path. An ambiguous alias (two or more matches) still returns null and falls
        // through to the working-directory interpretation and its enumerated denial.
        if (!ContainsSeparator(trimmed) && !CombinedPathExists(combined))
        {
            var aliased = AliasGrant(trimmed);
            if (aliased is not null)
            {
                // The alias resolves to a granted location; no working-directory interpretation.
                wasRelative = false;
                interpretedAbsolute = aliased;
                return aliased;
            }
        }

        // The working-directory interpretation stands: it named a real path, the request was not
        // a bare segment, or no single grant matched the alias.
        wasRelative = true;
        interpretedAbsolute = NormalizeInterpretedPath(combined);   // report a navigable location
        return combined;                                            // candidate to resolve is unchanged
    }

    /// <summary>
    ///     Lexically normalizes the absolute location a relative request was interpreted as, so a
    ///     denial reports a navigable path rather than one still carrying "." or ".." segments.
    /// </summary>
    /// <remarks>
    ///     Normalization is lexical only — it collapses "." and ".." against the already-absolute
    ///     input and does not touch the file system. Only the reported value is normalized; the
    ///     candidate handed to the resolver is unchanged, so containment is unaffected. Because
    ///     the path is caller-controlled, normalization can throw on malformed input (invalid
    ///     characters, an over-long result); a denial must never throw, so the same
    ///     resolution-class failures <see cref="IsResolutionFailure"/> recognizes fall back to
    ///     the un-normalized value.
    /// </remarks>
    /// <param name="interpreted">The working-directory-combined absolute path to normalize for a denial.</param>
    /// <returns>The lexically normalized path, or the original value when normalization fails.</returns>
    private static string NormalizeInterpretedPath(string interpreted)
    {
        try
        {
            return Path.GetFullPath(interpreted);
        }
        catch (Exception exception) when (IsResolutionFailure(exception))
        {
            // A caller-supplied path that cannot be normalized still yields a denial; reporting the
            // un-normalized interpretation is the fail-safe reading and keeps the non-throwing contract.
            return interpreted;
        }
    }

    /// <summary>
    ///     Reports whether a working-directory-combined candidate names an existing file or
    ///     directory, the existence probe that decides whether a bare-segment alias is even
    ///     considered.
    /// </summary>
    /// <remarks>
    ///     The probe is an existence check only — it never opens or reads the path — and it
    ///     decides candidate selection only, never containment: a probed path that exists is still
    ///     subject to the unchanged normalization and grant test. Any failure to
    ///     determine existence is treated as "does not exist" so the probe can never throw out of
    ///     <see cref="BuildCandidate"/>; falling back to the alias for an indeterminate path is the
    ///     same fail-safe reading used for a genuinely missing one.
    /// </remarks>
    /// <param name="combined">The working-directory-combined candidate to probe.</param>
    /// <returns><see langword="true"/> when the path exists; otherwise <see langword="false"/>.</returns>
    private static bool CombinedPathExists(string combined)
    {
        try
        {
            return Path.Exists(combined);
        }
        catch (Exception exception) when (IsResolutionFailure(exception))
        {
            return false;
        }
    }

    /// <summary>
    ///     Returns the resolved location of the one grant whose final path segment equals the given
    ///     bare segment, or <see langword="null"/> when none or more than one match.
    /// </summary>
    /// <remarks>
    ///     Matching exactly one grant is deliberate. Aliasing an ambiguous segment to one of several
    ///     same-named locations is the silent wrong-target failure this model exists to prevent, so
    ///     ambiguity returns null and the request falls through to the ordinary reading and its
    ///     enumerated denial, which lists every same-named location. Only rooted grants have a final
    ///     segment to match.
    /// </remarks>
    /// <param name="segment">The bare input segment to match against grant locations.</param>
    /// <returns>The single matching grant's resolved location, or null when not exactly one matches.</returns>
    private string? AliasGrant(string segment)
    {
        // Match at most two distinct locations: exactly one is an alias, two or more is ambiguous.
        var matches = _grants
            .Where(grant => grant.Root is not null)
            .Select(grant => grant.Root!)
            .Where(root => string.Equals(LastSegment(root), segment, PathIdentity.Comparison))
            .Distinct(PathIdentity.Comparer)
            .Take(2)
            .ToList();

        return matches.Count == 1 ? matches[0] : null;
    }

    /// <summary>
    ///     Returns the final path segment of a resolved location, ignoring any trailing separator.
    /// </summary>
    /// <param name="root">The resolved location.</param>
    /// <returns>The location's last path segment.</returns>
    private static string LastSegment(string root)
    {
        return Path.GetFileName(
            root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
    }

    /// <summary>
    ///     Builds a denial message stating what was asked for, how it was interpreted when that
    ///     happened, and which locations are permitted, without stating any host location the
    ///     model was not already given.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The three parts appear in order: the requested input echoed verbatim; the interpreted
    ///     location, present only when a relative request was joined to the working directory, so
    ///     an interpretation is never reported that did not occur and the interpretation is never
    ///     reported on its own; and the permitted locations, each with its access level, or a
    ///     statement that none are permitted.
    ///     </para>
    ///     <para>
    ///     The interpretation and the permitted locations are both stated relative to the working
    ///     directory, in the form a model addresses them, so the map stays complete and directly
    ///     usable while the working directory's absolute location and the host's layout never
    ///     appear in the transcript. A grant with no relative form (another volume) is the one
    ///     location named absolutely; see <see cref="PathRule.Describe(string)"/>.
    ///     </para>
    /// </remarks>
    /// <param name="reason">The reason phrase for the denial.</param>
    /// <param name="path">The caller's requested path; may be null.</param>
    /// <param name="wasRelative">Whether the request was interpreted against the working directory.</param>
    /// <param name="interpretedAbsolute">The absolute location the request was interpreted as.</param>
    /// <returns>The constructed denial message.</returns>
    private string BuildDenial(
        string reason,
        string? path,
        bool wasRelative,
        string interpretedAbsolute)
    {
        var builder = new StringBuilder();
        builder.Append("Denied: ").Append(reason).Append('.');

        // A protected name cannot be fixed by re-addressing it, so the refusal states what can be done.
        if (reason == ProtectedPatternReason)
        {
            builder.Append(' ').Append(ProtectedPatternRemedy);
        }

        // (a) What was asked for, echoed verbatim; a stand-in when nothing was supplied.
        var echo = IsAbsence(path) ? "(no path — the working directory)" : $"\"{path}\"";
        builder.Append('\n').Append("Requested: ").Append(echo);

        // (b) What it was interpreted as, only when a relative request was actually interpreted,
        // expressed relative to the working directory rather than as a host location.
        if (wasRelative)
        {
            builder.Append('\n')
                .Append("Interpreted as: ")
                .Append(RelativeToWorkingDirectory(interpretedAbsolute, path!))
                .Append(" (relative to the working directory)");
        }

        // (c) What is actually permitted, enumerated with access levels.
        if (_grants.Length == 0)
        {
            builder.Append('\n').Append("No locations are permitted.");
        }
        else
        {
            builder.Append('\n').Append("Permitted locations (relative to the working directory):");
            foreach (var grant in _grants)
            {
                builder.Append('\n').Append("  - ").Append(grant.Describe(WorkingDirectory));
            }
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Expresses the location a relative request was interpreted as relative to the working
    ///     directory, normalized and with forward slashes.
    /// </summary>
    /// <remarks>
    ///     The interpretation is reported so a silent wrong target is impossible to miss — for
    ///     example <c>a/../../outside/x</c> is stated as <c>../outside/x</c>. Expressing it relative
    ///     to the working directory keeps that value without disclosing where the working directory
    ///     is. The input is caller-controlled, so a value the platform cannot relativize falls back
    ///     to the request as supplied, keeping the non-throwing contract. This is reached only for a
    ///     non-rooted request combined with the working directory, so the interpretation always
    ///     shares the working directory's root and the relative path returned is never rooted; no
    ///     guard against a rooted result is needed.
    /// </remarks>
    /// <param name="interpretedAbsolute">The normalized absolute interpretation.</param>
    /// <param name="requested">The relative request exactly as supplied.</param>
    /// <returns>The interpretation relative to the working directory.</returns>
    private string RelativeToWorkingDirectory(string interpretedAbsolute, string requested)
    {
        try
        {
            return Path.GetRelativePath(WorkingDirectory, interpretedAbsolute)
                .Replace(Path.DirectorySeparatorChar, '/');
        }
        catch (Exception exception) when (IsResolutionFailure(exception))
        {
            return requested.Trim().Replace('\\', '/');
        }
    }

    /// <summary>
    ///     Rejects a security level that has no roots, which only <see cref="Unrestricted"/> creates.
    /// </summary>
    /// <param name="security">The requested security.</param>
    /// <returns><paramref name="security"/>, when it is level 2 or 3.</returns>
    private static PathSecurity RequireContained(PathSecurity security)
    {
        ArgumentNullException.ThrowIfNull(security);

        if (security.LinkMode == LinkMode.Follow)
        {
            throw new ArgumentException(
                "Level 1 has no roots and follows links; use PathPolicy.Unrestricted.",
                nameof(security));
        }

        return security;
    }

    /// <summary>
    ///     Names a location relative to the working directory, in the form a denial uses, so no host
    ///     layout is disclosed; a location with no relative form is named absolutely.
    /// </summary>
    /// <param name="absolute">The absolute location.</param>
    /// <returns>The relative form with forward slashes, or the absolute path.</returns>
    internal string DescribeLocation(string absolute)
    {
        try
        {
            var relative = Path.GetRelativePath(WorkingDirectory, absolute);
            return Path.IsPathRooted(relative) ? absolute : relative.Replace(Path.DirectorySeparatorChar, '/');
        }
        catch (Exception exception) when (IsResolutionFailure(exception))
        {
            return absolute;
        }
    }

    /// <summary>
    ///     Determines whether a directory request means "no directory": absent, empty, whitespace,
    ///     or a placeholder spelling. Such a request lists every permitted location rather than one.
    /// </summary>
    /// <remarks>
    ///     It is public because a package boundary already crosses here: the built-in
    ///     <c>file_list</c> tool (<c>FileListTool</c>) consumes it from the separate Tools
    ///     package so that a custom tool and the policy never disagree about what "no argument"
    ///     means, and a third-party tool pack sits in exactly the same position and needs the same
    ///     agreement. Tools is only the first consumer, not a privileged one, so the exposure follows
    ///     from that design fact — not from any test or build reason. See <see cref="EmitRelative"/>
    ///     for the full extensibility contract.
    /// </remarks>
    /// <param name="directory">The directory the caller supplied; may be null.</param>
    /// <returns><see langword="true"/> when the request denotes no directory; otherwise <see langword="false"/>.</returns>
    public static bool IsDiscoveryRequest(string? directory)
    {
        return IsAbsence(directory);
    }

    /// <summary>
    ///     Determines whether a request means "no path": absent, empty, whitespace, or one of the
    ///     spellings a model's own runtime prints for absence.
    /// </summary>
    /// <remarks>
    ///     A tool call carrying no path, an empty path, or the literal word its runtime prints for
    ///     absence all mean the working directory. Recognizing them here — once, in the single
    ///     decision point — means every entry point agrees, and no tool has to invent its own
    ///     reading.
    /// </remarks>
    /// <param name="path">The path the caller supplied; may be null.</param>
    /// <returns><see langword="true"/> when the request denotes no path; otherwise <see langword="false"/>.</returns>
    private static bool IsAbsence(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        var trimmed = path.Trim();
        return PlaceholderPaths.Any(
            placeholder => string.Equals(trimmed, placeholder, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Determines whether a request contains a directory separator, which disqualifies it from
    ///     being read as a bare-segment grant alias.
    /// </summary>
    /// <param name="path">The trimmed request text.</param>
    /// <returns><see langword="true"/> when the text contains either separator character.</returns>
    private static bool ContainsSeparator(string path)
    {
        return path.Contains(Path.DirectorySeparatorChar) || path.Contains(Path.AltDirectorySeparatorChar);
    }
}
