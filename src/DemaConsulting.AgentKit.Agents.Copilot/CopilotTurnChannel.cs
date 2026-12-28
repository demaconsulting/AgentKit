using Microsoft.Copilot;
using Microsoft.Copilot.Rpc;

namespace DemaConsulting.AgentKit.Agents.Copilot;

/// <summary>
///     One live Copilot session, reduced to the operations AgentKit needs of it: know which session
///     it is, take a turn, and release the session.
/// </summary>
/// <remarks>
///     <para>
///     <b>This seam exists because the SDK's session types cannot be stood in for.</b>
///     <c>CopilotSession</c> is sealed, its constructor is not public, and none of its methods is
///     virtual; <c>CopilotClient</c> is sealed too. There is therefore no way to exercise a turn
///     without a live Copilot runtime and credentials, which CI does not have and which this
///     repository deliberately does not require. Without a seam the whole package — the seeding, the
///     usage arithmetic, the refusals, the agent's streaming and resumption, the ownership
///     discipline — would ship untested.
///     </para>
///     <para>
///     <b>It is one small interface, on purpose.</b> Everything worth testing lives <em>above</em>
///     this line; everything below it is <see cref="CopilotSessionChannel"/>, which forwards a
///     turn, owns one release and opens each session through one confining protocol, with the
///     decisions of the last two factored out where the tests reach them. That is the smallest
///     surface that makes the rest reachable, and it is the same reasoning that made
///     <c>CopilotAgentFactory.BuildSessionConfig</c> internal.
///     </para>
///     <para>
///     Implementations are not safe for concurrent use: one channel serves one conversation, and
///     turns within a conversation are sequential by nature.
///     </para>
///     <para>
///     <b>Disposal must not throw.</b> It runs on the failure paths of a rotation, in a
///     summarizer's <c>finally</c>, after every agent run, and inside a factory's catch block, none
///     of which can act on a teardown error. An implementation that threw would replace a
///     consolidation that had already succeeded, or mask the very exception a caller was preserving.
///     </para>
/// </remarks>
internal interface ICopilotTurnChannel : IAsyncDisposable
{
    /// <summary>
    ///     Gets the runtime's identifier for the session this channel carries.
    /// </summary>
    /// <remarks>
    ///     The agent records it after the first run so a later run — on this agent instance or on a
    ///     new one given the serialized session — can resume the same runtime session.
    /// </remarks>
    string SessionId { get; }

    /// <summary>
    ///     Sends one message and waits for the session to finish answering it.
    /// </summary>
    /// <remarks>
    ///     Everything the turn produced along the way — tool calls, tool results, usage readings,
    ///     streamed text — is delivered to the session's event handler rather than returned here, so
    ///     a caller observes a turn through that handler and takes only the final answer from the
    ///     return value.
    /// </remarks>
    /// <param name="message">
    ///     The message to send: its prompt and any attachments. Must not be <see langword="null"/>.
    /// </param>
    /// <param name="cancellationToken">
    ///     Cancels the turn. This is the turn's <em>only</em> deadline; see
    ///     <see cref="CopilotSessionChannel.SendAndWaitAsync"/> for why.
    /// </param>
    /// <returns>
    ///     The final assistant message of the turn, or <see langword="null"/> when the session went
    ///     idle without producing one.
    /// </returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    Task<AssistantMessageEvent?> SendAndWaitAsync(MessageOptions message, CancellationToken cancellationToken);

    /// <summary>
    ///     Sets the session's AI-credit limit, immediately before a send that asked for one.
    /// </summary>
    /// <remarks>
    ///     The SDK's limit is a property of the session's current accounting window, not of one request,
    ///     so a per-call ceiling is applied here, on the session, just before the prompt is handed over.
    ///     A runtime that refuses the limit — below its minimum, or below what the session has already
    ///     used — fails this call, and because it is made before the send, nothing has reached the model.
    /// </remarks>
    /// <param name="maxAiCredits">The ceiling to set.</param>
    /// <param name="cancellationToken">Cancels the update.</param>
    /// <returns>A task that completes when the runtime has accepted the limit.</returns>
    Task SetLimitsAsync(double maxAiCredits, CancellationToken cancellationToken);
}

/// <summary>
///     Creates one Copilot session from a configuration and presents it as a turn channel.
/// </summary>
/// <remarks>
///     The seam's other half. A production opener creates a real <c>CopilotSession</c> on a real
///     <c>CopilotClient</c>; a test's opener returns a scripted channel and keeps the configuration
///     it was handed, which is how the seeding and the confinement are asserted without a runtime.
/// </remarks>
/// <param name="config">The session configuration to create the session from.</param>
/// <param name="cancellationToken">Cancels the creation.</param>
/// <returns>The opened channel. Ownership passes to the caller.</returns>
internal delegate Task<ICopilotTurnChannel> CopilotChannelOpener(
    CreateSessionOptions config,
    CancellationToken cancellationToken);

