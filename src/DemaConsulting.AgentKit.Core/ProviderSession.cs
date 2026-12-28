using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Core;

/// <summary>
///     Everything a fresh provider session needs to resume where the previous one left off.
/// </summary>
/// <remarks>
///     <para>
///     A seed is the whole interface between the compaction engine and a provider adapter. The
///     engine never touches a provider's API; it produces one of these, and an adapter turns it
///     into whatever its provider requires. That is what keeps the engine provider-agnostic, and
///     what lets it be tested against a fake.
///     </para>
///     <para>
///     The instructions and tools are carried separately from the history because providers accept
///     them separately — as configuration rather than as messages — which is also why they are
///     accounted for as fixed overhead rather than as conversation.
///     </para>
///     <para>
///     Instances are immutable after construction and safe for concurrent use.
///     </para>
/// </remarks>
public sealed class ProviderSessionSeed
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ProviderSessionSeed"/> class.
    /// </summary>
    /// <param name="instructions">The system instructions, or <see langword="null"/> when there are none.</param>
    /// <param name="tools">
    ///     The tools the session may call. Must not be <see langword="null"/>; may be empty. Must
    ///     contain no <see langword="null"/> entry.
    /// </param>
    /// <param name="history">
    ///     The history to seed, most stable first, as produced by the compaction engine. Must not
    ///     be <see langword="null"/>; may be empty
    ///     for a session that has not started.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="tools"/> or <paramref name="history"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="tools"/> or <paramref name="history"/> contains a <see langword="null"/> entry.
    /// </exception>
    public ProviderSessionSeed(
        string? instructions,
        IReadOnlyList<AIFunction> tools,
        IReadOnlyList<TranscriptEntry> history)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(history);

        // Reject null entries here rather than leaving an adapter to discover them mid-construction,
        // where the failure would be attributed to the provider rather than to the composition.
        if (tools.Any(tool => tool is null))
        {
            throw new ArgumentException("A tool in the list is null.", nameof(tools));
        }

        if (history.Any(entry => entry is null))
        {
            throw new ArgumentException("An entry in the history is null.", nameof(history));
        }

        Instructions = instructions;

        // Copy both lists into storage this seed owns, exposed only as read-only views. A seed is
        // an immutable snapshot that an adapter may hold across a rotation: retaining the caller's
        // lists would let it observe a later mutation and start a session from something other than
        // what was validated here.
        Tools = Array.AsReadOnly<AIFunction>([.. tools]);
        History = Array.AsReadOnly<TranscriptEntry>([.. history]);
    }

    /// <summary>
    ///     Gets the system instructions, or <see langword="null"/> when there are none.
    /// </summary>
    public string? Instructions { get; }

    /// <summary>
    ///     Gets the tools the session may call.
    /// </summary>
    /// <remarks>
    ///     Identical across every rotation of one logical session: rotation replaces history, never
    ///     capability.
    /// </remarks>
    public IReadOnlyList<AIFunction> Tools { get; }

    /// <summary>
    ///     Gets the history to seed, most stable first.
    /// </summary>
    /// <remarks>
    ///     Holds consolidated tier records ahead of verbatim recent turns. Empty for the first
    ///     session of a conversation.
    /// </remarks>
    public IReadOnlyList<TranscriptEntry> History { get; }
}

