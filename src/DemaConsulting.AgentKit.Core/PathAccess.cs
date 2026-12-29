using System.Diagnostics.CodeAnalysis;
using System.IO.Enumeration;
using DemaConsulting.FileScope;

namespace DemaConsulting.AgentKit.Core;

/// <summary>
///     The kind of refusal a <see cref="PathRefusal"/> reports, so a tool can keep its own wording
///     for a file that is missing or is not a file while passing every other refusal through.
/// </summary>
public enum PathRefusalKind
{
    /// <summary>
    ///     The path is refused: outside the grants, a protected name, a link, a hard-linked file, a
    ///     location with reduced guarantees, or an unusable path.
    /// </summary>
    Denied,

    /// <summary>
    ///     The path is permitted but names nothing.
    /// </summary>
    NotFound,

    /// <summary>
    ///     The path is permitted and exists, but is not a regular file (for example a directory).
    /// </summary>
    NotAFile
}

/// <summary>
///     Why a read was refused, with a message that states how to resolve it.
/// </summary>
/// <param name="Reason">The denial reason a tool reports to the model.</param>
/// <param name="Kind">Which kind of refusal this is.</param>
/// <param name="Message">
///     The explanation for the model. It names paths as the model wrote them or relative to the
///     working directory, never as a host absolute path, and says how to resolve the refusal.
/// </param>
public sealed record PathRefusal(DenialReason Reason, PathRefusalKind Kind, string Message)
{
    /// <summary>
    ///     Builds the tool result for this refusal.
    /// </summary>
    /// <param name="notFoundMessage">
    ///     The tool's own text for a missing file, or <see langword="null"/> to use
    ///     <see cref="Message"/>.
    /// </param>
    /// <param name="notAFileMessage">
    ///     The tool's own text for a path that is not a file, or <see langword="null"/> to use
    ///     <see cref="Message"/>.
    /// </param>
    /// <returns>The denial result a tool returns to the model.</returns>
    public object ToResult(string? notFoundMessage = null, string? notAFileMessage = null)
    {
        var message = Kind switch
        {
            PathRefusalKind.NotFound => notFoundMessage ?? Message,
            PathRefusalKind.NotAFile => notAFileMessage ?? Message,
            _ => Message
        };

        return ToolResult.Denied(Reason, message);
    }
}

/// <summary>
///     A file a <see cref="PathAccess"/> opened for reading: the stream, and the path to report to
///     the model.
/// </summary>
/// <remarks>
///     Dispose it to release the handle. The file system confined the open to the grants, so a tool
///     reads this stream and makes no path decision of its own.
/// </remarks>
public sealed class PathFile : IDisposable
{
    /// <summary>
    ///     The note a tool adds to a result read with reduced guarantees.
    /// </summary>
    public const string ReducedGuaranteesNote =
        "Note: this was read with reduced guarantees (a network share, a FAT file system or a file "
        + "system not known to be local), so the confinement checks are weaker here.";

    private readonly ScopedFile _file;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PathFile"/> class.
    /// </summary>
    /// <param name="file">The opened file.</param>
    /// <param name="path">The lexical absolute path the policy resolved.</param>
    /// <param name="reducedGuarantees">
    ///     Whether this file or any parent policy's check ran with reduced guarantees.
    /// </param>
    internal PathFile(ScopedFile file, string path, bool reducedGuarantees)
    {
        _file = file;
        Path = path;
        ReducedGuarantees = reducedGuarantees;
    }

    /// <summary>
    ///     Gets the absolute path the policy resolved the request to, as spelled (never the real
    ///     location a link leads to), for reporting to the model.
    /// </summary>
    public string Path { get; }

    /// <summary>
    ///     Gets the readable, seekable stream over the file.
    /// </summary>
    public Stream Stream => _file.Stream;

    /// <summary>
    ///     Gets the length of the file in bytes when it was opened.
    /// </summary>
    public long Length => _file.Length;

    /// <summary>
    ///     Gets whether the file was opened with reduced guarantees, which the host accepted with
    ///     <see cref="PathSecurity.AcceptReducedGuarantees"/>.
    /// </summary>
    public bool ReducedGuarantees { get; }

    /// <summary>
    ///     Releases the file handle.
    /// </summary>
    public void Dispose()
    {
        _file.Dispose();
    }
}