/// <summary>
///     Resumes one existing Copilot session by its identifier and presents it as a turn channel.
/// </summary>
/// <remarks>
///     The agent's counterpart to <see cref="CopilotChannelOpener"/>. A resumed session is confined
///     by the configuration handed here, exactly as a created one is by its own, so a test's resumer
///     keeps the configuration to assert that the confinement was re-applied.
/// </remarks>
/// <param name="sessionId">The runtime's identifier for the session to resume.</param>
/// <param name="config">The configuration to resume the session with.</param>
/// <param name="cancellationToken">Cancels the resumption.</param>
/// <returns>The resumed channel. Ownership passes to the caller.</returns>
internal delegate Task<ICopilotTurnChannel> CopilotChannelResumer(
    string sessionId,
    ResumeSessionOptions config,
    CancellationToken cancellationToken);

/// <summary>
///     The production turn channel: one <see cref="CopilotSession"/> on the client of a
///     <see cref="CopilotRuntime"/>.
/// </summary>
/// <remarks>
///     <para>
///     <b>Ownership is split, and the split is the whole point.</b> The <see cref="CopilotClient"/>
///     belongs to the <see cref="CopilotRuntime"/> the host started and disposes, and this channel
///     disposes it never. The channel and its openers hold the runtime rather than its client and
///     read the client at every step, because the SDK restarts a disposed client on demand: what
///     the host has disposed must fail here, not run again.
///     The <see cref="CopilotSession"/> handle is AgentKit's: created or resumed by one of the
///     opener factories below and released by <see cref="DisposeAsync"/> on every path.
///     </para>
///     <para>
///     <b>Release means one of two things, chosen when the channel is opened.</b> A session the
///     engine or the summarizer opened is finished with when it is released — a rotated
///     conversation, a completed consolidation — so it is released and then deleted
///     (<see cref="Open"/>). So is the session of an agent's run made without a conversation,
///     which nothing could resume. An agent's <em>conversation</em> continues on the next run,
///     possibly on another agent instance given the serialized session, so its session is released
///     and <em>kept</em> (<see cref="OpenRetained"/> and <see cref="Resume"/>): the runtime preserves
///     its state under the runtime's data directory until the host deletes it.
///     </para>
///     <para>
///     <b>Every production session is opened through one protocol.</b> <see cref="Open"/>,
///     <see cref="OpenRetained"/> and <see cref="Resume"/> all go through
///     <see cref="OpenConfinedAsync{TSession}"/>, the runtime half of the confinement
///     <c>CopilotAgentFactory</c> configures: before a session is created or resumed, every MCP
///     server the runtime discovers is disabled, so none is started; once it exists, its
///     installed plugins are cleared and any MCP server still enabled is disabled; and a session
///     in which a server stays enabled is refused — a created one released and deleted, a resumed
///     one only detached, so a conversation is never destroyed. A session opened with an empty
///     allow-list (the no-tools posture) is also refused unless the runtime's own tool listing is
///     present and empty, by the same rule. A server the SDK cannot enumerate before creation, such as a managed catalog's or a signed-in account's, may still start
///     during session creation; the seal then contains it rather than preventing it. The session's
///     MCP listing does not report the built-in GitHub server even while it runs, so that server is
///     kept from starting by name, before creation, rather than by the seal. These steps need the
///     live client and session, which the factory's configuration builders deliberately do not
///     have, so they live here.
///     </para>
///     <para>
///     Deliberately a forwarded turn, one guarded release and one opening protocol. It is the one
///     piece of this package no automated test reaches directly, so it is kept small enough to
///     read rather than made clever enough to need testing; the decisions — the release policy
///     and the opening protocol — are factored into <see cref="ReleaseAsync"/>,
///     <see cref="OpenConfinedAsync{TSession}"/> and <see cref="SealAsync"/>, which are tested with the
///     runtime's steps supplied as delegates.
///     </para>
/// </remarks>
internal sealed class CopilotSessionChannel : ICopilotTurnChannel
{
    /// <summary>
    ///     The runtime the session was created on. Held only to delete the session on release, through
    ///     the runtime's client read at that moment; never disposed here.
    /// </summary>
    private readonly CopilotRuntime _runtime;