/// <summary>
///     What one turn against a provider produced.
/// </summary>
/// <remarks>
///     <para>
///     The response text and the history entries are separate because they answer different
///     questions. The text is what the application shows or acts on; the entries are what the
///     engine records, and for a tool-using turn there are several of them — an assistant message
///     announcing the work, then call and result pairs.
///     </para>
///     <para>
///     <b>The answer is always the last entry, and is recorded exactly once.</b> An adapter
///     describes what happened <em>before</em> the answer; this class appends the answer itself, on
///     both paths — as the only entry when none were supplied, and after the supplied ones when
///     they were. It is done here rather than in the engine because <see cref="Entries"/> is what
///     <em>every</em> consumer records: the compaction engine's transcript, and any session that
///     keeps its own history from the turns it produced. An answer appended by one consumer would
///     be missing from the others, and the two records would describe different conversations. An
///     agent that uses tools on nearly every turn would otherwise have almost none of its own
///     output in the history that later turns are seeded from, which is precisely what the
///     compaction engine exists to preserve.
///     </para>
///     <para>
///     An adapter that has already recorded the answer as its final entry — one mapping a
///     provider's own message list straight across, say — is not made to strip it: a trailing
///     assistant entry whose text is the answer <em>is</em> the answer, and is not repeated. So
///     either adapter style yields exactly one copy.
///     </para>
///     <para>
///     Instances are immutable after construction and safe for concurrent use.
///     </para>
/// </remarks>
public sealed class ProviderTurn
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ProviderTurn"/> class.
    /// </summary>
    /// <remarks>
    ///     <see cref="Entries"/> always ends with an assistant message carrying
    ///     <paramref name="responseText"/>, whether or not <paramref name="entries"/> were supplied,
    ///     and never carries it twice. An adapter therefore supplies what led to the answer and need
    ///     not restate the answer itself.
    /// </remarks>
    /// <param name="responseText">
    ///     The provider's answer. Must not be <see langword="null"/>; may be empty.
    /// </param>
    /// <param name="entries">
    ///     What the turn produced <em>before</em> the answer, in order — typically an assistant
    ///     message announcing the work, then tool call and result pairs. <see langword="null"/> or
    ///     empty records the turn as the answer alone. Supplying the answer as the final entry is
    ///     accepted and does not record it twice. Must contain no <see langword="null"/> entry.
    /// </param>
    /// <param name="metadata">
    ///     What the call did, for audit. <see langword="null"/> records
    ///     <see cref="ProviderCallMetadata.Unreported"/>, so <see cref="Metadata"/> is never
    ///     <see langword="null"/>.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="responseText"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="entries"/> contains a <see langword="null"/> entry.</exception>
    public ProviderTurn(
        string responseText,
        IReadOnlyList<TranscriptEntry>? entries = null,
        ProviderCallMetadata? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(responseText);

        if (entries is not null && entries.Any(entry => entry is null))
        {
            throw new ArgumentException("An entry in the list is null.", nameof(entries));
        }

        ResponseText = responseText;
        Metadata = metadata ?? ProviderCallMetadata.Unreported();
        MetadataSupplied = metadata is not null;

        // Copy into storage this turn owns, exposed only as a read-only view, for the same reason
        // the seed does: the entries are what the engine records as history, and a turn is
        // documented as immutable.
        Entries = Array.AsReadOnly(Record(responseText, entries));
    }

    /// <summary>
    ///     Gets the provider's answer.
    /// </summary>
    public string ResponseText { get; }

    /// <summary>
    ///     Gets the history entries the turn produced, in order, ending with the answer. Never
    ///     empty.
    /// </summary>
    public IReadOnlyList<TranscriptEntry> Entries { get; }

    /// <summary>
    ///     Gets what the call did: provider, model, tokens, finish reason, timing and the options it
    ///     ran with. Never <see langword="null"/>.
    /// </summary>
    /// <remarks>
    ///     An adapter that reveals nothing about its calls yields
    ///     <see cref="ProviderCallMetadata.Unreported"/>, in which every optional fact is explicitly
    ///     not reported rather than absent.
    /// </remarks>
    public ProviderCallMetadata Metadata { get; }

    /// <summary>
    ///     Gets a value indicating whether the constructor was given metadata, as opposed to
    ///     defaulting it to <see cref="ProviderCallMetadata.Unreported"/>.
    /// </summary>
    /// <remarks>
    ///     Metadata compares by value, so a default and an explicitly supplied
    ///     <see cref="ProviderCallMetadata.Unreported"/> cannot be told apart by comparison. The
    ///     in-memory session needs the difference: it describes a turn whose responder supplied
    ///     nothing, and must keep what a responder did supply, even a record that is itself unreported.
    /// </remarks>
    internal bool MetadataSupplied { get; }
    /// <summary>
    ///     Builds the entries this turn records, ending with the answer exactly once.
    /// </summary>
    /// <param name="responseText">The provider's answer.</param>
    /// <param name="entries">What the turn produced before the answer, if anything.</param>
    /// <returns>A freshly allocated array this turn takes ownership of.</returns>
    private static TranscriptEntry[] Record(string responseText, IReadOnlyList<TranscriptEntry>? entries)
    {
        // Nothing before the answer: the answer is the whole record. That is the correct history
        // for a provider that called no tools.
        if (entries is null || entries.Count == 0)
        {
            return [TranscriptEntry.Assistant(responseText)];
        }

        // An adapter that mapped a provider's own message list across has already ended with the
        // answer. Appending it again would bill the conversation twice for it and show the model
        // saying the same thing twice, so a trailing assistant entry carrying exactly the answer is
        // taken to be the answer.
        var last = entries[^1];
        if (last.Kind == TranscriptEntryKind.AssistantMessage &&
            string.Equals(last.Text, responseText, StringComparison.Ordinal))
        {
            return [.. entries];
        }

        return [.. entries, TranscriptEntry.Assistant(responseText)];
    }
}

