// Copyright (c) DEMA Consulting
// SPDX-License-Identifier: MIT

using System.Globalization;
using DemaConsulting.AgentKit.Core;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Agents.ChatClient;

/// <summary>
///     Creates <see cref="ChatClientProviderSession"/> instances, once at the start of a
///     conversation and again at every rotation.
/// </summary>
/// <remarks>
///     <para>
///     Holds the client and the window, so the application states both once - where it configures
///     its provider - and a rotating session asks for neither again. The client is shared by every
///     session this factory creates and is never disposed by them: it outlives the conversation.
///     </para>
///     <para>
///     <b>Where the window comes from - and when there is none.</b> Read it from the provider
///     wherever the provider will say. Ollama publishes the loaded model's context length, and an
///     application that sets the context size itself already knows the number it chose. For a hosted
///     model the window is a published property of the model the application selected. Passing it
///     here is what lets the session engine ask one question - how full, out of how much - and
///     believe the answer. A factory built with <em>no</em> window creates sessions that perform no
///     compaction, which is what a single, tool-free call (<see cref="ProviderCompletionExtensions"/>)
///     wants.
///     </para>
///     <para>
///     <b>Options and usage are the host's declaration.</b> An <see cref="IChatClient"/> cannot say
///     which per-call options it honors, so the host does, through <c>supportedOptions</c>: an option
///     outside it is refused before a request is made. The default declares the options the common
///     chat clients map (output-token ceiling, temperature, seed, JSON and JSON-schema responses);
///     a host whose client ignores one of them removes it. The factory declares them through
///     <see cref="Capabilities"/>, which is readable without a session, so a call asking for
///     anything else is refused before any session is created. <b>Usage is required by default
///     for a finite window</b> (<c>requireUsage</c> defaults from <c>windowTokens</c>): without it a
///     session cannot tell when it is filling and would never compact, and no estimate is made.
///     A session with no window needs no usage, and <c>requireUsage: false</c> is the explicit
///     opt-out for a windowed session that need not compact.
///     </para>
///     <para>
///     Safe for concurrent use: creating a session touches nothing this factory owns beyond reading
///     the client reference and the window, and each session gets a pipeline of its own.
///     </para>
/// </remarks>
public sealed class ChatClientProviderSessionFactory : IProviderSessionFactory
{
    /// <summary>
    ///     The client the application talks to its provider with — wrapped in the selection's
    ///     settings decorator when one was supplied — which every pipeline this factory builds is
    ///     wrapped around and which none of them disposes.
    /// </summary>
    /// <remarks>
    ///     The settings decorator is never disposed either: disposing it would dispose the
    ///     application's client, which outlives the conversation, and it holds nothing of its own.
    /// </remarks>
    private readonly IChatClient _client;

    /// <summary>
    ///     The options the sessions' client is declared to honor.
    /// </summary>
    private readonly ProviderCapabilities _capabilities;

    /// <summary>
    ///     Whether a turn that reports no usage is refused.
    /// </summary>
    private readonly bool _requireUsage;

    /// <summary>
    ///     The provider name reported on every call.
    /// </summary>
    private readonly string _providerName;

    /// <summary>
    ///     The model the selection asks for, if a selection was supplied.
    /// </summary>
    private readonly string? _requestedModelId;

    /// <summary>
    ///     The client's own default model identifier, if it publishes one.
    /// </summary>
    private readonly string? _defaultModelId;

    /// <summary>
    ///     The selection's output-token ceiling, if a selection was supplied and carries one.
    /// </summary>
    private readonly int? _selectionMaxOutputTokens;

    /// <summary>
    ///     The clock timing each call.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     The provider name an Ollama client reports through <see cref="ChatClientMetadata"/>.
    /// </summary>
    private const string OllamaProviderName = "ollama";

    /// <summary>
    ///     The seed range the Ollama request carries: a 32-bit integer.
    /// </summary>
    private static readonly ProviderOptionLimits OllamaLimits = new()
    {
        MinSeed = int.MinValue,
        MaxSeed = int.MaxValue,
    };

    /// <summary>
    ///     The options a chat client is assumed to honor unless the host says otherwise.
    /// </summary>
    private static readonly ProviderCallOption[] DefaultSupportedOptions =
    [
        ProviderCallOption.MaxOutputTokens,
        ProviderCallOption.Temperature,
        ProviderCallOption.Seed,
        ProviderCallOption.JsonResponse,
        ProviderCallOption.JsonSchemaResponse,
    ];