    /// <summary>
    ///     The session handle this channel owns and releases.
    /// </summary>
    private readonly CopilotSession _session;

    /// <summary>
    ///     Whether release also asks the runtime to delete the session's persisted state.
    /// </summary>
    private readonly bool _deleteOnRelease;

    /// <summary>
    ///     Initializes a new instance of the <see cref="CopilotSessionChannel"/> class.
    /// </summary>
    /// <param name="runtime">The runtime the session runs on. Owned by the host, never disposed here.</param>
    /// <param name="session">The session handle this channel owns.</param>
    /// <param name="deleteOnRelease">Whether release also deletes the session's persisted state.</param>
    private CopilotSessionChannel(CopilotRuntime runtime, CopilotSession session, bool deleteOnRelease)
    {
        _runtime = runtime;
        _session = session;
        _deleteOnRelease = deleteOnRelease;
    }

    /// <inheritdoc/>
    public string SessionId => _session.SessionId;

    /// <summary>
    ///     Returns an opener that creates sessions on one runtime and deletes each when it is released.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     For the session engine, the summarizer and an agent's run made without a conversation,
    ///     whose sessions are finished with when released. Produced once per factory rather than per
    ///     session, so every session a rotation creates demonstrably runs on the runtime the host
    ///     started.
    ///     </para>
    ///     <para>
    ///     <b>The runtime is held, never its client.</b> The SDK restarts a disposed client on demand
    ///     — its start, create, resume and delete calls all reconnect a client that is not running —
    ///     so an opener that captured the client would bring a runtime the host had disposed back to
    ///     life. Every step instead reads <see cref="CopilotRuntime.Client"/> when it runs, which
    ///     fails with <see cref="ObjectDisposedException"/> once the runtime has been disposed.
    ///     </para>
    /// </remarks>
    /// <param name="runtime">The runtime to create sessions on. Must not be <see langword="null"/>.</param>
    /// <returns>An opener over <paramref name="runtime"/>.</returns>
    internal static CopilotChannelOpener Open(CopilotRuntime runtime) =>
        async (config, cancellationToken) =>
        {
            var session = await CreateConfinedSessionAsync(runtime, config, cancellationToken).ConfigureAwait(false);
            return new CopilotSessionChannel(runtime, session, deleteOnRelease: true);
        };

    /// <summary>
    ///     Returns an opener that creates sessions on one runtime and keeps each when it is released.
    /// </summary>
    /// <remarks>
    ///     For an agent's conversation, which continues on the next run. The session's state stays
    ///     under the runtime's data directory, resumable by <see cref="Resume"/>, until the host
    ///     deletes it. Like <see cref="Open"/>, it reads the runtime's client at each step.
    /// </remarks>
    /// <param name="runtime">The runtime to create sessions on. Must not be <see langword="null"/>.</param>
    /// <returns>An opener over <paramref name="runtime"/>.</returns>
    internal static CopilotChannelOpener OpenRetained(CopilotRuntime runtime) =>
        async (config, cancellationToken) =>
        {
            var session = await CreateConfinedSessionAsync(runtime, config, cancellationToken).ConfigureAwait(false);
            return new CopilotSessionChannel(runtime, session, deleteOnRelease: false);
        };

    /// <summary>
    ///     Returns a resumer that reopens existing sessions on one runtime and keeps each when it is
    ///     released.
    /// </summary>
    /// <remarks>
    ///     Like <see cref="Open"/>, it reads the runtime's client at each step, so a disposed runtime
    ///     is never restarted to resume a conversation.
    /// </remarks>
    /// <param name="runtime">The runtime to resume sessions on. Must not be <see langword="null"/>.</param>
    /// <returns>A resumer over <paramref name="runtime"/>.</returns>
    internal static CopilotChannelResumer Resume(CopilotRuntime runtime) =>
        async (sessionId, config, cancellationToken) =>
        {
            var session = await ResumeConfinedSessionAsync(runtime, sessionId, config, cancellationToken)
                .ConfigureAwait(false);
            return new CopilotSessionChannel(runtime, session, deleteOnRelease: false);
        };