/// <summary>
///     The read access of one tool call: the policy's grants applied by the file system to each file
///     a tool opens, so a link, a hard link or a changed folder cannot carry a read outside them.
/// </summary>
/// <remarks>
///     <para>
///     <b>One per tool call.</b> <see cref="PathPolicy.Open"/> creates it, the tool reads through it
///     and disposes it. It owns one read-only file scope over every granted location (read-write
///     grants included) at the policy's <see cref="PathSecurity"/> level, so a grant it reads from
///     carries access only. It never throws for a path or a file system reason: every refusal is a
///     <see cref="PathRefusal"/> the tool returns to the model.
///     </para>
///     <para>
///     <b>Two checks, in order.</b> The policy's lexical decision runs first on the path as written
///     (grants, deny patterns, the denial map the model already knows). Then the file system opens
///     the file under the chosen level and decides on the file it actually opened. Finally the deny
///     patterns are applied once more, ignoring case, to the real path of the opened file, below the
///     real root of a grant; this filter only narrows what the level allows. It is AgentKit's own: the
///     file system library offers none at level 1 and, for now, none at all.
///     </para>
///     <para>
///     <b>A delegated policy is checked through its parent.</b> A policy made with
///     <see cref="PathPolicy.Narrowed"/> has a parent, and the access holds one access for each parent.
///     After the file system opened the file for the delegated policy's own roots, each parent scope
///     is asked about the same path (a metadata query, no second content open) and must allow it and
///     report the same real path, and each level's deny patterns are applied to that real path. The
///     read is therefore allowed only where every level allows it, whatever grants the delegated
///     policy states, and a stricter level at any depth wins on every axis. A level-1 parent has no
///     roots and contributes only its deny patterns.
///     </para>
///     <para>
///     <b>Fail closed.</b> A location that does not exist is not granted until it does. When no
///     granted location exists, or the scope cannot be created (a network share, a FAT file system
///     or one not known to be local without <see cref="PathSecurity.AcceptReducedGuarantees"/>),
///     every later call returns that refusal. A refusal never discloses a host absolute path.
///     </para>
/// </remarks>
public sealed class PathAccess : IDisposable
{
    private readonly PathPolicy _policy;

    private readonly Scope? _reader;

    private readonly PathRefusal? _failure;

    private readonly List<string> _missingRoots = [];

    private readonly Lazy<(PathRule Rule, string? RealRoot)[]> _realRules;

    private readonly PathAccess? _parent;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PathAccess"/> class.
    /// </summary>
    /// <param name="policy">The policy whose grants and level apply.</param>
    /// <param name="baseDirectory">The folder relative references resolve against.</param>
    /// <param name="factory">Creates the scope; the seam a test uses to simulate a file system.</param>
    internal PathAccess(PathPolicy policy, string baseDirectory, Func<ScopeOptions, Scope> factory)
    {
        _policy = policy;
        _realRules = new Lazy<(PathRule, string?)[]>(ResolveRealRules);
        _parent = policy.Parent is null ? null : new PathAccess(policy.Parent, baseDirectory, factory);

        var security = policy.Security;
        var roots = new List<string>();
        foreach (var root in policy.Grants.Select(grant => grant.Root))
        {
            if (root is null)
            {
                continue;
            }

            if (!Path.Exists(root))
            {
                _missingRoots.Add(root);
            }
            else if (!roots.Contains(root, PathIdentity.Comparer))
            {
                roots.Add(root);
            }
        }

        if (!policy.IsUnrestricted && roots.Count == 0)
        {
            _failure = new PathRefusal(
                DenialReason.PathNotPermitted,
                PathRefusalKind.Denied,
                policy.Grants.Count == 0
                    ? "No locations are permitted."
                    : "None of the permitted locations exists yet (" + DescribeRoots(_missingRoots)
                      + "). A location is not granted until it exists; create it.");
            return;
        }

        try
        {
            _reader = factory(new ScopeOptions
            {
                BaseDirectory = baseDirectory,
                LinkMode = security.LinkMode,
                Roots = roots,
                ReadOnly = true,
                AllowHardLinks = security.AllowHardLinks,
                AcceptReducedGuarantees = security.AcceptReducedGuarantees
            });
        }
        catch (Exception exception) when (exception is PathException or PathAccessException)
        {
            _failure = new PathRefusal(
                DenialReason.PathNotPermitted,
                PathRefusalKind.Denied,
                DescribeCreationFailure(exception));
        }
    }

