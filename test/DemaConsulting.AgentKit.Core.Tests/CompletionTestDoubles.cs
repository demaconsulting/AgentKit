namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     A provider session that records everything it is sent and answers from a script, standing in
///     for an adapter in tests of the call contract and the completion API.
/// </summary>
/// <remarks>
///     The record is the point: a test asserts what reached the provider - the messages, the
///     options, how many sends - rather than what the session returned. The session honors its
///     declared capabilities the way a conforming adapter does, unless told not to, so a test can
///     also prove the completion API refuses an option on its own.
/// </remarks>
internal sealed class RecordingProviderSession : IProviderSession
{
    /// <summary>
    ///     The answer for each send, given the zero-based send index and the message.
    /// </summary>
    private readonly Func<int, string, ProviderTurn> _responder;

    /// <summary>
    ///     Whether the session refuses an option its capabilities do not declare.
    /// </summary>
    private readonly bool _checksOptions;

    /// <summary>
    ///     Initializes a new instance of the <see cref="RecordingProviderSession"/> class.
    /// </summary>
    /// <param name="seed">What the session was seeded with.</param>
    /// <param name="capabilities">The options the session declares.</param>
    /// <param name="responder">The answer for each send.</param>
    /// <param name="checksOptions">Whether the session itself refuses an undeclared option.</param>
    public RecordingProviderSession(
        ProviderSessionSeed seed,
        ProviderCapabilities capabilities,
        Func<int, string, ProviderTurn> responder,
        bool checksOptions)
    {
        Seed = seed;
        Capabilities = capabilities;
        _responder = responder;
        _checksOptions = checksOptions;
    }

    /// <summary>
    ///     Gets what the session was seeded with.
    /// </summary>
    public ProviderSessionSeed Seed { get; }

    /// <summary>
    ///     Gets every message sent, oldest first.
    /// </summary>
    public List<string> Messages { get; } = [];

    /// <summary>
    ///     Gets the options of every send, oldest first.
    /// </summary>
    public List<ProviderCallOptions> Options { get; } = [];

    /// <summary>
    ///     Gets a value indicating whether the session was disposed.
    /// </summary>
    public bool IsDisposed { get; private set; }

    /// <inheritdoc/>
    public ProviderCapabilities Capabilities { get; }

    /// <inheritdoc/>
    public ContextUsage CurrentUsage => ContextUsage.FromProvider(1, 1_000_000, 1);

    /// <inheritdoc/>
    public Task<ProviderTurn> SendAsync(string message, CancellationToken cancellationToken = default) =>
        SendAsync(message, ProviderCallOptions.Default, cancellationToken);

    /// <inheritdoc/>
    public Task<ProviderTurn> SendAsync(
        string message,
        ProviderCallOptions options,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_checksOptions)
        {
            Capabilities.ThrowIfUnsupported(options);
        }

        var index = Messages.Count;
        Messages.Add(message);
        Options.Add(options);
        return Task.FromResult(_responder(index, message));
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        IsDisposed = true;
        return default;
    }
}

/// <summary>
///     A factory of <see cref="RecordingProviderSession"/> instances that remembers each one.
/// </summary>
internal sealed class RecordingProviderSessionFactory : IProviderSessionFactory
{
    /// <summary>
    ///     The capabilities every created session declares.
    /// </summary>
    private readonly ProviderCapabilities _capabilities;

    /// <summary>
    ///     The answer for each send.
    /// </summary>
    private readonly Func<int, string, ProviderTurn> _responder;

    /// <summary>
    ///     Whether the created sessions refuse undeclared options themselves.
    /// </summary>
    private readonly bool _sessionsCheckOptions;

    /// <summary>
    ///     Initializes a new instance of the <see cref="RecordingProviderSessionFactory"/> class.
    /// </summary>
    /// <param name="capabilities">The options every session declares.</param>
    /// <param name="responder">The answer for each send, by zero-based index and message.</param>
    /// <param name="sessionsCheckOptions">Whether sessions refuse an undeclared option themselves.</param>
    /// <param name="factoryCapabilities">
    ///     What the factory itself declares before any session exists, or <see langword="null"/> for
    ///     the same as the sessions. A wider value than <paramref name="capabilities"/> models a factory
    ///     whose sessions are narrower than it declared.
    /// </param>
    public RecordingProviderSessionFactory(
        ProviderCapabilities capabilities,
        Func<int, string, ProviderTurn> responder,
        bool sessionsCheckOptions = true,
        ProviderCapabilities? factoryCapabilities = null)
    {
        _capabilities = capabilities;
        _responder = responder;
        _sessionsCheckOptions = sessionsCheckOptions;
        Capabilities = factoryCapabilities ?? capabilities;
    }

    /// <summary>
    ///     Gets every session created, oldest first.
    /// </summary>
    public List<RecordingProviderSession> Sessions { get; } = [];

    /// <inheritdoc/>
    public ProviderCapabilities Capabilities { get; }

    /// <inheritdoc/>
    public Task<IProviderSession> CreateAsync(
        ProviderSessionSeed seed,
        CancellationToken cancellationToken = default)
    {
        var session = new RecordingProviderSession(seed, _capabilities, _responder, _sessionsCheckOptions);
        Sessions.Add(session);
        return Task.FromResult<IProviderSession>(session);
    }
}

/// <summary>
///     A provider session factory written the way one was before factory capabilities existed: it
///     implements only <c>CreateAsync</c>, so it inherits the default <c>Capabilities</c> (none).
/// </summary>
internal sealed class LegacyProviderSessionFactory : IProviderSessionFactory
{
    /// <summary>
    ///     Gets the number of sessions created.
    /// </summary>
    public int CreateCount { get; private set; }

    /// <summary>
    ///     Gets the sessions created, oldest first.
    /// </summary>
    public List<LegacyProviderSession> Sessions { get; } = [];

    /// <inheritdoc/>
    public Task<IProviderSession> CreateAsync(
        ProviderSessionSeed seed,
        CancellationToken cancellationToken = default)
    {
        CreateCount++;
        var session = new LegacyProviderSession();
        Sessions.Add(session);
        return Task.FromResult<IProviderSession>(session);
    }
}

/// <summary>
///     A provider session written the way an adapter was before per-call options existed: it
///     implements only the original members, so it inherits the default interface members.
/// </summary>
internal sealed class LegacyProviderSession : IProviderSession
{
    /// <summary>
    ///     Gets the number of messages sent.
    /// </summary>
    public int SendCount { get; private set; }

    /// <inheritdoc/>
    public ContextUsage CurrentUsage => ContextUsage.FromProvider(1, 1_000, 1);

    /// <inheritdoc/>
    public Task<ProviderTurn> SendAsync(string message, CancellationToken cancellationToken = default)
    {
        SendCount++;
        return Task.FromResult(new ProviderTurn("legacy answer"));
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => default;
}