/// <summary>
///     One live conversation with a provider, from creation to disposal.
/// </summary>
/// <remarks>
///     <para>
///     <b>Deliberately minimal.</b> The interface says nothing about streaming, tool invocation,
///     retries, or provider configuration, because the compaction engine needs none of that: it
///     sends a message, records what came back, and eventually disposes the session once a fresh
///     one has replaced it. Everything an adapter has to do beyond that is the adapter's business.
///     </para>
///     <para>
///     <b>A session is disposable because rotation disposes it.</b> Disposal is the mechanism that
///     works for both provider shapes — one holding history server-side, the other resending it —
///     and it is the only way to discard server-side history that the engine can rely on.
///     </para>
///     <para>
///     An implementation answers for its own context window through <see cref="CurrentUsage"/>,
///     which is the one token figure the engine consumes.
///     </para>
///     <para>
///     Implementations need not be safe for concurrent use: one session serves one conversation,
///     and turns within a conversation are sequential by nature.
///     </para>
/// </remarks>
public interface IProviderSession : IAsyncDisposable
{
    /// <summary>
    ///     Sends one message and returns what the provider produced.
    /// </summary>
    /// <remarks>
    ///     An implementation may call tools before answering; the entries it returns should record
    ///     those calls and their results so the engine's transcript matches what the provider
    ///     actually holds. The answer itself need not be among them — <see cref="ProviderTurn"/>
    ///     records it as the final entry either way. A session that has been disposed rejects the
    ///     call rather than reconnecting.
    /// </remarks>
    /// <param name="message">The message to send. Must not be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the turn.</param>
    /// <returns>The provider's answer and the history entries the turn produced.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The session has been disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    Task<ProviderTurn> SendAsync(string message, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Sends one message with per-call options and returns what the provider produced.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     <b>An option is honored or refused, never ignored.</b> An implementation that honors
    ///     options declares them through <see cref="Capabilities"/>, and refuses a call asking for
    ///     any other with <see cref="ProviderOptionNotSupportedException"/> <em>before sending
    ///     anything</em>. The default implementation, which an adapter written before options existed
    ///     inherits, honors none: it refuses any option that is set and otherwise forwards to
    ///     <see cref="SendAsync(string, CancellationToken)"/>, so existing implementations keep
    ///     compiling and fail safe.
    ///     </para>
    ///     <para>
    ///     Everything <see cref="SendAsync(string, CancellationToken)"/> says about history, disposal
    ///     and cancellation applies unchanged.
    ///     </para>
    /// </remarks>
    /// <param name="message">The message to send. Must not be <see langword="null"/>.</param>
    /// <param name="options">The per-call options. Must not be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the turn.</param>
    /// <returns>The provider's answer, the history entries the turn produced, and its metadata.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="message"/> or <paramref name="options"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ProviderOptionNotSupportedException">
    ///     An option is set that <see cref="Capabilities"/> does not declare. Nothing was sent.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     A value is outside the range <see cref="Capabilities"/> declares. Nothing was sent.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session has been disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    Task<ProviderTurn> SendAsync(string message, ProviderCallOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(options);

        // The default honors nothing: an option is refused rather than dropped.
        Capabilities.ThrowIfUnsupported(options);