    /// <summary>
    ///     Gets the resolver a document renderer reads the files a document references through, so a
    ///     reference is held to the same level and grants as a file a tool opens.
    /// </summary>
    /// <remarks>
    ///     A refused reference carries the same level-aware explanation a refused read does. When the
    ///     access could not be created, every reference is refused with that explanation.
    /// </remarks>
    /// <value>A resolver that lives until this access is disposed.</value>
    public IResourceResolver Resources
    {
        get
        {
            if (_reader is null)
            {
                return new RefusingResources(_failure!);
            }

            return new RewritingResources(this, _reader.Filter(DenyReference));
        }
    }

    /// <summary>
    ///     Opens a file for reading if the policy and the file system both permit it.
    /// </summary>
    /// <param name="path">
    ///     The requested path, interpreted exactly as <see cref="PathPolicy.TryResolveRead"/>
    ///     interprets it.
    /// </param>
    /// <param name="file">On success, the opened file; otherwise <see langword="null"/>.</param>
    /// <param name="refusal">On refusal, the reason and how to resolve it; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the file was opened; otherwise <see langword="false"/>.</returns>
    public bool TryOpenRead(
        string? path,
        [NotNullWhen(true)] out PathFile? file,
        [NotNullWhen(false)] out PathRefusal? refusal)
    {
        file = null;

        // The lexical decision first: the denial map and deny patterns the model already knows.
        if (!_policy.TryResolveRead(path, out var resolved, out var denial))
        {
            refusal = new PathRefusal(DenialReason.PathNotPermitted, PathRefusalKind.Denied, denial);
            return false;
        }

        if (_reader is null)
        {
            refusal = _failure!;
            return false;
        }

        if (!_reader.TryOpenRead(resolved, out var scoped, out var decision))
        {
            refusal = Refuse(decision, resolved);
            return false;
        }

        // Every parent policy must agree on the file actually opened; its refusal is its own.
        if (!ParentsConfirm(resolved, scoped.FinalPath, out var reduced, out refusal))
        {
            scoped.Dispose();
            return false;
        }

        // The deny patterns once more, on the real path of the file actually opened.
        if (DeniedOnRealPath(scoped.FinalPath))
        {
            scoped.Dispose();
            refusal = ProtectedPattern(resolved);
            return false;
        }

        file = new PathFile(scoped, resolved, scoped.ReducedGuarantees || reduced);
        refusal = null;
        return true;
    }

    /// <summary>
    ///     Lists the files beneath a directory that a read would permit, as the paths a read accepts.
    /// </summary>
    /// <remarks>
    ///     A link is never entered. A link to a file is listed only when this policy's level follows
    ///     it and every parent policy confirms the file it leads to, exactly as a read does. A
    ///     refused or missing directory, and every refused or unreadable
    ///     entry, yields nothing rather than an error, so a caller can list freely. A hard-linked
    ///     file is listed and refused when read (levels 2 and 3 without
    ///     <see cref="PathSecurity.AllowHardLinks"/>).
    /// </remarks>
    /// <param name="directory">
    ///     The directory to list, interpreted as <see cref="PathPolicy.TryResolveRead"/> interprets a
    ///     path; omitted denotes the working directory.
    /// </param>
    /// <param name="searchPattern">The file-name pattern to match, for example <c>*.txt</c>.</param>
    /// <returns>The absolute paths of the permitted files.</returns>
    /// <exception cref="ArgumentException">
    ///     Thrown when <paramref name="searchPattern"/> is <see langword="null"/> or empty.
    /// </exception>
    public IEnumerable<string> EnumerateFiles(string? directory, string searchPattern)
    {
        ArgumentException.ThrowIfNullOrEmpty(searchPattern);

        var found = new List<string>();
        if (_reader is not null && _policy.TryResolveRead(directory, out var root, out _))
        {
            Walk(root, searchPattern, found);
        }

        return found;
    }

    /// <summary>
    ///     Releases the file scope.
    /// </summary>
    public void Dispose()
    {
        _reader?.Dispose();
        _parent?.Dispose();
    }

