// Copyright (c) DEMA Consulting
// SPDX-License-Identifier: MIT

using DemaConsulting.AgentKit.Core;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Agents.ChatClient;

/// <summary>
///     Records, for each individual request a turn makes, the facts the turn's metadata and occupancy
///     are built from.
/// </summary>
/// <remarks>
///     <para>
///     A turn is not one request: when the model calls tools the function-invoking layer asks again,
///     and the <see cref="ChatResponse"/> it returns merges every request - usage summed (a request that
///     reported nothing counts as zero) and the model, finish reason and properties of whichever response
///     the merge kept. That is not a truthful source for call metadata, and the summed usage read as
///     occupancy would make a tool-using agent believe its window full on its first turn. So this sits
///     underneath the function-invoking layer, sees each request separately, and keeps:
///     </para>
///     <list type="bullet">
///         <item>
///             <description>
///             <b>Last-request facts</b>, overwritten by every response, including with nothing: prompt size
///             (occupancy), model identifier, finish reason, stamped revision and catalog observation. A
///             final response that omits identity leaves it null rather than inheriting an earlier one.
///             </description>
///         </item>
///         <item>
///             <description>
///             <b>Turn usage</b>, summed over the requests, a counter reported only when every request
///             reported it, so a partial subtotal never looks like a total.
///             </description>
///         </item>
///     </list>
///     <para>
///     Only non-streaming responses are recorded in full; a streaming request records occupancy only,
///     and clears every other last-request fact when it starts, so it never reports an earlier request's
///     identity.
///     </para>
/// </remarks>
/// <param name="innerClient">The client each request is passed to.</param>
internal sealed class PromptSizeRecordingChatClient(IChatClient innerClient)
    : DelegatingChatClient(innerClient)
{
    /// <summary>
    ///     The requests answered since the last <see cref="Forget"/>.
    /// </summary>
    private int _calls;

    /// <summary>
    ///     The input tokens summed over the requests that reported them.
    /// </summary>
    private long _inputTokens;

    /// <summary>
    ///     The output tokens summed over the requests that reported them.
    /// </summary>
    private long _outputTokens;

    /// <summary>
    ///     Whether any request reported no input tokens.
    /// </summary>
    private bool _inputIncomplete;

    /// <summary>
    ///     Whether any request reported no output tokens.
    /// </summary>
    private bool _outputIncomplete;

    /// <summary>
    ///     Gets the prompt tokens the most recent request reported, or <see langword="null"/> when no
    ///     request has reported any.
    /// </summary>
    public long? LastPromptTokens { get; private set; }

    /// <summary>
    ///     Gets the model identifier the most recent response named, or <see langword="null"/>.
    /// </summary>
    public string? LastModelId { get; private set; }

    /// <summary>
    ///     Gets the finish reason the most recent response reported, or <see langword="null"/>.
    /// </summary>
    public ChatFinishReason? LastFinishReason { get; private set; }

    /// <summary>
    ///     Gets the revision a decorator stamped on the most recent response, or <see langword="null"/>.
    /// </summary>
    public string? LastModelVersion { get; private set; }

    /// <summary>
    ///     Gets the catalog observation a decorator stamped on the most recent response, or
    ///     <see langword="null"/>.
    /// </summary>
    public ProviderCatalogObservation? LastCatalogObservation { get; private set; }

    /// <summary>
    ///     Gets the tokens the turn's requests consumed; a counter is <see langword="null"/> when any
    ///     request did not report it, or when none was made.
    /// </summary>
    public ProviderTokenUsage TurnUsage => new(
        _calls > 0 && !_inputIncomplete ? _inputTokens : null,
        _calls > 0 && !_outputIncomplete ? _outputTokens : null);

    /// <summary>
    ///     Forgets everything recorded, so the next reading can only come from a request made after
    ///     this call.
    /// </summary>
    /// <remarks>
    ///     Called at the start of each turn. Without it the recorded figure outlives the turn that
    ///     produced it, and a provider that reports usage once and then stops would hold occupancy
    ///     frozen at that first reading - never reaching the rotation threshold again while the
    ///     conversation grew without limit behind it.
    /// </remarks>
    public void Forget()
    {
        _calls = 0;
        _inputTokens = 0;
        _outputTokens = 0;
        _inputIncomplete = false;
        _outputIncomplete = false;
        LastPromptTokens = null;
        LastModelId = null;
        LastFinishReason = null;
        LastModelVersion = null;
        LastCatalogObservation = null;
    }

    /// <inheritdoc/>
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken)
            .ConfigureAwait(false);

        _calls++;

        // Occupancy is the last request's prompt: a response that reports none clears it rather
        // than leaving an earlier, smaller request's figure standing in for it.
        LastPromptTokens = response.Usage?.InputTokenCount;
        if (LastPromptTokens is { } input)
        {
            _inputTokens += input;
        }
        else
        {
            _inputIncomplete = true;
        }

        if (response.Usage?.OutputTokenCount is { } output)
        {
            _outputTokens += output;
        }
        else
        {
            _outputIncomplete = true;
        }

        // Overwritten by every response, including with nothing, so the facts describe the last
        // request and never a mixture of two.
        LastModelId = response.ModelId;
        LastFinishReason = response.FinishReason;
        LastModelVersion = response.AdditionalProperties?.TryGetValue(ProviderCallMetadata.ModelVersionKey, out var version) == true
            && version is string revision && !string.IsNullOrWhiteSpace(revision)
                ? revision
                : null;
        LastCatalogObservation = response.AdditionalProperties?.TryGetValue(ProviderCallMetadata.CatalogObservationKey, out var observed) == true
            ? observed as ProviderCatalogObservation
            : null;

        return response;
    }

    /// <inheritdoc/>
    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // This request's facts are unknown until it reports them; an earlier request's are not it.
        LastPromptTokens = null;
        LastModelId = null;
        LastFinishReason = null;
        LastModelVersion = null;
        LastCatalogObservation = null;

        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken)
            .ConfigureAwait(false))
        {
            foreach (var content in update.Contents)
            {
                if (content is UsageContent usage && usage.Details.InputTokenCount is { } tokens)
                {
                    LastPromptTokens = tokens;
                }
            }

            yield return update;
        }
    }
}