        return SendAsync(message, cancellationToken);
    }

    /// <summary>
    ///     Gets the per-call options this session honors.
    /// </summary>
    /// <remarks>
    ///     The default declares none, under the provider name <c>unknown</c>, so an implementation
    ///     written before options existed refuses every option instead of ignoring it.
    /// </remarks>
    ProviderCapabilities Capabilities => ProviderCapabilities.None("unknown");

    /// <summary>
    ///     Gets this session's account of how much of the provider's context window it occupies.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     <b>The adapter answers, however it must.</b> Rotation happens when the window is filling,
    ///     which is the one thing this library needs a token count for, and the adapter is the only
    ///     place that can answer honestly for its provider. Some report both figures directly. Some
    ///     report occupancy but not a limit, in which case the adapter is told its window once, where
    ///     the provider is configured, and answers with it thereafter. An adapter for a provider that
    ///     reveals nothing estimates, and owns that choice.
    ///     </para>
    ///     <para>
    ///     Making this part of the contract rather than an optional extra is what gives the engine a
    ///     single path. It previously fell back to its own estimate against a window configured
    ///     separately on the session, which meant two sources of truth for one fact and a rule for
    ///     deciding between them - and the engine reading a number whose provenance it had to check
    ///     before it could use it.
    ///     </para>
    ///     <para>
    ///     Read after every turn. An implementation must not contact the provider to answer: this
    ///     reports what the last exchange already revealed, so that reading it is free and cannot
    ///     fail. An adapter whose provider distinguishes the conversation from the system prompt and
    ///     tool declarations should pass that split to <see cref="ContextUsage.FromProvider"/> rather
    ///     than leave it to be inferred.
    ///     </para>
    /// </remarks>
    ContextUsage CurrentUsage { get; }
}

/// <summary>
///     Creates provider sessions from a seed, once at the start of a conversation and again at
///     every rotation.
/// </summary>
/// <remarks>
///     <para>
///     The factory is separate from the session because rotation needs to create a <em>replacement</em>
///     while holding no reference to a provider's API itself. An application supplies one factory
///     for the provider it chose; the engine calls it whenever it needs a session, and never
///     otherwise.
///     </para>
///     <para>
///     <b>The factory declares what its sessions honor, before it creates one.</b>
///     <see cref="Capabilities"/> is what lets a caller refuse an unsupported per-call option
///     <em>before any session is created</em> and so before anything is sent, which for some providers
///     is the difference between "refused" and "a model session was already opened".
///     </para>
///     <para>
///     Implementations must be safe for concurrent use, because an application may run more than
///     one session against the same factory.
///     </para>
/// </remarks>
public interface IProviderSessionFactory
{
    /// <summary>
    ///     Gets the per-call options the sessions this factory creates honor, readable without
    ///     creating a session or contacting the provider.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     <b>No session, no I/O.</b> Reading this must not create a session, send anything, block or
    ///     do I/O; it reports what the factory already knows. A fact only learned at run time (for
    ///     instance a runtime version) must be known to the factory when it is constructed, or be
    ///     left undeclared.
    ///     </para>
    ///     <para>
    ///     <b>Never wider than the sessions.</b> The declaration must not name an option, or a value
    ///     range, that the sessions it creates would refuse. A session may be narrower and still
    ///     refuses what it does not honor, but a wider factory defeats the preflight.
    ///     </para>
    ///     <para>
    ///     <b>Undeclared means none (fail closed).</b> The default declares nothing, under the
    ///     provider name <c>unknown</c>, so a factory written before options existed refuses every
    ///     option, and still serves a plain call.
    ///     </para>
    /// </remarks>
    ProviderCapabilities Capabilities => ProviderCapabilities.None("unknown");

    /// <summary>
    ///     Creates a provider session carrying the seeded instructions, tools and history.
    /// </summary>
    /// <remarks>
    ///     The returned session must already hold the seeded history, so that the first message sent
    ///     to it continues the conversation rather than starting one. Ownership of the returned
    ///     session passes to the caller, which disposes it at the next rotation.
    /// </remarks>
    /// <param name="seed">What the new session must start from. Must not be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the creation.</param>
    /// <returns>A session ready to receive its next message.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="seed"/> is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    Task<IProviderSession> CreateAsync(ProviderSessionSeed seed, CancellationToken cancellationToken = default);
}
