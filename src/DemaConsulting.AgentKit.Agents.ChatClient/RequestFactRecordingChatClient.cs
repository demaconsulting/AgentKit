// Copyright (c) DEMA Consulting
// SPDX-License-Identifier: MIT

using DemaConsulting.AgentKit.Core;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Agents.ChatClient;

/// <summary>
///     The facts one request reported about itself, exactly as it reported them.
/// </summary>
/// <remarks>
///     Every member is <see langword="null"/> when that request did not state it; nothing is
///     estimated, defaulted or taken from another request.
/// </remarks>
/// <param name="InputTokens">The prompt tokens the request reported.</param>
/// <param name="OutputTokens">The completion tokens the request reported.</param>
/// <param name="ModelId">The model identifier the response named.</param>
/// <param name="FinishReason">The finish reason the response reported.</param>
/// <param name="ModelVersion">The revision a decorator stamped on the response.</param>
/// <param name="CatalogObservation">The catalog observation a decorator stamped on the response.</param>
internal sealed record RequestFacts(
    long? InputTokens,
    long? OutputTokens,
    string? ModelId,
    ChatFinishReason? FinishReason,
    string? ModelVersion,
    ProviderCatalogObservation? CatalogObservation);

/// <summary>
///     The ordered facts of every request one turn made, created for that turn and dropped after it.
/// </summary>
/// <remarks>
///     <para>
///     A turn is not one request: when the model calls tools the function-invoking layer asks again,
///     and the response it returns merges every request - usage summed (a request that reported nothing
///     counts as zero) and the model, finish reason and properties of whichever response the merge kept.
///     That merge is not a truthful source for call metadata, and its summed usage read as occupancy
///     would make a tool-using agent believe its window full on its first turn. A capture holds each
///     request's own record instead, so the turn is described by its last request, and usage is a
///     total only when every request reported it.
///     </para>
///     <para>
///     <b>The capture belongs to one turn.</b> The session creates a new one for every send and passes
///     it down in <see cref="ChatOptions.AdditionalProperties"/> under <see cref="Key"/>; a
///     <see cref="RequestFactRecordingChatClient"/> appends to it. Nothing keeps it afterwards, so no
///     request's facts can reach another turn. Not safe for concurrent use: a turn's requests are
///     sequential.
///     </para>
/// </remarks>
internal sealed class TurnCapture
{
    /// <summary>
    ///     The <see cref="ChatOptions.AdditionalProperties"/> key the capture travels under.
    /// </summary>
    /// <remarks>
    ///     Removed by <see cref="RequestFactRecordingChatClient"/> before the request reaches any client
    ///     beneath it, so it never reaches a provider.
    /// </remarks>
    internal const string Key = "agentkit.turn_capture";

    /// <summary>
    ///     The records of the requests made so far, oldest first.
    /// </summary>
    private readonly List<RequestFacts> _requests = [];

    /// <summary>
    ///     Gets the facts of every request the turn made, oldest first.
    /// </summary>
    internal IReadOnlyList<RequestFacts> Requests => _requests;

    /// <summary>
    ///     Gets the facts of the last request the turn made, or <see langword="null"/> when none was made.
    /// </summary>
    internal RequestFacts? LastRequest => _requests.Count > 0 ? _requests[^1] : null;

    /// <summary>
    ///     Gets the tokens the turn's requests consumed; a counter is <see langword="null"/> when any
    ///     request did not report it, or when no request was made.
    /// </summary>
    internal ProviderTokenUsage Usage => new(
        Total(request => request.InputTokens),
        Total(request => request.OutputTokens));

    /// <summary>
    ///     Appends the facts of one more request.
    /// </summary>
    /// <param name="facts">The request's facts.</param>
    internal void Add(RequestFacts facts) => _requests.Add(facts);

    /// <summary>
    ///     Sums one counter over the requests, reporting it only when every request reported it.
    /// </summary>
    /// <param name="counter">Selects the counter from a request's facts.</param>
    /// <returns>The total, or <see langword="null"/> for no requests or any request that omitted it.</returns>
    private long? Total(Func<RequestFacts, long?> counter)
    {
        if (_requests.Count == 0)
        {
            return null;
        }

        long total = 0;
        foreach (var request in _requests)
        {
            if (counter(request) is not { } reported)
            {
                return null;
            }

            total += reported;
        }

        return total;
    }
}