    /// <summary>
    ///     Asks every parent policy's scope about the entry a delegated policy opened: each must allow
    ///     the path and report the same real path, so a root that leads outside a parent yields nothing.
    /// </summary>
    /// <remarks>
    ///     A metadata query on the parent's own scope, nearest parent first; no content is opened and
    ///     nothing is remembered between calls. A level-1 parent has no roots and cannot refuse here.
    ///     A real path that differs between the two scopes means the entry changed between the two
    ///     lookups, so the read is refused.
    /// </remarks>
    /// <param name="path">The resolved path as spelled.</param>
    /// <param name="realPath">The real path of the entry the child's scope opened.</param>
    /// <param name="reduced">Whether any parent's query ran with reduced guarantees.</param>
    /// <param name="refusal">On failure, the refusing parent's refusal.</param>
    /// <returns><see langword="true"/> when every parent agrees.</returns>
    private bool ParentsConfirm(
        string path,
        string realPath,
        out bool reduced,
        [NotNullWhen(false)] out PathRefusal? refusal)
    {
        reduced = false;
        refusal = null;
        for (var parent = _parent; parent is not null; parent = parent._parent)
        {
            if (parent._failure is not null)
            {
                refusal = parent._failure;
                return false;
            }

            if (parent._policy.IsUnrestricted)
            {
                continue;
            }

            if (!parent._reader!.TryGetInfo(path, out var info, out var decision))
            {
                refusal = parent.Refuse(decision, path);
                return false;
            }

            if (!PathIdentity.Comparer.Equals(info.FinalPath, realPath))
            {
                refusal = Denied(
                    $"'{Show(path)}' changed while its location was being checked. Try again.");
                return false;
            }

            reduced |= info.ReducedGuarantees;
        }

        return true;
    }

    /// <summary>
    ///     Lists one folder and recurses into its subfolders, adding each permitted file.
    /// </summary>
    /// <param name="directory">The absolute path of the folder, as spelled.</param>
    /// <param name="searchPattern">The file-name pattern.</param>
    /// <param name="found">Receives the permitted files.</param>
    private void Walk(string directory, string searchPattern, List<string> found)
    {
        if (!_reader!.TryList(directory, out var listing, out _)
            || !ParentsConfirm(directory, listing.FinalPath, out _, out _))
        {
            return;
        }

        foreach (var entry in listing)
        {
            var path = Path.Combine(directory, entry.Name);
            var realPath = Path.Combine(listing.FinalPath, entry.Name);

            switch (entry.Kind)
            {
                case EntryKind.Folder:
                    // A folder a deny pattern names is not entered: nothing beneath it could be read.
                    if (_policy.TryResolveRead(path, out var folder, out _))
                    {
                        Walk(folder, searchPattern, found);
                    }

                    break;

                case EntryKind.File when MatchesName(searchPattern, entry.Name):
                    AddIfPermitted(path, realPath, found);
                    break;

                case EntryKind.Link when MatchesName(searchPattern, entry.Name):
                    // A link is never entered; one that leads to a file is listed when the level follows
                    // it and every parent policy agrees on that file, so a listing never names what
                    // the composed read (TryOpenRead) would refuse.
                    if (_reader.TryGetInfo(path, out var info, out _)
                        && info.Kind == EntryKind.File
                        && ParentsConfirm(path, info.FinalPath, out _, out _))
                    {
                        AddIfPermitted(path, info.FinalPath, found);
                    }

                    break;
            }
        }
    }

    /// <summary>
    ///     Adds a candidate when the lexical decision and the real-path filter both permit it.
    /// </summary>
    /// <param name="path">The candidate as spelled.</param>
    /// <param name="realPath">The candidate's real path.</param>
    /// <param name="found">Receives the permitted file.</param>
    private void AddIfPermitted(string path, string realPath, List<string> found)
    {
        if (_policy.TryResolveRead(path, out var resolved, out _) && !DeniedOnRealPath(realPath))
        {
            found.Add(resolved);
        }
    }