    /// <inheritdoc/>
    /// <remarks>
    ///     <para>
    ///     <b>The cancellation token is the turn's only deadline, deliberately.</b>
    ///     <c>SendAndWaitAsync</c> applies a sixty-second timeout when told none, which a
    ///     tool-using research turn exceeds routinely — and the resulting
    ///     <c>TimeoutException</c> would read as a model or tool fault rather than as a deadline
    ///     nobody chose. <c>Timeout.InfiniteTimeSpan</c> is passed instead, which the SDK carries
    ///     into <c>CancellationTokenSource.CancelAfter</c>, where it means "never". The deadline is
    ///     then the caller's token, which <c>IProviderSession.SendAsync</c> and the agent's run
    ///     methods already take — so the application governs it, rather than this library inventing
    ///     a number or offering a knob nobody asked for.
    ///     </para>
    /// </remarks>
    public Task<AssistantMessageEvent?> SendAndWaitAsync(MessageOptions message, CancellationToken cancellationToken) =>
        _session.SendAndWaitAsync(message, Timeout.InfiniteTimeSpan, cancellationToken);

    /// <inheritdoc/>
    public Task SetLimitsAsync(double maxAiCredits, CancellationToken cancellationToken) =>
        _session.Rpc.Options.UpdateAsync(execution: CreateLimitsPatch(maxAiCredits), cancellationToken: cancellationToken);

    /// <summary>
    ///     Creates the session-options patch that sets the session's AI-credit limit.
    /// </summary>
    /// <param name="maxAiCredits">The ceiling to set.</param>
    /// <returns>The patch, which changes nothing but the limit.</returns>
    internal static SessionUpdateExecutionOptions CreateLimitsPatch(double maxAiCredits) =>
        new() { Limits = new SessionLimitsConfig { MaxAiCredits = maxAiCredits } };

    /// <inheritdoc/>
    /// <remarks>
    ///     Releases the session handle, and for a channel opened by <see cref="Open"/> then asks the
    ///     runtime to delete the session, through the runtime's client read at that moment: on a
    ///     runtime the host has disposed the read fails, and the failure is swallowed like any other
    ///     deletion failure, so a disposed runtime is never restarted to delete a session. See
    ///     <see cref="ReleaseAsync"/> for why neither step may throw.
    /// </remarks>
    public ValueTask DisposeAsync() =>
        ReleaseAsync(
            _session.DisposeAsync,
            _deleteOnRelease
                ? () => _runtime.Client.DeleteSessionAsync(_session.SessionId, CancellationToken.None)
                : null);

    /// <summary>
    ///     Disables, on a session configuration, every MCP server named, keeping every server it
    ///     already disables.
    /// </summary>
    /// <remarks>
    ///     <c>SessionMcpOptions.DisabledServers</c> takes exact names only — the SDK offers no
    ///     wildcard and no "disable all" switch — so the names come from the runtime's own discovery.
    ///     The factory's entry for the built-in GitHub server is kept, a name already present is not
    ///     added twice (compared ordinally, as the runtime keys its configuration), and a blank name,
    ///     which cannot name a server, is skipped.
    /// </remarks>
    /// <param name="config">The session configuration to update.</param>
    /// <param name="names">The names of the servers to disable.</param>
    internal static void DisableMcpServers(SessionOptionsBase config, IEnumerable<string> names)
    {
        config.Mcp.DisabledServers =
        [
            .. (config.Mcp.DisabledServers ?? [])
                .Concat(names.Where(name => !string.IsNullOrWhiteSpace(name)))
                .Distinct(StringComparer.Ordinal),
        ];
    }

