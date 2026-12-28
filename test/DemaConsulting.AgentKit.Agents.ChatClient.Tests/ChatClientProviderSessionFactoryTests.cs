using DemaConsulting.AgentKit.Core;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Agents.ChatClient.Tests;

/// <summary>
///     Unit tests for <see cref="ChatClientProviderSessionFactory"/>: the sessions it creates, the
///     client and window they carry, the pipeline it builds around that client, and
///     construction-time validation.
/// </summary>
public class ChatClientProviderSessionFactoryTests
{
    /// <summary>
    ///     The window the factory is configured with, distinct from any default so a session
    ///     reporting it can only have got it from here.
    /// </summary>
    private const int Window = 4096;

    /// <summary>
    ///     Proves a created session carries the factory's client and the factory's window: it
    ///     reports that window, and its turns reach that client.
    /// </summary>
    [Fact]
    public async Task ChatClientProviderSessionFactory_CreateAsync_CreatesSessionCarryingItsClientAndWindow()
    {
        // Arrange: a factory over one client and one stated window
        var client = RecordingChatClient.Answering("answer", inputTokens: 300);
        var factory = new ChatClientProviderSessionFactory(client, Window);

        // Act: create a session and take a turn on it
        await using var session = await factory.CreateAsync(EmptySeed(), TestContext.Current.CancellationToken);
        await session.SendAsync("hello", TestContext.Current.CancellationToken);

        // Assert: the turn reached the factory's client, and the occupancy is reported against the
        // factory's window rather than any window of the session's own choosing
        Assert.Equal(Window, factory.WindowTokens);
        Assert.Equal(Window, session.CurrentUsage.WindowTokens);
        Assert.Single(client.Requests);
        Assert.Equal(["user:hello"], client.LastMessages.Select(message => $"{message.Role.Value}:{message.Text}"));
    }

    /// <summary>
    ///     Proves the seed reaches the created session, which is what makes a replacement continue
    ///     the conversation rather than start one.
    /// </summary>
    [Fact]
    public async Task ChatClientProviderSessionFactory_CreateAsync_PassesTheSeedToTheSession()
    {
        // Arrange: a factory and the seed a rotation would hand it
        var client = RecordingChatClient.Answering("answer", inputTokens: 300);
        var factory = new ChatClientProviderSessionFactory(client, Window);
        var seed = new ProviderSessionSeed(
            "be brief",
            [],
            [TranscriptEntry.ContextRecord("what happened earlier")]);

        // Act: create a session from it and take a turn
        await using var session = await factory.CreateAsync(seed, TestContext.Current.CancellationToken);
        await session.SendAsync("next", TestContext.Current.CancellationToken);

        // Assert: the provider received the seeded instructions and record before the new message
        Assert.Equal(
            ["system:be brief", "assistant:what happened earlier", "user:next"],
            client.LastMessages.Select(message => $"{message.Role.Value}:{message.Text}"));
    }

    /// <summary>
    ///     Proves each call yields a fresh session over the same client, which is exactly what a
    ///     rotation asks for: a new conversation, and the client the application configured once.
    /// </summary>
    [Fact]
    public async Task ChatClientProviderSessionFactory_CreateAsync_EachCall_ReturnsADistinctSessionOverTheSameClient()
    {
        // Arrange: one factory over one client
        var client = RecordingChatClient.Answering("answer", inputTokens: 300);
        var factory = new ChatClientProviderSessionFactory(client, Window);

        // Act: create two sessions and take a turn on each
        await using var first = await factory.CreateAsync(EmptySeed(), TestContext.Current.CancellationToken);
        await using var second = await factory.CreateAsync(EmptySeed(), TestContext.Current.CancellationToken);
        await first.SendAsync("first", TestContext.Current.CancellationToken);
        await second.SendAsync("second", TestContext.Current.CancellationToken);

        // Assert: they are separate sessions holding separate conversations, both carried on the one
        // client the factory holds
        Assert.NotSame(first, second);
        Assert.Equal(["user:first"], Rendered(client.Requests[0]));
        Assert.Equal(["user:second"], Rendered(client.Requests[1]));
    }