    /// <summary>
    ///     Initializes a new instance of the <see cref="ChatClientProviderSessionFactory"/> class.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     <b>Hand it the client that talks to the provider, not a pipeline.</b> This factory builds
    ///     the pipeline itself, one per session it creates: a recorder directly around the supplied
    ///     client, an <see cref="ImagePromotingChatClient"/> above that, and the function-invoking
    ///     layer above that again. All three placements matter.
    ///     </para>
    ///     <para>
    ///     The recorder must sit underneath, because a turn that calls tools makes several requests
    ///     and the response finally returned carries usage summed across all of them - which read as
    ///     occupancy would have a tool-using agent believe its window was full on its first turn.
    ///     Underneath, each request is seen separately and the last one is the conversation.
    ///     </para>
    ///     <para>
    ///     The image promoter must sit between the two: beneath the function-invocation loop, so
    ///     there is a tool result for it to promote, and above the recorder, so the occupancy read
    ///     includes any message it promoted.
    ///     </para>
    ///     <para>
    ///     The function-invoking layer must sit above, because a session seeds its tools into every
    ///     request and a bare client will happily emit tool calls that nothing answers. Owning all
    ///     three placements here is what stops a correct-looking composition being silently wrong.
    ///     </para>
    /// </remarks>
    /// <param name="client">
    ///     The client that talks to the provider. Must not be <see langword="null"/>. Decorators of
    ///     your own are fine; do not add function invocation, which this factory installs.
    /// </param>
    /// <param name="windowTokens">
    ///     The provider's context window in tokens, or <see langword="null"/> (the default) for
    ///     sessions that perform no compaction. Must be positive when given.
    /// </param>
    /// <param name="selection">
    ///     The validated model selection to apply to every request each session sends, or
    ///     <see langword="null"/> to send requests as the client is configured. When supplied, a
    ///     <see cref="ModelSettingsChatClient"/> is placed directly over the supplied client, beneath
    ///     the recorder. The window a session accounts against is <paramref name="windowTokens"/>; a
    ///     selection that also carries a context window must state the same figure, and
    ///     <paramref name="client"/> must apply it, so the window accounted against is the window the
    ///     provider runs at.
    /// </param>
    /// <param name="supportedOptions">
    ///     The per-call options the client honors, or <see langword="null"/> for the default set
    ///     (<see cref="ProviderCallOption.MaxOutputTokens"/>, <see cref="ProviderCallOption.Temperature"/>,
    ///     <see cref="ProviderCallOption.Seed"/>, <see cref="ProviderCallOption.JsonResponse"/> and
    ///     <see cref="ProviderCallOption.JsonSchemaResponse"/>). An option outside the set is refused
    ///     before a request is made. Pass the options your client really honors: the adapter forwards
    ///     them but cannot verify an arbitrary client applied them.
    /// </param>
    /// <param name="requireUsage">
    ///     Whether to refuse a turn whose provider reported no token usage. <see langword="null"/>
    ///     (the default) means <b>yes whenever <paramref name="windowTokens"/> is set</b> and no when it
    ///     is not: a session with a finite window can compact only by reading its occupancy from the
    ///     provider's usage, so a missing report fails with a message naming this setting and
    ///     <c>windowTokens</c> rather than leaving a session that silently never compacts. No
    ///     estimate is ever made. <see langword="false"/> opts out: usage is then recorded as not
    ///     reported, the occupancy is zero and <b>the session never rotates</b>, because compaction
    ///     cannot happen without usage. <see langword="true"/> refuses even with no window.
    /// </param>
    /// <param name="timeProvider">
    ///     The clock that times each call, or <see langword="null"/> for the system clock.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="windowTokens"/> is not positive.</exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="selection"/> carries a context tier or an effort with no provider-neutral
    ///     equivalent, which an <see cref="IChatClient"/> cannot apply; or a context window that differs
    ///     from <paramref name="windowTokens"/> or that <paramref name="client"/> does not apply.
    /// </exception>
    public ChatClientProviderSessionFactory(
        IChatClient client,
        int? windowTokens = null,
        ModelSelection? selection = null,
        IReadOnlyCollection<ProviderCallOption>? supportedOptions = null,
        bool? requireUsage = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(client);

        if (windowTokens is { } configured)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(configured);
        }

        // A session accounting against one figure while the provider runs at another would rotate
        // too early or too late, and nothing in the exchange would say so. With no window there is
        // no accounting, so a selection's window is the provider's business alone.
        if (windowTokens is { } stated
            && selection?.Settings.ContextWindowTokens is { } window
            && window != stated)
        {
            throw new ArgumentException(
                $"The selection's ContextWindowTokens ({window.ToString("N0", CultureInfo.InvariantCulture)}) differs "
                + $"from windowTokens ({stated.ToString("N0", CultureInfo.InvariantCulture)}); a session must "
                + "account against the window the provider runs at.",
                nameof(selection));
        }