    /// <summary>
    ///     Opens a session through the confinement's runtime half: disables the MCP servers the
    ///     runtime's discovery reports, opens the session, then seals it — abandoning it if the seal
    ///     fails.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     <b>Why discovery comes first.</b> A server named in <c>DisabledServers</c> when the session
    ///     is created or cold-resumed is, per the SDK, "not started or authenticated" — so naming
    ///     every discovered server here keeps those servers from running a process with the user's
    ///     environment or identity. Disabling one only afterwards would start it first.
    ///     </para>
    ///     <para>
    ///     <b>Why sealing follows anyway.</b> Servers the runtime's MCP discovery returns are named in
    ///     the session's disabled servers before the session exists, so the runtime does not start or
    ///     authenticate them. The SDK documents that discovery as covering the user, workspace, plugin
    ///     and builtin sources; the built-in GitHub server is named by the factory as well. A server
    ///     from a source it cannot enumerate before creation, such as a managed catalog or a signed-in
    ///     account, may start, and authenticate, while the session is created. The seal disables every
    ///     server the session's MCP configuration lists before any turn runs, and the session is
    ///     refused if one stays enabled: that contains such a server, it does not prevent it. The
    ///     listing is not complete — it does not report the built-in GitHub server even while that
    ///     server runs — so the seal is defense in depth, not proof that no server runs. The session's
    ///     installed plugins, too, can only be cleared once it exists. On a
    ///     <see cref="CopilotRuntime"/> the user, workspace and plugin sources hold nothing to begin
    ///     with; see the per-source statement there.
    ///     </para>
    ///     <para>
    ///     <b>An unsealed session never reaches a caller.</b> If the seal fails — a server stays
    ///     enabled, or the runtime refuses a call — the session is abandoned by the supplied policy
    ///     and the failure propagates, so the run is refused rather than continuing with an ambient MCP
    ///     server or installed plugin within the model's reach. A discovery that fails opens nothing.
    ///     </para>
    ///     <para>
    ///     Factored out with the runtime's steps as delegates for the same reason as
    ///     <see cref="ReleaseAsync"/>: the SDK's session type cannot be constructed in a test.
    ///     </para>
    /// </remarks>
    /// <typeparam name="TSession">The session handle type.</typeparam>
    /// <param name="config">The session configuration, updated with the discovered servers before it is used.</param>
    /// <param name="discover">Discovers the names of the MCP servers the runtime's discovery reports.</param>
    /// <param name="open">Creates or resumes the session from <paramref name="config"/>.</param>
    /// <param name="seal">Seals the opened session; throws if it cannot.</param>
    /// <param name="abandon">Releases a session whose seal failed. Must not throw.</param>
    /// <param name="cancellationToken">Cancels the opening.</param>
    /// <returns>The opened, sealed session. Ownership passes to the caller.</returns>
    internal static async Task<TSession> OpenConfinedAsync<TSession>(
        SessionOptionsBase config,
        Func<CancellationToken, Task<IEnumerable<string>>> discover,
        Func<CancellationToken, Task<TSession>> open,
        Func<TSession, CancellationToken, Task> seal,
        Func<TSession, ValueTask> abandon,
        CancellationToken cancellationToken)
    {
        DisableMcpServers(config, await discover(cancellationToken).ConfigureAwait(false));

        var session = await open(cancellationToken).ConfigureAwait(false);
        try
        {
            await seal(session, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await abandon(session).ConfigureAwait(false);
            throw;
        }

        return session;
    }

    /// <summary>
    ///     Seals an opened session: clears its installed plugins, disables every MCP server it still
    ///     has enabled, and refuses it if any server remains enabled.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     <b>Plugins first.</b> An installed plugin can contribute MCP servers, hooks, skills and
    ///     agents. No create-time option removes installed plugins; the session-options patch that
    ///     replaces the list with an empty one is the call <c>CopilotClientMode.Empty</c> itself makes
    ///     after every create and resume, made here so it does not depend on the client's mode.
    ///     Clearing them before listing means a server a plugin contributed is gone before the
    ///     listing.
    ///     </para>
    ///     <para>
    ///     <b>Disable, then verify.</b> The listing is the session's effective MCP configuration,
    ///     reporting each server's enablement "after session configuration and policy filtering" and
    ///     its provenance as an <c>McpServerSource</c> — user, workspace, plugin, builtin, managed or
    ///     account — including the managed and account sources discovery is not documented to cover.
    ///     Each server still enabled is disabled for this session only (never in the user's
    ///     persistent configuration), and the configuration is listed again: a server the runtime
    ///     keeps enabled refuses the session, naming it, because a confined agent receives no MCP
    ///     server.
    ///     </para>
    /// </remarks>
    /// <param name="clearInstalledPlugins">Replaces the session's installed plugins with none.</param>
    /// <param name="listConfigured">Lists the session's effective MCP configuration.</param>
    /// <param name="disable">Disables one named MCP server for the session.</param>
    /// <param name="cancellationToken">Cancels the seal.</param>
    /// <param name="listTools">
    ///     Lists the names of the tools the session exposes, or returns <see langword="null"/> when the
    ///     runtime has not initialized them; supplied only for a session created with an empty allow-list
    ///     (the no-tools posture), whose seal then also proves that no tool is exposed. <see langword="null"/>
    ///     for a session that was given tools.
    /// </param>
    /// <returns>A task that completes when the session is sealed.</returns>
    /// <exception cref="InvalidOperationException">
    ///     An MCP server remained enabled after it was disabled; or, for a no-tools session, the runtime
    ///     lists a tool, or reports none could be listed.
    /// </exception>
    internal static async Task SealAsync(
        Func<CancellationToken, Task> clearInstalledPlugins,
        Func<CancellationToken, Task<IList<McpConfiguredServer>>> listConfigured,
        Func<string, CancellationToken, Task> disable,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task<IReadOnlyList<string>?>>? listTools = null)
    {
        await clearInstalledPlugins(cancellationToken).ConfigureAwait(false);

        foreach (var name in EnabledServerNames(await listConfigured(cancellationToken).ConfigureAwait(false)))
        {
            await disable(name, cancellationToken).ConfigureAwait(false);
        }

        var stillEnabled = EnabledServerNames(await listConfigured(cancellationToken).ConfigureAwait(false));
        if (stillEnabled.Count > 0)
        {
            throw new InvalidOperationException(
                "The Copilot runtime kept the MCP server(s) "
                + string.Join(", ", stillEnabled.Select(name => $"'{name}'"))
                + " enabled for this session after AgentKit disabled them, so the session was refused: a "
                + "confined agent receives no MCP server. Check for MCP servers provided by a managed catalog or "
                + "by the signed-in account or its organization, and for an owned MCP installation, which a "
                + "session cannot disable by name.");
        }

        if (listTools is not null)
        {
            await VerifyNoToolsAsync(listTools, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Refuses a no-tools session that exposes any tool, or whose tools cannot be listed.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     <b>Turns "an empty allow-list means no tools" from an assumption into a checked fact.</b> The
    ///     SDK documents the allow-list as "only these tools will be available when specified" and says
    ///     nothing about an empty one, so AgentKit does not rely on the runtime reading <c>[]</c> as
    ///     "none". The runtime's own listing of the session's current tools is read instead, after every
    ///     MCP server has been disabled, and the session is refused if it names anything at all — built-in,
    ///     MCP, plugin or custom.
    ///     </para>
    ///     <para>
    ///     <b>An unlisted session is refused too.</b> The listing is documented to be absent while the
    ///     runtime has not initialized the session's tools, and an absent listing proves nothing; a
    ///     no-tools posture that cannot be verified is not offered.
    ///     </para>
    ///     <para>
    ///     The messages name tool identifiers the runtime reported, never anything from a model or from
    ///     user input.
    ///     </para>
    /// </remarks>
    /// <param name="listTools">Lists the session's tool names, or <see langword="null"/> when not initialized.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>A task that completes when the session is proven to expose no tool.</returns>
    /// <exception cref="InvalidOperationException">The session lists a tool, or no listing was available.</exception>
    private static async Task VerifyNoToolsAsync(
        Func<CancellationToken, Task<IReadOnlyList<string>?>> listTools,
        CancellationToken cancellationToken)
    {
        var listed = await listTools(cancellationToken).ConfigureAwait(false);
        if (listed is null)
        {
            throw new InvalidOperationException(
                "The Copilot runtime reported no tool listing for a session created with no tools, so the "
                + "session was refused: AgentKit offers the no-tools posture only when it can verify that the "
                + "session exposes no tool.");
        }

        if (listed.Count > 0)
        {
            throw new InvalidOperationException(
                "The Copilot runtime exposes the tool(s) "
                + string.Join(", ", listed.Select(name => $"'{name}'"))
                + " on a session created with no tools, so the session was refused: a no-tools call must be "
                + "unable to act. Check for tools provided by the runtime itself, a managed catalog or the "
                + "signed-in account or its organization.");
        }
    }

    /// <summary>
    ///     Creates the session-options patch that replaces a session's installed plugins with none.
    /// </summary>
    /// <remarks>
    ///     The list must be empty rather than <see langword="null"/>: an unset list is omitted from
    ///     the patch, which the runtime reads as "no change".
    /// </remarks>
    /// <returns>The patch.</returns>
    internal static SessionUpdatePluginOptions CreateNoInstalledPluginsPatch() => new() { Installed = [] };

    /// <summary>
    ///     Creates a session on a runtime through the confinement's runtime half, deleting it if it
    ///     cannot be sealed.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The one path every production opener shares, and the path the opt-in live suite uses to
    ///     inspect a session opened exactly as production opens one. A session nothing has recorded
    ///     yet is released and deleted when its seal fails.
    ///     </para>
    ///     <para>
    ///     Each step — discovery, creation, the abandoning deletion — reads the runtime's client when
    ///     it runs rather than once up front, so a runtime disposed before or between the steps fails
    ///     the step with <see cref="ObjectDisposedException"/> instead of being restarted by the SDK.
    ///     </para>
    ///     <para>
    ///     The runtime's session-level sign-in is applied first: on a runtime started with the host's
    ///     token provider, the session asks that provider for its tokens (see
    ///     <see cref="CopilotRuntime.ApplySessionSignIn"/>).
    ///     </para>
    /// </remarks>
    /// <param name="runtime">The runtime to create the session on.</param>
    /// <param name="config">The session configuration; updated with the runtime's session sign-in and the discovered MCP servers.</param>
    /// <param name="cancellationToken">Cancels the creation.</param>
    /// <returns>The created, sealed session. Ownership passes to the caller.</returns>
    /// <exception cref="ObjectDisposedException">The runtime has been disposed.</exception>
    internal static Task<CopilotSession> CreateConfinedSessionAsync(
        CopilotRuntime runtime,
        CreateSessionOptions config,
        CancellationToken cancellationToken)
    {
        runtime.ApplySessionSignIn(config);
        return OpenConfinedAsync(
            config,
            token => DiscoverMcpServerNamesAsync(runtime, config.WorkingDirectory, token),
            token => runtime.Client.CreateSessionAsync(config, token),
            (session, token) => SealSessionAsync(session, token, IsNoTools(config)),
            session => ReleaseAsync(
                session.DisposeAsync,
                () => runtime.Client.DeleteSessionAsync(session.SessionId, CancellationToken.None)),
            cancellationToken);
    }

    /// <summary>
    ///     Resumes a session on a runtime through the confinement's runtime half, detaching it — never
    ///     deleting it — if it cannot be sealed.
    /// </summary>
    /// <remarks>
    ///     A resumed session is the user's conversation: refusing to continue it must not destroy
    ///     it, so a failed seal only releases the handle. Like
    ///     <see cref="CreateConfinedSessionAsync"/>, each step reads the runtime's client when it runs,
    ///     and the runtime's session-level sign-in is applied first.
    /// </remarks>
    /// <param name="runtime">The runtime to resume the session on.</param>
    /// <param name="sessionId">The runtime's identifier for the session.</param>
    /// <param name="config">The resume configuration; updated with the runtime's session sign-in and the discovered MCP servers.</param>
    /// <param name="cancellationToken">Cancels the resumption.</param>
    /// <returns>The resumed, sealed session. Ownership passes to the caller.</returns>
    /// <exception cref="ObjectDisposedException">The runtime has been disposed.</exception>
    internal static Task<CopilotSession> ResumeConfinedSessionAsync(
        CopilotRuntime runtime,
        string sessionId,
        ResumeSessionOptions config,
        CancellationToken cancellationToken)
    {
        runtime.ApplySessionSignIn(config);
        return OpenConfinedAsync(
            config,
            token => DiscoverMcpServerNamesAsync(runtime, config.WorkingDirectory, token),
            token => runtime.Client.ResumeSessionAsync(sessionId, config, token),
            (session, token) => SealSessionAsync(session, token, IsNoTools(config)),
            session => ReleaseAsync(session.DisposeAsync, delete: null),
            cancellationToken);
    }

    /// <summary>
    ///     Discovers the names of the MCP servers the runtime's discovery reports for a session — the
    ///     user, workspace, plugin and builtin sources, per the SDK.
    /// </summary>
    /// <remarks>
    ///     The client's RPC surface exists only once the client has started, so the client is
    ///     started first. Starting is idempotent on a started client — a <see cref="CopilotRuntime"/>
    ///     hands over a started one — and it reconnects a client whose connection was lost; it goes
    ///     through <see cref="CopilotRuntime.StartClientAsync(Func{CancellationToken, Task}, CopilotRuntimeLaunch?, CopilotSignInPlan?, CancellationToken)"/>
    ///     with the runtime's sign-in plan, so a runtime that cannot start still reports why, and
    ///     neither the report nor its cause, a redacted copy of the runtime's failure, carries a token
    ///     the runtime knows. The client is read from the runtime first, so a disposed runtime fails
    ///     here with <see cref="ObjectDisposedException"/> rather than being started again.
    /// </remarks>
    /// <param name="runtime">The runtime to discover on.</param>
    /// <param name="workingDirectory">The session's working directory, whose workspace configuration is included.</param>
    /// <param name="cancellationToken">Cancels the discovery.</param>
    /// <returns>The discovered server names.</returns>
    /// <exception cref="ObjectDisposedException">The runtime has been disposed.</exception>
    private static async Task<IEnumerable<string>> DiscoverMcpServerNamesAsync(
        CopilotRuntime runtime,
        string? workingDirectory,
        CancellationToken cancellationToken)
    {
        var client = runtime.Client;
        await CopilotRuntime.StartClientAsync(client.StartAsync, launch: null, runtime.SignIn, cancellationToken).ConfigureAwait(false);

        var discovered = await client.Rpc.Mcp
            .DiscoverAsync(workingDirectory, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return [.. discovered.Servers.Select(server => server.Name)];
    }

    /// <summary>
    ///     Seals a live session through its RPC surface; see <see cref="SealAsync"/> for the policy.
    /// </summary>
    /// <remarks>
    ///     Internal so the opt-in live suite can drive this exact seal over a session opened without
    ///     discovery (L12c).
    /// </remarks>
    /// <param name="session">The session to seal.</param>
    /// <param name="cancellationToken">Cancels the seal.</param>
    /// <param name="expectNoTools">
    ///     <see langword="true"/> for a session created with an empty allow-list, whose seal also proves
    ///     it exposes no tool.
    /// </param>
    /// <returns>A task that completes when the session is sealed.</returns>
    internal static Task SealSessionAsync(CopilotSession session, CancellationToken cancellationToken, bool expectNoTools = false) =>
        SealAsync(
            token => session.Rpc.Options.UpdateAsync(plugins: CreateNoInstalledPluginsPatch(), cancellationToken: token),
            async token => (await session.Rpc.Mcp.ListConfiguredAsync(token).ConfigureAwait(false)).Servers,
            (name, token) => session.Rpc.Mcp.DisableAsync(name, cancellationToken: token),
            cancellationToken,
            expectNoTools ? async token => ToolNames(await session.Rpc.Tools.GetCurrentMetadataAsync(token).ConfigureAwait(false)) : null);

    /// <summary>
    ///     Names the tools a metadata snapshot lists.
    /// </summary>
    /// <param name="metadata">The runtime's current tool metadata.</param>
    /// <returns>The names, or <see langword="null"/> when the runtime has not initialized the session's tools.</returns>
    internal static IReadOnlyList<string>? ToolNames(ToolsGetCurrentMetadataResult metadata) =>
        metadata.Tools is { } tools ? [.. tools.Select(tool => tool.Name)] : null;

    /// <summary>
    ///     Determines whether a configuration was created with an empty allow-list: the no-tools posture.
    /// </summary>
    /// <param name="config">The session configuration.</param>
    /// <returns><see langword="true"/> when the configured allow-list is present and empty.</returns>
    internal static bool IsNoTools(SessionOptionsBase config) => config.Tools.AvailableTools is { Count: 0 };

    /// <summary>
    ///     Names the servers a listing reports enabled.
    /// </summary>
    /// <param name="servers">The session's effective MCP configuration.</param>
    /// <returns>The names of the enabled servers, in listing order.</returns>
    private static List<string> EnabledServerNames(IEnumerable<McpConfiguredServer> servers) =>
        [.. servers.Where(server => server.Enabled).Select(server => server.Name)];

    /// <summary>
    ///     Releases a session handle and, when asked, deletes the session's persisted state — never
    ///     throwing.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Releasing a handle is documented to <em>preserve</em> a session's state on disk so it can
    ///     be resumed later. That is exactly right for an agent's conversation and exactly wrong for a
    ///     rotated or consolidation session, which would otherwise leave one preserved session behind
    ///     per rotation — so the deletion is a separate, optional step rather than part of release.
    ///     </para>
    ///     <para>
    ///     <b>Neither step may throw.</b> Release runs on the failure paths of a rotation, after every
    ///     agent run, and on the caller's own release, and none is a place a failure can be acted on.
    ///     Releasing a handle is not local teardown — it detaches over the runtime's transport, so a
    ///     connection going away underneath it throws, and at shutdown that is the ordinary case
    ///     rather than an exotic one. Left unguarded it would replace a consolidation that had
    ///     already succeeded with a detach failure, or mask the very exception a caller's catch block
    ///     was preserving. The deletion is best-effort for the same reason: the handle is already
    ///     released by then, so the worst outcome is recoverable disk state.
    ///     </para>
    ///     <para>
    ///     Factored out of <see cref="DisposeAsync"/> so the policy can be tested without a live
    ///     session: the SDK's session type cannot be constructed in a test.
    ///     </para>
    /// </remarks>
    /// <param name="detach">Releases the session handle.</param>
    /// <param name="delete">Deletes the session's persisted state, or <see langword="null"/> to keep it.</param>
    /// <returns>A task that completes when both steps have been attempted.</returns>
    internal static async ValueTask ReleaseAsync(Func<ValueTask> detach, Func<Task>? delete)
    {
        try
        {
            await detach().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Intentionally swallowed: see the remarks. Detaching reaches the runtime over its
            // transport, so this throws when the connection is already gone - which is exactly
            // when release is most likely to be running.
        }

        if (delete is null)
        {
            return;
        }

        try
        {
            await delete().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Intentionally swallowed: see the remarks. The handle is already released, and a
            // release that threw here would fail a rotation that has otherwise succeeded, or a
            // caller's release that has otherwise done its job.
        }
    }
}
