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
///     Holds the client and the window, so the application states both once and a rotating session asks
///     for neither again. The client is shared by every session this factory creates and never disposed by
///     them. A factory built with <em>no</em> window creates sessions that perform no compaction, which is
///     what a single, tool-free call (<see cref="ProviderCompletionExtensions"/>) wants; otherwise read the
///     window from the provider where it will say (Ollama publishes the loaded model's context length) or
///     state the window of the model the application selected.
///     </para>
///     <para>
///     <b>Options and usage are the host's declaration.</b> An <see cref="IChatClient"/> cannot say which
///     per-call options it honors, so the host does, through an explicit
///     <see cref="ProviderCapabilities"/> profile; without one the factory declares none
///     (<see cref="ProviderCapabilities.None"/>) and serves plain text calls only. The profile is readable
///     through <see cref="Capabilities"/> without a session, so a call asking for anything outside it is
///     refused before any session is created. <b>Usage is required by default for a finite window</b>
///     (<c>requireUsage</c> defaults from <c>windowTokens</c>): without it a session cannot tell when it is
///     filling and would never compact, and no estimate is made. <c>requireUsage: false</c> is the explicit
///     opt-out; a session with no window needs no usage.
///     </para>
///     <para>
///     Safe for concurrent use: the pipeline holds nothing between requests, and each send keeps its
///     per-request facts in a capture of its own.
///     </para>
/// </remarks>
public sealed class ChatClientProviderSessionFactory : IProviderSessionFactory
{
    /// <summary>
    ///     The pipeline every session sends through: tool invocation over image promotion over the
    ///     request-fact recorder over the application's client (wrapped in the selection's settings
    ///     decorator when one was supplied).
    /// </summary>
    /// <remarks>
    ///     Holds nothing between requests, so every session shares this one. Neither it, nor the settings
    ///     decorator, nor any layer is ever disposed: disposing them would dispose the application's
    ///     client, which outlives the conversation and every session a rotation creates.
    /// </remarks>
    private readonly FunctionInvokingChatClient _pipeline;

    /// <summary>
    ///     Whether a turn that reports no usage is refused.
    /// </summary>
    private readonly bool _requireUsage;

    /// <summary>
    ///     The provider name reported on every call.
    /// </summary>
    private readonly string _providerName;

    /// <summary>
    ///     The selection's output-token ceiling, if a selection was supplied and carries one.
    /// </summary>
    private readonly int? _selectionMaxOutputTokens;

    /// <summary>
    ///     The model the selection names, reported as the requested model on every call.
    /// </summary>
    private readonly string? _requestedModelId;

    /// <summary>
    ///     The clock timing each call.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ChatClientProviderSessionFactory"/> class.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     <b>Hand it the client that talks to the provider, not a pipeline.</b> This factory builds
    ///     the pipeline itself, once: a request-fact recorder directly around the supplied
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
    /// <param name="capabilities">
    ///     The immutable capability profile of this client and model composition, or
    ///     <see langword="null"/> (the default) for <see cref="ProviderCapabilities.None"/>: an
    ///     unknown client declares no option, so any option is refused before a request is made, and
    ///     plain text calls still work. An <see cref="IChatClient"/> cannot say which options it
    ///     honors and AgentKit infers nothing from its name or type, so the host declares them,
    ///     including the limits its backend has (the Ollama package's <c>OllamaCallCapabilities</c> builds
    ///     the profile with the 32-bit seed range). Declare what your configured client really honors:
    ///     the adapter forwards options but cannot verify an arbitrary client applied them.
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
        ProviderCapabilities? capabilities = null,
        bool? requireUsage = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(client);

        // This adapter has no per-call tool-turn ceiling to apply, so a profile claiming one would be
        // a declaration the sessions silently ignore.
        if (capabilities?.Supports(ProviderCallOption.MaxToolTurns) == true)
        {
            throw new ArgumentException(
                "A chat-client session cannot honor MaxToolTurns, so the profile must not declare it.",
                nameof(capabilities));
        }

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
        // provider. The name is a label for audit records; it never selects a capability or a limit.
        var metadata = client.GetService<ChatClientMetadata>();

        // Wrapped once here rather than per session: the decorators hold no per-conversation state,
        // and building the settings decorator now refuses a selection the client cannot apply where
        // the host composed it.
        var withSelection = selection is null ? client : new ModelSettingsChatClient(client, selection);
        _pipeline = new FunctionInvokingChatClient(new ImagePromotingChatClient(new RequestFactRecordingChatClient(withSelection)));
        WindowTokens = windowTokens;
        _providerName = string.IsNullOrWhiteSpace(metadata?.ProviderName) ? "unknown" : metadata.ProviderName;
        _selectionMaxOutputTokens = selection?.Settings.MaxOutputTokens;
        _requestedModelId = selection?.Model.Id;
        Capabilities = capabilities ?? ProviderCapabilities.None(_providerName);
        _requireUsage = requireUsage ?? windowTokens is not null;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    ///     Gets the provider's context window in tokens as supplied at construction, or
    ///     <see langword="null"/> when the sessions perform no compaction.
    /// </summary>
    public int? WindowTokens { get; }

    /// <inheritdoc/>
    /// <remarks>
    ///     The profile supplied at construction (<see cref="ProviderCapabilities.None"/> when none),
    ///     read without creating a session or contacting the provider. This one instance is passed to
    ///     every session the factory creates, so factory and sessions cannot disagree, and a call
    ///     asking for an option outside it, or a value outside its limits, is refused before a session
    ///     exists and before anything is sent.
    /// </remarks>
    public ProviderCapabilities Capabilities { get; }

    /// <inheritdoc/>
    /// <remarks>
    ///     <para>
    ///     The pipeline is built once, at construction, and shared by every session: none of its layers
    ///     holds anything between requests. The facts of a turn's requests live in a
    ///     <see cref="TurnCapture"/> that the session creates for each send and passes down with the
    ///     request, so sessions run at once cannot read each other's, and a replacement session cannot
    ///     inherit what its predecessor reported.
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

        return Task.FromResult<IProviderSession>(
            new ChatClientProviderSession(
                _pipeline,
                seed,
                WindowTokens,
                new ChatClientSessionSettings(
                    Capabilities,
                    _requireUsage,
                    _providerName,
                    _requestedModelId,
                    _selectionMaxOutputTokens,
                    _timeProvider)));
    }
}