    /// <summary>
    ///     Determines whether a file name matches the search pattern, as the file system matches.
    /// </summary>
    /// <param name="searchPattern">The pattern.</param>
    /// <param name="name">The file name.</param>
    /// <returns><see langword="true"/> on a match.</returns>
    private static bool MatchesName(string searchPattern, string name)
    {
        return FileSystemName.MatchesSimpleExpression(
            searchPattern,
            name,
            PathIdentity.Comparison == StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Resolves the real root of every grant once, so the real-path filter can tell which grant
    ///     contains a file.
    /// </summary>
    /// <returns>Each grant with its real root, or <see langword="null"/> for an unrestricted grant.</returns>
    private (PathRule, string?)[] ResolveRealRules()
    {
        var rules = new List<(PathRule, string?)>();
        foreach (var grant in _policy.Grants)
        {
            if (grant.Root is null)
            {
                rules.Add((grant, null));
            }
            else if (_reader is not null && _reader.TryGetRealPath(grant.Root, out var real, out _))
            {
                rules.Add((grant, real));
            }
        }

        return [.. rules];
    }

    /// <summary>
    ///     Determines whether the deny patterns of this policy or of any parent withhold a real path:
    ///     true unless some grant that contains it does not match, at every level.
    /// </summary>
    /// <param name="realPath">The real path of an opened or listed file.</param>
    /// <returns><see langword="true"/> when the real path is withheld.</returns>
    private bool DeniedOnRealPath(string realPath)
    {
        var denied = _policy.HasDenyPatterns
                     && !_realRules.Value.Any(pair => pair.Rule.Deny.PermitsRealPath(pair.RealRoot, realPath));
        return denied || (_parent?.DeniedOnRealPath(realPath) ?? false);
    }

    /// <summary>
    ///     The predicate that holds a referenced resource to the parents and the deny patterns, as
    ///     written and on the real path of the file the resolver opened.
    /// </summary>
    /// <param name="info">What the resolver opened.</param>
    /// <returns>The refusal message, or <see langword="null"/> to allow.</returns>
    private string? DenyReference(ResourceInfo info)
    {
        if (_parent is null && !_policy.HasDenyPatterns)
        {
            return null;
        }

        // A rooted reference replaces the base on purpose: that is the path the resolver opened, so it is
        // the path judged as written. It then passes the parents, the lexical decision and the real path.
        var asWritten = Path.GetFullPath(Path.Combine(_reader!.BaseDirectory, info.Location.Path));
        if (!ParentsConfirm(asWritten, info.Identity, out _, out var refusal))
        {
            return refusal.Message;
        }

        return _policy.TryResolveRead(asWritten, out _, out _) && !DeniedOnRealPath(info.Identity)
            ? null
            : ProtectedPattern(info.Reference).Message;
    }

    /// <summary>
    ///     Maps a refused decision to a refusal in AgentKit's own words; the library's message embeds
    ///     the host path as written and is never relayed.
    /// </summary>
    /// <param name="decision">The refused decision.</param>
    /// <param name="requested">The path as spelled that was refused, or a reference as written.</param>
    /// <returns>The refusal.</returns>
    private PathRefusal Refuse(PathDecision decision, string requested)
    {
        var shown = Show(requested);
        var link = decision.LinkPath is null ? shown : Show(decision.LinkPath);

        switch (decision.Fault)
        {
            case PathFault.NotFound:
                return new PathRefusal(
                    DenialReason.TargetNotFound,
                    PathRefusalKind.NotFound,
                    $"'{shown}' does not exist.");

            case PathFault.NotRegularFile:
                return new PathRefusal(
                    DenialReason.InvalidRequest,
                    PathRefusalKind.NotAFile,
                    $"'{shown}' is not a regular file.");

            case PathFault.LinkRefused:
                return Denied(
                    $"'{link}' is a link, and level 3 refuses links. Grant its target and use "
                    + "PathSecurity LinkMode.Within, or choose an unrestricted policy.");

            case PathFault.OutsideRoots when decision.LinkPath is not null:
                return Denied(
                    $"'{link}' leads outside every permitted location; level 2 follows a link only to "
                    + "a granted location. Grant the target, or choose an unrestricted policy.");

            case PathFault.OutsideRoots:
                var missing = _missingRoots.Find(root => IsUnder(requested, root));
                return Denied(
                    missing is not null
                        ? $"'{Show(missing)}' is a permitted location that does not exist, and a "
                          + "location is not granted until it exists. Create it."
                        : $"'{shown}' is outside every permitted location, directly or through a link; "
                          + "level 2 follows a link only to a granted location. Grant the location it "
                          + "leads to, or choose an unrestricted policy.");

            case PathFault.HardLinkRefused:
                return Denied(
                    $"'{shown}' has more than one hard link; levels 2 and 3 refuse such files. Set "
                    + "PathSecurity.AllowHardLinks, or choose an unrestricted policy.");

            case PathFault.NetworkRefused:
                return Denied(
                    $"'{shown}' is on a network share, a FAT file system or a file system not known to "
                    + "be local; levels 2 and 3 refuse these. Set PathSecurity.AcceptReducedGuarantees "
                    + "to accept weaker guarantees, or choose an unrestricted policy.");

            case PathFault.Denied:
                return ProtectedPattern(requested);

            default:
                return new PathRefusal(
                    DenialReason.InvalidRequest,
                    PathRefusalKind.Denied,
                    $"'{shown}' could not be read ({decision.Fault}).");
        }
    }

    /// <summary>
    ///     Builds the refusal of a file a deny pattern withholds.
    /// </summary>
    /// <param name="requested">The path that was refused.</param>
    /// <returns>The refusal.</returns>
    private PathRefusal ProtectedPattern(string requested)
    {
        return Denied(
            $"'{Show(requested)}' {PathPolicy.ProtectedPatternReason} and is withheld. "
            + PathPolicy.ProtectedPatternRemedy);
    }

    /// <summary>
    ///     Builds a refusal for a path that is not permitted.
    /// </summary>
    /// <param name="message">The explanation.</param>
    /// <returns>The refusal.</returns>
    private static PathRefusal Denied(string message)
    {
        return new PathRefusal(DenialReason.PathNotPermitted, PathRefusalKind.Denied, message);
    }

    /// <summary>
    ///     Explains a scope that could not be created, naming the location, the reason and the opt-in.
    /// </summary>
    /// <param name="exception">The exception the scope factory threw.</param>
    /// <returns>The explanation.</returns>
    private string DescribeCreationFailure(Exception exception)
    {
        var (fault, input) = exception switch
        {
            PathAccessException access => (access.Fault, access.Input),
            PathException path => (path.Fault, path.Input),
            _ => (PathFault.None, string.Empty)
        };

        var location = string.IsNullOrEmpty(input) ? "a permitted location" : "'" + Show(input) + "'";
        return fault == PathFault.NetworkRefused
            ? $"{location} is on a network share, a FAT file system or a file system not known to be "
              + "local; levels 2 and 3 refuse these. Set PathSecurity.AcceptReducedGuarantees to accept "
              + "weaker guarantees, or choose an unrestricted policy."
            : $"The permitted locations cannot be read ({fault}) at {location}. Check the granted "
              + "locations, or choose an unrestricted policy.";
    }

    /// <summary>
    ///     Names a set of granted locations relative to the working directory.
    /// </summary>
    /// <param name="roots">The absolute roots.</param>
    /// <returns>The comma-separated description.</returns>
    private string DescribeRoots(IEnumerable<string> roots)
    {
        return string.Join(", ", roots.Select(Show));
    }

    /// <summary>
    ///     Expresses a path relative to the working directory so a refusal discloses no host layout.
    /// </summary>
    /// <param name="path">The path as spelled.</param>
    /// <returns>The relative form, or the path itself when it is relative or has none.</returns>
    private string Show(string path)
    {
        return Path.IsPathRooted(path) ? _policy.DescribeLocation(path) : path;
    }

    /// <summary>
    ///     Determines whether a path lies at or under a root, as spelled.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="root">The root.</param>
    /// <returns><see langword="true"/> when the path is the root or beneath it.</returns>
    private static bool IsUnder(string path, string root)
    {
        return Path.IsPathRooted(path)
               && (string.Equals(path, root, PathIdentity.Comparison)
                   || path.StartsWith(
                       Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar,
                       PathIdentity.Comparison));
    }

    /// <summary>
    ///     Rewrites each refusal of the inner resolver into AgentKit's words.
    /// </summary>
    /// <param name="owner">The access whose mapping applies.</param>
    /// <param name="inner">The resolver that decides.</param>
    private sealed class RewritingResources(PathAccess owner, IResourceResolver inner) : IResourceResolver
    {
        /// <inheritdoc />
        public bool TryOpen(
            string reference,
            ContentLocation referrer,
            [NotNullWhen(true)] out Resource? resource,
            out PathDecision decision)
        {
            if (inner.TryOpen(reference, referrer, out resource, out decision))
            {
                return true;
            }

            // A refusal the filter worded itself (a parent's refusal, a protected name) is kept as is;
            // any other is mapped by the fault table.
            var message = decision is { Fault: PathFault.Denied, Hint: { } hint }
                ? hint
                : owner.Refuse(decision, decision.Input).Message;
            decision = decision with { Message = message };
            return false;
        }
    }

    /// <summary>
    ///     Refuses every reference because the access could not be created.
    /// </summary>
    /// <param name="failure">Why it failed.</param>
    private sealed class RefusingResources(PathRefusal failure) : IResourceResolver
    {
        /// <inheritdoc />
        public bool TryOpen(
            string reference,
            ContentLocation referrer,
            [NotNullWhen(true)] out Resource? resource,
            out PathDecision decision)
        {
            resource = null;
            decision = new PathDecision(false, PathFault.Denied, reference, failure.Message, null);
            return false;
        }
    }
}