    /// <summary>
    ///     Proves the occupancy a tool-using turn reports is the last request's prompt, not the sum
    ///     of every request the turn made.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     This is the reading the whole session engine turns on, and it is the one a
    ///     tool-calling turn is most easily wrong about. The tool-invoking layer the factory
    ///     installs answers a tool call and asks again, and the response it finally returns carries
    ///     usage summed across every request it made. A session reading that figure would have a
    ///     tool-using agent - which is every agent this library exists for - believe its window was
    ///     full on its first turn, rotate on every turn after it, and eventually discard history to
    ///     reclaim room it never occupied.
    ///     </para>
    ///     <para>
    ///     The scripted sizes are chosen so the right answer and the wrong one cannot be confused:
    ///     the last prompt is 150 and the sum is 250, and both are asserted - the second as the
    ///     figure this must not be.
    ///     </para>
    /// </remarks>
    [Fact]
    public async Task ChatClientProviderSessionFactory_CreateAsync_ToolUsingTurn_ReportsTheLastRequestsPromptNotTheSum()
    {
        // Arrange: a provider that calls a tool and then answers, reporting a different prompt size
        // for each of the two requests that takes, and a session seeded with the tool
        var client = new RecordingChatClient()
            .Queue(
                RecordingChatClient.Answer(
                    [new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", "probe", null)])],
                    inputTokens: 100))
            .Queue("done", inputTokens: 150);
        var factory = new ChatClientProviderSessionFactory(client, Window);
        var seed = new ProviderSessionSeed(null, [AIFunctionFactory.Create(() => "42", "probe")], []);

        // Act: take the turn and read the occupancy
        await using var session = await factory.CreateAsync(seed, TestContext.Current.CancellationToken);
        await session.SendAsync("look it up", TestContext.Current.CancellationToken);
        var usage = session.CurrentUsage;

        // Assert: the turn really did make two requests, and the occupancy is the last one's prompt
        // rather than the total the turn was billed for
        Assert.Equal(2, client.Requests.Count);
        Assert.Equal(150, usage.UsedTokens);
        Assert.Equal(150, usage.ConversationTokens);
        Assert.NotEqual(100 + 150, usage.UsedTokens);
    }

    /// <summary>
    ///     Proves the factory installs tool invocation: a seeded tool is actually run, and its
    ///     result reaches the transcript the turn produces.
    /// </summary>
    /// <remarks>
    ///     A session seeds its tools into every request it sends, so a bare client would emit tool
    ///     calls that nothing answers: the model would wait for a result that never came, and the
    ///     transcript would record a call with no result beside it. The factory owns that placement
    ///     precisely so a correct-looking composition cannot be silently wrong, which is only
    ///     observable by watching the tool run.
    /// </remarks>
    [Fact]
    public async Task ChatClientProviderSessionFactory_CreateAsync_SeededTool_IsInvokedAndItsResultReachesTheTranscript()
    {
        // Arrange: a tool that records being run, and a provider that calls it and then answers
        var invocations = 0;
        var tool = AIFunctionFactory.Create(
            () =>
            {
                invocations++;
                return "42";
            },
            "probe");
        var client = new RecordingChatClient()
            .Queue(
                RecordingChatClient.Answer(
                    [new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", "probe", null)])],
                    inputTokens: 100))
            .Queue("done", inputTokens: 150);
        var factory = new ChatClientProviderSessionFactory(client, Window);
        var seed = new ProviderSessionSeed(null, [tool], []);

        // Act: take the turn
        await using var session = await factory.CreateAsync(seed, TestContext.Current.CancellationToken);
        var turn = await session.SendAsync("look it up", TestContext.Current.CancellationToken);

        // Assert: the tool ran once, the result went back to the provider in a further request, and
        // the call and its result are both recorded in the transcript alongside the answer
        Assert.Equal(1, invocations);
        Assert.Equal(2, client.Requests.Count);
        Assert.Equal(
            [TranscriptEntryKind.ToolCall, TranscriptEntryKind.ToolResult, TranscriptEntryKind.AssistantMessage],
            turn.Entries.Select(entry => entry.Kind));
        Assert.Equal("probe()", turn.Entries[0].Text);
        Assert.Equal("42", turn.Entries[1].Text);
        Assert.Equal("done", turn.ResponseText);
    }

    /// <summary>
    ///     Proves a session's provider pipeline promotes a tool-returned image onto a user message,
    ///     so a provider whose tool-result channel cannot carry one still sees it.
    /// </summary>
    /// <remarks>
    ///     A session is as exposed to the silent-drop asymmetry as an agent is: the provider answers
    ///     describing an image it never received, and nothing reports an error. This asserts the
    ///     decorator is installed beneath the function-invocation loop, where it can observe the
    ///     tool result.
    /// </remarks>
    [Fact]
    public async Task ChatClientProviderSessionFactory_CreateAsync_ToolReturningAnImage_PromotesItOntoAUserMessage()
    {
        // Arrange: a tool returning image content, and a provider that calls it and then answers
        var image = new DataContent("data:image/png;base64,iVBORw0KGgo="u8.ToArray(), "image/png");
        var tool = AIFunctionFactory.Create(() => image, "capture");
        var client = new RecordingChatClient()
            .Queue(
                RecordingChatClient.Answer(
                    [new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", "capture", null)])],
                    inputTokens: 100))
            .Queue("a red square", inputTokens: 150);
        var factory = new ChatClientProviderSessionFactory(client, Window);
        var seed = new ProviderSessionSeed(null, [tool], []);

        // Act: take a turn that runs the tool
        await using var session = await factory.CreateAsync(seed, TestContext.Current.CancellationToken);
        await session.SendAsync("what do you see", TestContext.Current.CancellationToken);

        // Assert: the follow-up request carries the image on a user message, not only in the
        // tool result the provider would have dropped
        var followUp = client.Requests[1].Messages;
        var promoted = followUp
            .Where(message => message.Role == ChatRole.User)
            .SelectMany(message => message.Contents)
            .OfType<DataContent>()
            .ToList();
        Assert.Contains(promoted, part => part.HasTopLevelMediaType("image"));
    }

    /// <summary>
    ///     Proves a created session reads its own occupancy rather than one a previous session left
    ///     behind, which is what makes a replacement report occupying nothing until it has spoken.
    /// </summary>
    /// <remarks>
    ///     The occupancy belongs to the session that made the turn, not to the factory or the pipeline
    ///     every session shares. Were it held anywhere shared, a replacement would inherit the figure
    ///     that provoked the rotation - so the engine would rotate a session that had sent nothing,
    ///     again and again.
    /// </remarks>
    [Fact]
    public async Task ChatClientProviderSessionFactory_CreateAsync_AfterAnEarlierSessionSpoke_TheReplacementOccupiesNothing()
    {
        // Arrange: one factory, and a first session that has taken a turn filling the window
        var client = RecordingChatClient.Answering("answer", inputTokens: 3000);
        var factory = new ChatClientProviderSessionFactory(client, Window);
        var first = await factory.CreateAsync(EmptySeed(), TestContext.Current.CancellationToken);
        await first.SendAsync("hello", TestContext.Current.CancellationToken);
        var occupiedBefore = first.CurrentUsage.UsedTokens;
        await first.DisposeAsync();

        // Act: create the replacement a rotation would, and read its occupancy before it speaks
        await using var replacement = await factory.CreateAsync(
            new ProviderSessionSeed(null, [], [TranscriptEntry.ContextRecord("what happened earlier")]),
            TestContext.Current.CancellationToken);
        var usage = replacement.CurrentUsage;

        // Assert: the replacement occupies nothing, rather than what its predecessor occupied
        Assert.Equal(3000, occupiedBefore);
        Assert.Equal(0, usage.UsedTokens);
        Assert.Equal(Window, usage.WindowTokens);
    }

    /// <summary>
    ///     Proves two sessions from one factory, which share one pipeline, each report only their own
    ///     turns, whatever order they speak in.
    /// </summary>
    [Fact]
    public async Task ChatClientProviderSessionFactory_CreateAsync_TwoSessionsOverTheSharedPipeline_EachReportsItsOwnTurns()
    {
        // Arrange: one factory, a client answering 100 tokens then 300, and two sessions
        var client = new RecordingChatClient().Queue("one", inputTokens: 100).Queue("two", inputTokens: 300);
        var factory = new ChatClientProviderSessionFactory(client, Window);
        await using var first = await factory.CreateAsync(EmptySeed(), TestContext.Current.CancellationToken);
        await using var second = await factory.CreateAsync(EmptySeed(), TestContext.Current.CancellationToken);

        // Act: the first speaks, then the second, then each is read
        var firstTurn = await first.SendAsync("a", TestContext.Current.CancellationToken);
        var secondTurn = await second.SendAsync("b", TestContext.Current.CancellationToken);

        // Assert: each reports the turn it made and nothing of the other's
        Assert.Equal(100, first.CurrentUsage.UsedTokens);
        Assert.Equal(300, second.CurrentUsage.UsedTokens);
        Assert.Equal(100, firstTurn.Metadata.Usage.InputTokens);
        Assert.Equal(300, secondTurn.Metadata.Usage.InputTokens);
    }

    /// <summary>
    ///     Proves a missing client is refused where the application configured its provider.
    /// </summary>
    [Fact]
    public void ChatClientProviderSessionFactory_Constructor_NullClient_Throws()
    {
        // Act / Assert: the omission is refused where the application configured its provider
        Assert.Throws<ArgumentNullException>(() => new ChatClientProviderSessionFactory(null!, Window));
    }

    /// <summary>
    ///     Proves a session's turns carry the selected model and effort to the provider.
    /// </summary>
    [Fact]
    public async Task ChatClientProviderSessionFactory_CreateAsync_WithSelection_TurnsCarryTheSelection()
    {
        // Arrange
        var client = RecordingChatClient.Answering("answer", inputTokens: 300);
        var selection = new ModelSettings("vision-large") { ReasoningEffort = "low" }
            .Bind(ChatClientAgentFactoryTests.SelectableModel());
        var factory = new ChatClientProviderSessionFactory(client, Window, selection);

        // Act
        await using var session = await factory.CreateAsync(EmptySeed(), TestContext.Current.CancellationToken);
        await session.SendAsync("hello", TestContext.Current.CancellationToken);

        // Assert: the selection rode on the turn, and the stated window is still what is accounted
        var options = Assert.Single(client.Requests).Options;
        Assert.Equal("vision-large", options?.ModelId);
        Assert.Equal(ReasoningEffort.Low, options?.Reasoning?.Effort);
        Assert.Equal(Window, session.CurrentUsage.WindowTokens);
    }

    /// <summary>
    ///     Proves a selection a chat client cannot apply is refused where the provider is configured.
    /// </summary>
    [Fact]
    public void ChatClientProviderSessionFactory_Constructor_SelectionWithATier_Throws()
    {
        // Arrange
        var selection = new ModelSettings("vision-large") { ContextTier = "default" }
            .Bind(ChatClientAgentFactoryTests.SelectableModel());

        // Act / Assert
        Assert.Throws<ArgumentException>(
            () => new ChatClientProviderSessionFactory(RecordingChatClient.Answering("x", 1), Window, selection));
    }

    /// <summary>
    ///     Proves a selection whose window differs from the window the factory accounts against is
    ///     refused, even when the client applies the selection's window, because a session would
    ///     account against one figure while the provider ran at another.
    /// </summary>
    [Fact]
    public void ChatClientProviderSessionFactory_Constructor_SelectionWindowDiffersFromWindowTokens_Throws()
    {
        // Arrange: the client applies the selection's 8,192 tokens; the factory is told 4,096
        var selection = new ModelSettings("vision-large") { ContextWindowTokens = 8192 }
            .Bind(ChatClientAgentFactoryTests.SelectableModel());
        using var client = new ChatClientAgentFactoryTests.WindowApplyingChatClient(
            RecordingChatClient.Answering("x", 1),
            8192);

        // Act
        var failure = Assert.Throws<ArgumentException>(
            () => new ChatClientProviderSessionFactory(client, Window, selection));
        var matching = new ChatClientProviderSessionFactory(client, 8192, selection);

        // Assert: the mismatch names both figures; the matching window is accepted and accounted
        Assert.Equal("selection", failure.ParamName);
        Assert.Contains(
            "ContextWindowTokens (8,192) differs from windowTokens (4,096)",
            failure.Message,
            StringComparison.Ordinal);
        Assert.Equal(8192, matching.WindowTokens);
    }

    /// <summary>
    ///     Proves a window that is not positive is refused, because every session this factory makes
    ///     would report an occupancy against it.
    /// </summary>
    /// <param name="windowTokens">The rejected window.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ChatClientProviderSessionFactory_Constructor_NonPositiveWindow_Throws(int windowTokens)
    {
        // Act / Assert: a window of zero or below would make every session report itself full
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new ChatClientProviderSessionFactory(new RecordingChatClient(), windowTokens));
    }

    /// <summary>
    ///     Proves a factory built with no window is accepted and creates sessions that perform no
    ///     compaction, while a window that is given is still validated.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task ChatClientProviderSessionFactory_Constructor_NoWindow_IsAcceptedAndSessionsHaveNone()
    {
        // Arrange and act: no window stated, even alongside a selection carrying one
        var client = RecordingChatClient.Answering("x", 1);
        var factory = new ChatClientProviderSessionFactory(client);
        var selection = new ModelSettings("vision-large") { ContextWindowTokens = 8192 }
            .Bind(ChatClientAgentFactoryTests.SelectableModel());
        using var applying = new ChatClientAgentFactoryTests.WindowApplyingChatClient(client, 8192);
        var withSelection = new ChatClientProviderSessionFactory(applying, selection: selection);
        await using var session = await factory.CreateAsync(EmptySeed(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(factory.WindowTokens);
        Assert.Null(withSelection.WindowTokens);
        Assert.Null(Assert.IsType<ChatClientProviderSession>(session).WindowTokens);
        Assert.Equal(int.MaxValue, session.CurrentUsage.WindowTokens);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new ChatClientProviderSessionFactory(client, windowTokens: 0));
    }

    /// <summary>
    ///     Proves a factory given no profile declares nothing, whatever provider name its client reports -
    ///     Ollama in any letter case included - so no name selects a capability or a limit, and a call
    ///     asking for any option is refused as unsupported.
    /// </summary>
    /// <param name="provider">The provider name the client reports.</param>
    [Theory]
    [InlineData("ollama")]
    [InlineData("Ollama")]
    [InlineData("openai")]
    [InlineData("acme")]
    public void ChatClientProviderSessionFactory_Capabilities_NoProfile_DeclaresNothingEvenForAClientReportingOllama(string provider)
    {
        // Arrange and act: no session is created to read the declaration
        var client = new RecordingChatClient { Metadata = new ChatClientMetadata(provider, null, "m") };
        var capabilities = new ChatClientProviderSessionFactory(client).Capabilities;

        // Assert: nothing is declared and no limit is inferred from the name
        Assert.Empty(capabilities.Supported);
        Assert.Equal(long.MinValue, capabilities.Limits.MinSeed);
        Assert.Equal(long.MaxValue, capabilities.Limits.MaxSeed);
        Assert.Throws<ProviderOptionNotSupportedException>(
            () => capabilities.Prepare(new ProviderCallOptions { Seed = 1 }));
        Assert.Same(ChatResponseFormat.Text, capabilities.Prepare(ProviderCallOptions.Default).ResponseFormat);
    }

    /// <summary>
    ///     Proves the factory passes the one immutable profile it was given to every session it creates, so
    ///     factory and sessions cannot disagree.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task ChatClientProviderSessionFactory_CreateAsync_PassesTheSameProfileInstanceToEverySession()
    {
        // Arrange
        var profile = new ProviderCapabilities("acme", [ProviderCallOption.Seed]);
        var factory = new ChatClientProviderSessionFactory(new RecordingChatClient(), Window, capabilities: profile);

        // Act
        await using var first = await factory.CreateAsync(EmptySeed(), TestContext.Current.CancellationToken);
        await using var second = await factory.CreateAsync(EmptySeed(), TestContext.Current.CancellationToken);

        // Assert
        Assert.Same(profile, factory.Capabilities);
        Assert.Same(profile, first.Capabilities);
        Assert.Same(profile, second.Capabilities);
    }

    /// <summary>
    ///     Proves the usage requirement defaults from the window: a finite window requires usage, no
    ///     window does not, and an explicit value overrides either default.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task ChatClientProviderSessionFactory_Constructor_RequireUsage_DefaultsFromTheWindow()
    {
        // Arrange: factories over a client that reports no usage, differing only in window and setting
        static RecordingChatClient NoUsage() => new RecordingChatClient().Queue(RecordingChatClient.AnswerWithoutUsage("answer"));
        async Task<bool> RefusesAsync(ChatClientProviderSessionFactory factory)
        {
            await using var session = await factory.CreateAsync(EmptySeed(), TestContext.Current.CancellationToken);
            try
            {
                await session.SendAsync("hello", TestContext.Current.CancellationToken);
                return false;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }

        // Act and assert: a window defaults to required; no window to optional
        Assert.True(await RefusesAsync(new ChatClientProviderSessionFactory(NoUsage(), Window)));
        Assert.False(await RefusesAsync(new ChatClientProviderSessionFactory(NoUsage())));

        // An explicit value overrides either default
        Assert.False(await RefusesAsync(new ChatClientProviderSessionFactory(NoUsage(), Window, requireUsage: false)));
        Assert.True(await RefusesAsync(new ChatClientProviderSessionFactory(NoUsage(), requireUsage: true)));
    }

    /// <summary>
    ///     Proves a missing seed is refused rather than turned into a session starting from nothing.
    /// </summary>
    [Fact]
    public async Task ChatClientProviderSessionFactory_CreateAsync_NullSeed_Throws()
    {
        var factory = new ChatClientProviderSessionFactory(new RecordingChatClient(), Window);

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => factory.CreateAsync(null!, TestContext.Current.CancellationToken));
    }

    /// <summary>
    ///     Proves a canceled creation yields no session, so a canceled rotation leaves nothing
    ///     unowned.
    /// </summary>
    [Fact]
    public async Task ChatClientProviderSessionFactory_CreateAsync_Canceled_Throws()
    {
        var factory = new ChatClientProviderSessionFactory(new RecordingChatClient(), Window);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => factory.CreateAsync(EmptySeed(), cancellation.Token));
    }

    /// <summary>
    ///     Builds a seed carrying nothing, for a test about something other than seeding.
    /// </summary>
    /// <returns>A seed with no instructions, tools or history.</returns>
    private static ProviderSessionSeed EmptySeed() => new(null, [], []);

    /// <summary>
    ///     Renders a recorded request's conversation as role-and-text strings.
    /// </summary>
    /// <param name="request">The request to render.</param>
    /// <returns>One string per message.</returns>
    private static IEnumerable<string> Rendered(RecordingChatClient.RecordedRequest request) =>
        request.Messages.Select(message => $"{message.Role.Value}:{message.Text}");
}