/// <summary>
///     Records, for each individual request a turn makes, the facts that request reported, into the
///     <see cref="TurnCapture"/> the request's options carry.
/// </summary>
/// <remarks>
///     <para>
///     This sits beneath the function-invoking layer, where each request of a turn is visible
///     separately, and holds no state of its own: every fact is read from the one response (or stream)
///     in hand and appended to the capture found in that request's options. A request whose options
///     carry no capture records nothing and passes through untouched.
///     </para>
///     <para>
///     <b>The capture never travels further down.</b> The options are copied without the capture's key
///     before they are forwarded, so no layer beneath, and no provider, can see or serialize it, and the
///     options object the layers above hold (which the function-invoking layer reuses for every request
///     of a turn) is never changed.
///     </para>
///     <para>
///     <b>A streamed request is described by its own stream.</b> Usage is the sum of the stream's usage
///     contents (as the library's own aggregation of updates counts it), the model and finish reason are
///     the last the updates named. A stream carries no stamped revision or catalog observation, because
///     decorators stamp whole responses only.
///     </para>
/// </remarks>
/// <param name="innerClient">The client each request is passed to.</param>
internal sealed class RequestFactRecordingChatClient(IChatClient innerClient)
    : DelegatingChatClient(innerClient)
{
    /// <inheritdoc/>
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var (capture, forwarded) = Detach(options);

        var response = await base.GetResponseAsync(messages, forwarded, cancellationToken)
            .ConfigureAwait(false);

        capture?.Add(new RequestFacts(
            response.Usage?.InputTokenCount,
            response.Usage?.OutputTokenCount,
            response.ModelId,
            response.FinishReason,
            response.AdditionalProperties?.TryGetValue(ProviderCallMetadata.ModelVersionKey, out var version) == true
                && version is string revision && !string.IsNullOrWhiteSpace(revision)
                    ? revision
                    : null,
            response.AdditionalProperties?.TryGetValue(ProviderCallMetadata.CatalogObservationKey, out var observed) == true
                ? observed as ProviderCatalogObservation
                : null));

        return response;
    }

    /// <inheritdoc/>
    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var (capture, forwarded) = Detach(options);

        long? input = null;
        long? output = null;
        string? modelId = null;
        ChatFinishReason? finishReason = null;

        try
        {
            await foreach (var update in base.GetStreamingResponseAsync(messages, forwarded, cancellationToken)
                .ConfigureAwait(false))
            {
                modelId = update.ModelId ?? modelId;
                finishReason = update.FinishReason ?? finishReason;

                foreach (var details in update.Contents.OfType<UsageContent>().Select(usage => usage.Details))
                {
                    input = details.InputTokenCount is { } inputTokens ? (input ?? 0) + inputTokens : input;
                    output = details.OutputTokenCount is { } outputTokens ? (output ?? 0) + outputTokens : output;
                }

                yield return update;
            }
        }
        finally
        {
            // Recorded however the stream ended, so a stream the consumer stopped reading is still the
            // turn's last request rather than leaving an earlier request standing in for it.
            capture?.Add(new RequestFacts(input, output, modelId, finishReason, null, null));
        }
    }

    /// <summary>
    ///     Separates the capture from the options that will be forwarded.
    /// </summary>
    /// <param name="options">The options the request carries, or <see langword="null"/>.</param>
    /// <returns>
    ///     The capture the options carried (<see langword="null"/> when none), and the options to
    ///     forward: the same instance when no capture key was present, otherwise a copy without it.
    /// </returns>
    private static (TurnCapture? Capture, ChatOptions? Forwarded) Detach(ChatOptions? options)
    {
        if (options?.AdditionalProperties is not { } properties || !properties.TryGetValue(TurnCapture.Key, out var carried))
        {
            return (null, options);
        }

        var forwarded = options.Clone();
        forwarded.AdditionalProperties!.Remove(TurnCapture.Key);
        if (forwarded.AdditionalProperties.Count == 0)
        {
            forwarded.AdditionalProperties = null;
        }

        return (carried as TurnCapture, forwarded);
    }
}