        // Resolved once, from the client as the host gave it, so every session reports the same
        // provider and every call records the model the selection asked for.
        var metadata = client.GetService<ChatClientMetadata>();

        // Wrapped once here rather than per session: the decorator holds no per-conversation state,
        // and building it now refuses a selection the client cannot apply where the host composed it.
        _client = selection is null ? client : new ModelSettingsChatClient(client, selection);
        WindowTokens = windowTokens;
        _providerName = string.IsNullOrWhiteSpace(metadata?.ProviderName) ? "unknown" : metadata.ProviderName;
        _defaultModelId = metadata?.DefaultModelId;
        _requestedModelId = selection?.Model.Id;
        _selectionMaxOutputTokens = selection?.Settings.MaxOutputTokens;
        _capabilities = new ProviderCapabilities(
            _providerName,
            supportedOptions ?? DefaultSupportedOptions,
            IsOllama(_providerName) ? OllamaLimits : null);
        _requireUsage = requireUsage ?? windowTokens is not null;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    ///     Determines whether a client reports itself as Ollama.
    /// </summary>
    /// <param name="providerName">The provider name from the client's metadata.</param>
    /// <returns><see langword="true"/> for an Ollama client.</returns>
    private static bool IsOllama(string providerName) =>
        string.Equals(providerName, OllamaProviderName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    ///     Gets the provider's context window in tokens as supplied at construction, or
    ///     <see langword="null"/> when the sessions perform no compaction.
    /// </summary>
    public int? WindowTokens { get; }

    /// <inheritdoc/>
    /// <remarks>
    ///     <para>
    ///     What the host declared through <c>supportedOptions</c> (the default set when none), read
    ///     without creating a session or contacting the provider, so a call asking for anything else
    ///     is refused before a session exists. Every session this factory creates declares exactly
    ///     the same.
    ///     </para>
    ///     <para>
    ///     <b>The Ollama seed range is part of the declaration.</b> An Ollama request carries its seed
    ///     as a 32-bit integer, so a client that reports the provider name <c>ollama</c> (OllamaSharp
    ///     does) declares the seed range <c>int.MinValue</c> to <c>int.MaxValue</c>, and a seed outside it
    ///     is refused with <see cref="ArgumentOutOfRangeException"/> before anything is sent, never
    ///     narrowed. This holds on every path to the factory (a call through
    ///     <see cref="ProviderCompletionExtensions"/>, or a session used directly), with or without
    ///     the optional Ollama decorator. A host whose other provider narrows seeds removes
    ///     <see cref="ProviderCallOption.Seed"/> from <c>supportedOptions</c>.
    ///     </para>
    /// </remarks>
    public ProviderCapabilities Capabilities => _capabilities;

    /// <inheritdoc/>
    /// <remarks>
    ///     <para>
    ///     The pipeline is built here rather than once at construction, because the recorder holds
    ///     the occupancy of one conversation. Shared between sessions it would hand a replacement
    ///     the figure its predecessor left behind - so a session that had sent nothing would report
    ///     a full window and rotate again immediately - and two sessions run at once would overwrite
    ///     each other's reading, which the concurrency this contract promises does not allow.
    ///     </para>
    ///     <para>
    ///     <see cref="ImagePromotingChatClient"/> is installed unconditionally, for the same reason
    ///     <see cref="ChatClientAgentFactory"/> installs it: a provider whose tool-result channel
    ///     cannot carry an image drops one silently, and the model answers anyway. A session is as
    ///     exposed to that as an agent is. It sits beneath the function-invocation loop so it
    ///     observes the conversation after tool results have been appended, and above the recorder
    ///     so the occupancy read includes any message it promoted.
    ///     </para>
    /// </remarks>
    public Task<IProviderSession> CreateAsync(
        ProviderSessionSeed seed,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(seed);
        cancellationToken.ThrowIfCancellationRequested();

        var recorder = new PromptSizeRecordingChatClient(_client);
        var pipeline = new FunctionInvokingChatClient(new ImagePromotingChatClient(recorder));

        return Task.FromResult<IProviderSession>(
            new ChatClientProviderSession(
                pipeline,
                recorder,
                seed,
                WindowTokens,
                new ChatClientSessionSettings(
                    _capabilities,
                    _requireUsage,
                    _providerName,
                    _requestedModelId,
                    _defaultModelId,
                    _selectionMaxOutputTokens,
                    _timeProvider)));
    }
}
