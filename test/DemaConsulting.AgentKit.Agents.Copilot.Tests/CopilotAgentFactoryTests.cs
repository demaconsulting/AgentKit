using DemaConsulting.AgentKit.Agents.Copilot;
using Microsoft.Copilot;
using Microsoft.Copilot.Rpc;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Agents.Copilot.Tests;

/// <summary>
///     Unit tests for <see cref="CopilotAgentFactory"/>: construction-time validation, the
///     host-supplied permission handler override, instruction handling, and model selection.
/// </summary>
public class CopilotAgentFactoryTests
{
    /// <summary>
    ///     Proves a null tool list is refused as a programming error.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_NullTools_Throws()
    {
        Assert.Throws<ArgumentNullException>(
            () => CopilotAgentFactory.BuildSessionConfig(null!, instructions: null, onPermissionRequest: null));
    }

    /// <summary>
    ///     Proves an empty tool list is accepted as the deliberate no-tools posture, and that the posture is
    ///     everything it claims: an empty allow-list, no published tool, every built-in excluded by name, the
    ///     MCP built-in disabled, and permissions pinned to a handler that approves nothing. A host that
    ///     builds an agent from an accidentally empty list gets that posture, not an error, so the
    ///     posture must not be weaker than a session built with tools.
    /// </summary>
    [Fact]
    public async Task CopilotAgentFactory_BuildSessionConfig_EmptyTools_IsTheNoToolsPosture()
    {
        // Act
        var config = CopilotAgentFactory.BuildSessionConfig([], instructions: null, onPermissionRequest: null);

        // Assert: nothing published or allowed, every built-in excluded by name
        Assert.Empty(config.Tools.Definitions!);
        Assert.Empty(config.Tools.AvailableTools!);
        Assert.Equal(
            CopilotAgentFactory.ReservedBuiltInToolNames.Order(StringComparer.Ordinal),
            config.Tools.ExcludedTools!.Order(StringComparer.Ordinal));
        Assert.Contains("powershell", config.Tools.ExcludedTools!);
        Assert.Contains("web_fetch", config.Tools.ExcludedTools!);

        // Assert: the rest of the confinement is intact, and the handler rejects every request
        Assert.Contains(CopilotAgentFactory.BuiltInGitHubMcpServer, config.Mcp.DisabledServers!);
        Assert.Equal(PermissionMode.Manual, config.Permissions.Mode);
        var decision = await config.Permissions.OnRequest!(
            new PermissionRequestCustomTool { ToolName = "doc_read", ToolDescription = "reads a document" },
            new PermissionInvocation());
        Assert.NotEqual(PermissionDecision.ApproveOnce().Kind, decision.Kind);
        Assert.Equal(
            SectionOverrideAction.Remove,
            config.SystemMessage!.Sections![SystemMessageSection.EnvironmentContext].Action);
    }

    /// <summary>
    ///     Proves a session built with tools excludes nothing by name: the exclusion belongs to the
    ///     no-tools posture alone, and applying it to an agent that has tools would remove the very
    ///     built-in names its allow-list never granted for a different reason.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_WithTools_ExcludesNothingByName()
    {
        // Act
        var config = CopilotAgentFactory.BuildSessionConfig([MakeTool("doc_read")], instructions: null, onPermissionRequest: null);

        // Assert
        Assert.Null(config.Tools.ExcludedTools);
        Assert.Equal(["custom:doc_read"], config.Tools.AvailableTools);
    }

    /// <summary>
    ///     Proves the resume path carries the no-tools posture too: a resumed conversation is confined
    ///     afresh, so a no-tools conversation must not become a session with the runtime's defaults.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildResumeSessionConfig_EmptyTools_IsTheNoToolsPosture()
    {
        // Act
        var config = CopilotAgentFactory.BuildResumeSessionConfig([], instructions: null, onPermissionRequest: null);

        // Assert
        Assert.Empty(config.Tools.AvailableTools!);
        Assert.NotEmpty(config.Tools.ExcludedTools!);
        Assert.True(CopilotSessionChannel.IsNoTools(config));
    }

    /// <summary>
    ///     Proves the agent factory entry point builds an agent from an empty tool list rather than
    ///     refusing it.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_CreateAgent_EmptyTools_BuildsAnAgent()
    {
        // Arrange
        var runtime = new FakeCopilotRuntime();

        // Act
        var agent = CopilotAgentFactory.CreateAgent(
            [],
            instructions: null,
            onPermissionRequest: null,
            name: null,
            model: null,
            workingDirectory: null,
            runtime.Opener,
            runtime.Resumer);

        // Assert
        Assert.NotNull(agent);
    }

    /// <summary>
    ///     Proves a null entry in the tool list is refused.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_NullToolEntry_Throws()
    {
        var tools = new List<AIFunction> { MakeTool("doc_read"), null! };

        Assert.Throws<ArgumentNullException>(
            () => CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null));
    }

    /// <summary>
    ///     Proves two tools sharing a name are refused: both the published tool set and the derived
    ///     allow-list would be ambiguous.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_DuplicateToolNames_Throws()
    {
        var tools = new List<AIFunction> { MakeTool("doc_read"), MakeTool("doc_read") };

        var ex = Assert.Throws<ArgumentException>(
            () => CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null));
        Assert.Contains("doc_read", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a null runtime is refused before any session is built.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_Create_NullRuntime_Throws()
    {
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        Assert.Throws<ArgumentNullException>(() => CopilotAgentFactory.Create(null!, tools));
    }

    /// <summary>
    ///     Proves a host-supplied permission handler overrides the safe default: the exact delegate
    ///     the host supplied is the one installed on the session.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_HostHandler_IsInstalled()
    {
        var tools = new List<AIFunction> { MakeTool("doc_read") };
        Func<PermissionRequest, PermissionInvocation, Task<PermissionDecision>> handler =
            (_, _) => Task.FromResult(PermissionDecision.ApproveOnce());

        var config = CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: handler);

        Assert.Same(handler, config.Permissions.OnRequest);
    }

    /// <summary>
    ///     Proves a permission handler supplied with an empty tool list is refused on every path -
    ///     creating an agent, building a created-session configuration and building a resumed-session
    ///     configuration - rather than installed or silently ignored, because the no-tools posture's
    ///     handler must approve nothing.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_EmptyTools_WithHostHandler_IsRefusedOnEveryPath()
    {
        // Arrange
        Func<PermissionRequest, PermissionInvocation, Task<PermissionDecision>> handler =
            (_, _) => Task.FromResult(PermissionDecision.ApproveOnce());
        var runtime = new FakeCopilotRuntime();

        // Act
        var create = Assert.Throws<ArgumentException>(
            () => CopilotAgentFactory.CreateAgent(
                [],
                instructions: null,
                onPermissionRequest: handler,
                name: null,
                model: null,
                workingDirectory: null,
                runtime.Opener,
                runtime.Resumer));
        var created = Assert.Throws<ArgumentException>(
            () => CopilotAgentFactory.BuildSessionConfig([], instructions: null, onPermissionRequest: handler));
        var resumed = Assert.Throws<ArgumentException>(
            () => CopilotAgentFactory.BuildResumeSessionConfig([], instructions: null, onPermissionRequest: handler));

        // Assert: each names the parameter and the posture
        foreach (var exception in new[] { create, created, resumed })
        {
            Assert.Equal("onPermissionRequest", exception.ParamName);
            Assert.Contains("no-tools", exception.Message, StringComparison.Ordinal);
            Assert.Contains("default-deny", exception.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///     Proves a no-tools session built without a handler is given the default-deny handler, which
    ///     approves nothing - not even a custom-tool request - on both the created and resumed paths.
    /// </summary>
    [Fact]
    public async Task CopilotAgentFactory_EmptyTools_NoHandler_InstallsDefaultDenyThatApprovesNothing()
    {
        // Act
        var created = CopilotAgentFactory.BuildSessionConfig([], instructions: null, onPermissionRequest: null);
        var resumed = CopilotAgentFactory.BuildResumeSessionConfig([], instructions: null, onPermissionRequest: null);

        // Assert
        foreach (var handler in new[] { created.Permissions.OnRequest!, resumed.Permissions.OnRequest! })
        {
            var decision = await handler(
                new PermissionRequestCustomTool { ToolName = "doc_read", ToolDescription = "reads a document" },
                new PermissionInvocation());
            Assert.NotEqual(PermissionDecision.ApproveOnce().Kind, decision.Kind);
        }
    }

    /// <summary>
    ///     Proves a host handler supplied with a non-empty tool list still replaces the default on the
    ///     created and resumed paths, so refusing it for the no-tools posture changed nothing else.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_WithTools_HostHandler_StillReplacesDefaultOnCreateAndResume()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read") };
        Func<PermissionRequest, PermissionInvocation, Task<PermissionDecision>> handler =
            (_, _) => Task.FromResult(PermissionDecision.ApproveOnce());

        // Act
        var created = CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: handler);
        var resumed = CopilotAgentFactory.BuildResumeSessionConfig(tools, instructions: null, onPermissionRequest: handler);

        // Assert
        Assert.Same(handler, created.Permissions.OnRequest);
        Assert.Same(handler, resumed.Permissions.OnRequest);
    }

    /// <summary>
    ///     Proves supplied instructions are carried as the content of the session's system message,
    ///     and that a session built without instructions carries no system-message content.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_Instructions_CarriedOnSystemMessage()
    {
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        var withInstructions =
            CopilotAgentFactory.BuildSessionConfig(tools, instructions: "be concise", onPermissionRequest: null);
        var withoutInstructions =
            CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null);

        Assert.NotNull(withInstructions.SystemMessage);
        Assert.Equal("be concise", withInstructions.SystemMessage.Content);
        Assert.Null(withoutInstructions.SystemMessage!.Content);
    }

    /// <summary>
    ///     Proves every session the factory builds — an agent's created and resumed sessions and an
    ///     engine-driven session, with and without instructions — removes the runtime's host
    ///     environment context from the system prompt, and carries the instructions, if any, as the
    ///     message's content.
    /// </summary>
    /// <remarks>
    ///     The environment context names the working directory, the operating system, the git root,
    ///     a directory listing and the available tools. Empty mode removes it client-side; AgentKit
    ///     cannot read the client's mode, so it removes it on every session itself.
    /// </remarks>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_EnvironmentContext_IsRemoved()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        foreach (var instructions in new[] { "be concise", null })
        {
            // Act: every builder, with and without instructions
            SessionOptionsBase[] configs =
            [
                CopilotAgentFactory.BuildSessionConfig(tools, instructions, onPermissionRequest: null),
                CopilotAgentFactory.BuildResumeSessionConfig(tools, instructions, onPermissionRequest: null),
                CopilotAgentFactory.BuildEngineSessionConfig(tools, instructions, model: null),
            ];

            // Assert
            foreach (var config in configs)
            {
                var message = config.SystemMessage;
                Assert.NotNull(message);
                Assert.Equal<SystemMessageMode?>(SystemMessageMode.Customize, message.Mode);
                Assert.NotNull(message.Sections);
                Assert.Equal<SectionOverrideAction?>(
                    SectionOverrideAction.Remove,
                    message.Sections[SystemMessageSection.EnvironmentContext].Action);
                Assert.Equal(instructions, message.Content);
            }
        }
    }

    /// <summary>
    ///     Proves every session the factory builds switches the runtime's experimental features off
    ///     and skips embedding retrieval, a context channel shared across sessions.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_ExperimentalModeAndEmbeddingRetrieval_AreOff()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        // Act
        SessionOptionsBase[] configs =
        [
            CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null),
            CopilotAgentFactory.BuildResumeSessionConfig(tools, instructions: null, onPermissionRequest: null),
            CopilotAgentFactory.BuildEngineSessionConfig(tools, instructions: null, model: null),
        ];

        // Assert
        Assert.All(configs, config =>
        {
            Assert.False(config.Experiments.EnableExperimentalMode);
            Assert.True(config.State.SkipEmbeddingRetrieval);
        });
    }

    /// <summary>
    ///     Proves every session the factory builds switches the runtime's commit co-author trailers
    ///     off. Off is an Empty-mode default; the SDK forwards the setting in any other mode only when
    ///     it is set, so leaving it unset would hand a non-Empty client's own default to the session.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_GitCoauthorTrailers_AreOff()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        // Act
        SessionOptionsBase[] configs =
        [
            CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null),
            CopilotAgentFactory.BuildResumeSessionConfig(tools, instructions: null, onPermissionRequest: null),
            CopilotAgentFactory.BuildEngineSessionConfig(tools, instructions: null, model: null),
        ];

        // Assert: set to false on every builder, not merely left unset
        Assert.All(configs, config => Assert.False(config.Git.CoauthorEnabled));
    }

    /// <summary>
    ///     Proves a supplied model name is carried onto the session, so an application can choose
    ///     which Copilot model backs its agent without going around this factory — going around it
    ///     forfeits the built-in suppression and the default-safe permission handler.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_Model_CarriedOnSession()
    {
        // Arrange: a valid tool set and a named model
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        // Act: build the session the factory would hand to the runtime, naming the model
        var config = CopilotAgentFactory.BuildSessionConfig(
            tools,
            instructions: null,
            onPermissionRequest: null,
            model: "gpt-5.4-mini");

        // Assert: the session carries exactly the supplied name
        Assert.Equal("gpt-5.4-mini", config.Model);
    }

    /// <summary>
    ///     Proves omitting the model leaves the session's model at its default, so the runtime
    ///     chooses. This is what makes the parameter purely additive: a caller that says nothing
    ///     about the model gets precisely the behavior it had before the parameter existed.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_NoModel_LeavesSessionModelAtDefault()
    {
        // Arrange: a valid tool set, and an untouched session for the default to compare against
        var tools = new List<AIFunction> { MakeTool("doc_read") };
        var untouched = new CreateSessionOptions();

        // Act: build the session without naming a model
        var config = CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null);

        // Assert: the model is whatever a freshly constructed session carries — the factory set
        // nothing, so the runtime applies its own default
        Assert.Equal(untouched.Model, config.Model);
    }

    /// <summary>
    ///     Proves the factory withholds both channels of runtime-injected capability on every session
    ///     it builds: skills are disabled and custom instructions are skipped.
    /// </summary>
    /// <remarks>
    ///     Either value reverting to the permissive one would widen the agent beyond what its host
    ///     attached without changing anything the host wrote, so both are asserted here rather than
    ///     left to inspection of the factory.
    /// </remarks>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_InjectedCapability_IsWithheld()
    {
        // Arrange: a valid tool set
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        // Act: build the session the factory would hand to the runtime
        var config = CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null);

        // Assert: the agent receives only the capability and direction its host attached
        Assert.False(config.Skills.Enabled);
        Assert.True(config.Instructions.SkipCustomInstructions);

        // The further channels the runtime offers are withheld explicitly too, independent of the
        // client mode the host chose.
        Assert.False(config.Tools.LargeOutput!.Enabled);
        Assert.False(config.Tools.Search!.Enabled);
        Assert.False(config.State.Memory!.Enabled);
        Assert.False(config.State.EnableCrossSessionStore);
        Assert.False(config.Hooks.EnableRepositoryHooks);
        Assert.Empty(config.Agents.IncludedBuiltInAgents!);
        Assert.True(config.Agents.LocalDiscoveryOnly);
        Assert.Null(config.Agents.Definitions);
        Assert.Null(config.Agents.Selected);
        Assert.False(config.EnableConfigDiscovery);
        Assert.False(config.Extensions.Enabled);
        Assert.Null(config.Mcp.Servers);
        Assert.Contains(CopilotAgentFactory.BuiltInGitHubMcpServer, config.Mcp.DisabledServers!);
    }

    /// <summary>
    ///     Proves the agent path leaves the Copilot runtime's own compaction alone. This is the one
    ///     deliberate asymmetry between the two configuration paths: a plain agent has no AgentKit
    ///     compactor behind it, so moving the runtime's threshold would remove protection rather than
    ///     prevent a conflict.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_LeavesTheRuntimesCompactionUntouched()
    {
        // Arrange: a valid tool set, and an untouched session for the default to compare against
        var tools = new List<AIFunction> { MakeTool("doc_read") };
        var untouched = new CreateSessionOptions();

        // Act
        var config = CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null);

        // Assert: whatever a freshly constructed session carries - the factory set nothing
        Assert.Equal(untouched.State.InfiniteSessions, config.State.InfiniteSessions);
    }

    /// <summary>
    ///     Proves the engine path holds the runtime's own compaction off until well past the point
    ///     the engine rotates.
    /// </summary>
    /// <remarks>
    ///     The threshold is the assertion that matters, because the flag does not work: measured
    ///     against the live runtime, a session created with <c>Enabled = false</c> compacted as soon as
    ///     the threshold was crossed, exactly as one created with it true. The threshold is honored,
    ///     and it is what keeps the two compactors apart — the engine rotates at 0.70, and the
    ///     runtime's default of 0.80 leaves only a tenth of the window between them, which one turn
    ///     returning a large tool result can cross in a single step.
    /// </remarks>
    [Fact]
    public void CopilotAgentFactory_BuildEngineSessionConfig_HoldsTheRuntimesCompactionWellAboveRotation()
    {
        // Arrange / Act
        var config = CopilotAgentFactory.BuildEngineSessionConfig(
            [MakeTool("doc_read")],
            instructions: null,
            model: null);

        // Assert: the honored setting is raised clear of the engine's own rotation point, and the
        // flag is still stated so the intent survives if the runtime ever respects it
        Assert.NotNull(config.State.InfiniteSessions);
        Assert.False(config.State.InfiniteSessions.Enabled);
        Assert.NotNull(config.State.InfiniteSessions.BackgroundCompactionThreshold);
        Assert.True(config.State.InfiniteSessions.BackgroundCompactionThreshold > 0.90);
    }

    /// <summary>
    ///     Proves the engine path accepts an empty tool list and produces the same no-tools posture the
    ///     agent path does: the summarizer and a tool-free call run on exactly this configuration, and it
    ///     is the strongest confinement this factory can express, not the weakest.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildEngineSessionConfig_EmptyTools_ProducesAnEmptyAllowList()
    {
        // Arrange / Act
        var config = CopilotAgentFactory.BuildEngineSessionConfig([], instructions: null, model: null);

        // Assert: nothing published, nothing allowed, every built-in excluded, and the injection channels still shut
        Assert.Empty(config.Tools.Definitions!);
        Assert.Empty(config.Tools.AvailableTools!);
        Assert.NotEmpty(config.Tools.ExcludedTools!);
        Assert.Contains("view", config.Tools.ExcludedTools!);
        Assert.False(config.Skills.Enabled);
        Assert.True(config.Instructions.SkipCustomInstructions);
    }

    /// <summary>
    ///     Proves both configuration paths derive the allow-list identically, which is the property
    ///     that makes having two builders safe: they differ in what tool lists they accept and in the
    ///     runtime's compaction, and in nothing that decides what a session may call.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BothPaths_DeriveTheSameConfinement()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read"), MakeTool("doc_write") };

        // Act
        var agent = CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null);
        var engine = CopilotAgentFactory.BuildEngineSessionConfig(tools, instructions: null, model: null);

        // Assert
        Assert.Equal(agent.Tools.AvailableTools, engine.Tools.AvailableTools);
        Assert.Equal(
            agent.Tools.Definitions!.Select(tool => tool.Name),
            engine.Tools.Definitions!.Select(tool => tool.Name));
        Assert.Equal(agent.Skills.Enabled, engine.Skills.Enabled);
        Assert.Equal(agent.Instructions.SkipCustomInstructions, engine.Instructions.SkipCustomInstructions);
        Assert.Equal(agent.EnableConfigDiscovery, engine.EnableConfigDiscovery);
        Assert.Equal(agent.Agents.LocalDiscoveryOnly, engine.Agents.LocalDiscoveryOnly);
        Assert.Equal(agent.Agents.IncludedBuiltInAgents, engine.Agents.IncludedBuiltInAgents);
    }

    /// <summary>
    ///     Proves the engine path still refuses a tool list that could not produce an unambiguous
    ///     allow-list. Emptiness is the only rule the two paths disagree about.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildEngineSessionConfig_DuplicateToolNames_Throws()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read"), MakeTool("doc_read") };

        // Act / Assert
        var ex = Assert.Throws<ArgumentException>(
            () => CopilotAgentFactory.BuildEngineSessionConfig(tools, instructions: null, model: null));
        Assert.Contains("doc_read", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves every allow-list entry is source-qualified as a custom tool, so the runtime can
    ///     match only a tool this package registered and never a built-in of the same name.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_AllowListIsSourceQualified()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read"), MakeTool("doc_view") };

        // Act
        var config = CopilotAgentFactory.BuildEngineSessionConfig(tools, instructions: null, model: null);

        // Assert: every entry carries the custom qualifier
        Assert.Equal(["custom:doc_read", "custom:doc_view"], config.Tools.AvailableTools);
    }

    /// <summary>
    ///     Proves the runtime's diversion of a large tool result to a temporary file is switched off,
    ///     so a result reaches the model inline rather than as a path no allowed tool can read.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_LargeOutputDiversion_IsDisabled()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        // Act
        var agent = CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null);
        var engine = CopilotAgentFactory.BuildEngineSessionConfig(tools, instructions: null, model: null);

        // Assert
        Assert.False(agent.Tools.LargeOutput!.Enabled);
        Assert.False(engine.Tools.LargeOutput!.Enabled);
    }

    /// <summary>
    ///     Proves the runtime's built-in GitHub MCP server is disabled outright on every path, rather
    ///     than merely filtered by the allow-list.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_GitHubMcpServer_IsDisabled()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        // Act
        var agent = CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null);
        var resume = CopilotAgentFactory.BuildResumeSessionConfig(tools, instructions: null, onPermissionRequest: null);
        var engine = CopilotAgentFactory.BuildEngineSessionConfig([], instructions: null, model: null);

        // Assert
        Assert.Equal(["github-mcp-server"], agent.Mcp.DisabledServers);
        Assert.Equal(["github-mcp-server"], resume.Mcp.DisabledServers);
        Assert.Equal(["github-mcp-server"], engine.Mcp.DisabledServers);
    }

    /// <summary>
    ///     Proves a supplied working directory is carried onto the session, and that a session built
    ///     without one leaves it to the runtime.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_WorkingDirectory_IsCarriedOrLeftToTheRuntime()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read") };
        var workspace = Path.Join(Path.GetTempPath(), "workspace");

        // Act
        var carried = CopilotAgentFactory.BuildSessionConfig(
            tools, instructions: null, onPermissionRequest: null, workingDirectory: workspace);
        var blank = CopilotAgentFactory.BuildSessionConfig(
            tools, instructions: null, onPermissionRequest: null, workingDirectory: "  ");
        var omitted = CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null);

        // Assert
        Assert.Equal(workspace, carried.WorkingDirectory);
        Assert.Null(blank.WorkingDirectory);
        Assert.Null(omitted.WorkingDirectory);
    }

    /// <summary>
    ///     Proves a resumed agent session is confined exactly as a created one is: the same
    ///     allow-list and definitions, the same withheld channels, the default-deny handler, and the
    ///     same model, working directory and instructions.
    /// </summary>
    [Fact]
    public async Task CopilotAgentFactory_BuildResumeSessionConfig_DerivesTheSameConfinement()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read"), MakeTool("doc_write") };
        var workspace = Path.Join(Path.GetTempPath(), "workspace");

        // Act
        var created = CopilotAgentFactory.BuildSessionConfig(
            tools, "be concise", onPermissionRequest: null, model: "gpt-5.4-mini", workingDirectory: workspace);
        var resumed = CopilotAgentFactory.BuildResumeSessionConfig(
            tools, "be concise", onPermissionRequest: null, model: "gpt-5.4-mini", workingDirectory: workspace);

        // Assert: what the session may call, and what is withheld from it
        Assert.Equal(created.Tools.AvailableTools, resumed.Tools.AvailableTools);
        Assert.Equal(
            created.Tools.Definitions!.Select(tool => tool.Name),
            resumed.Tools.Definitions!.Select(tool => tool.Name));
        Assert.False(resumed.Skills.Enabled);
        Assert.True(resumed.Instructions.SkipCustomInstructions);
        Assert.False(resumed.Tools.LargeOutput!.Enabled);
        Assert.False(resumed.State.Memory!.Enabled);
        Assert.Empty(resumed.Agents.IncludedBuiltInAgents!);
        Assert.True(resumed.Agents.LocalDiscoveryOnly);
        Assert.False(resumed.EnableConfigDiscovery);

        // Assert: the host's own settings
        Assert.Equal("gpt-5.4-mini", resumed.Model);
        Assert.Equal(workspace, resumed.WorkingDirectory);
        Assert.Equal("be concise", resumed.SystemMessage!.Content);

        // Assert: the default-deny handler is installed and rejects a built-in request
        var decision = await resumed.Permissions.OnRequest!(new PermissionRequest { Kind = "shell" }, null!);
        Assert.Equal(PermissionDecision.Reject("x").Kind, decision.Kind);
    }

    /// <summary>
    ///     Proves token streaming is turned on for the agent's sessions, created and resumed, and left
    ///     off for the engine's, which take only a turn's final answer.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_AgentPath_EnablesStreaming()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        // Act
        var created = CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null);
        var resumed = CopilotAgentFactory.BuildResumeSessionConfig(tools, instructions: null, onPermissionRequest: null);
        var engine = CopilotAgentFactory.BuildEngineSessionConfig(tools, instructions: null, model: null);

        // Assert
        Assert.True(created.Events.Streaming);
        Assert.True(resumed.Events.Streaming);
        Assert.NotEqual(true, engine.Events.Streaming);
    }

    /// <summary>
    ///     Proves a tool carrying the name of one of the runtime's built-in tools is refused before
    ///     any session exists, on every platform's built-in names and regardless of case.
    /// </summary>
    /// <param name="name">A built-in tool's name, as a supplied tool might carry it.</param>
    [Theory]
    [InlineData("view")]
    [InlineData("bash")]
    [InlineData("powershell")]
    [InlineData("View")]
    [InlineData("task_complete")]
    public void CopilotAgentFactory_BuildSessionConfig_BuiltInToolName_Throws(string name)
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read"), MakeTool(name) };

        // Act
        var failure = Assert.Throws<ArgumentException>(
            () => CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null));

        // Assert: the refusal names the tool and the parameter, and tells the host what to do
        Assert.Equal("tools", failure.ParamName);
        Assert.Contains($"'{name}'", failure.Message, StringComparison.Ordinal);
        Assert.Contains("Rename the tool", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the built-in name refusal holds on the engine path and on resumption too, so no
    ///     session this package builds can collide with a built-in.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildEngineSessionConfig_BuiltInToolName_Throws()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("grep") };

        // Act / Assert
        Assert.Throws<ArgumentException>(
            () => CopilotAgentFactory.BuildEngineSessionConfig(tools, instructions: null, model: null));
        Assert.Throws<ArgumentException>(
            () => CopilotAgentFactory.BuildResumeSessionConfig(tools, instructions: null, onPermissionRequest: null));
    }

    /// <summary>
    ///     Proves every session's permission mode is pinned to Manual, so every request reaches the
    ///     permission handler instead of being approved by the runtime without asking it.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_PermissionMode_IsPinnedToManual()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        // Act
        var created = CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null);
        var resumed = CopilotAgentFactory.BuildResumeSessionConfig(tools, instructions: null, onPermissionRequest: null);
        var engine = CopilotAgentFactory.BuildEngineSessionConfig([], instructions: null, model: null);

        // Assert
        Assert.Equal(PermissionMode.Manual, created.Permissions.Mode);
        Assert.Equal(PermissionMode.Manual, resumed.Permissions.Mode);
        Assert.Equal(PermissionMode.Manual, engine.Permissions.Mode);
    }

    /// <summary>
    ///     Proves the runtime's image generation capability is switched off: a confined agent receives
    ///     only what its host attached.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_ImageGeneration_IsDisabled()
    {
        // Arrange
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        // Act
        var config = CopilotAgentFactory.BuildSessionConfig(tools, instructions: null, onPermissionRequest: null);

        // Assert
        Assert.False(config.Tools.ImageGeneration!.Enabled);
    }

    /// <summary>
    ///     Proves a selection names the model and sets the chosen effort and tier on the session's
    ///     inference options, by the identifiers the catalog published.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_Selection_SetsModelEffortAndTier()
    {
        // Arrange: a selection whose choices differ in case from the catalog's identifiers
        var selection = CopilotModelCatalogTests.Selection(effort: "HIGH", tier: "Long_Context");

        // Act
        var config = CopilotAgentFactory.BuildSessionConfig([MakeTool("doc_read")], null, null, selection: selection);

        // Assert
        Assert.Equal("claude-haiku-5.5", config.Model);
        Assert.Equal("high", config.Inference?.ReasoningEffort);
        Assert.Equal(new ContextTier("long_context"), config.Inference?.ContextTier);
    }

    /// <summary>
    ///     Proves a selection that chose no effort or tier leaves the inference options untouched, so
    ///     the runtime's own defaults apply.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_BuildSessionConfig_SelectionWithoutChoices_LeavesInferenceUntouched()
    {
        // Arrange
        var selection = CopilotModelCatalogTests.Selection();

        // Act
        var config = CopilotAgentFactory.BuildSessionConfig([MakeTool("doc_read")], null, null, selection: selection);

        // Assert: the model is named, and neither inference option is set
        Assert.Equal("claude-haiku-5.5", config.Model);
        Assert.Null(config.Inference?.ReasoningEffort);
        Assert.Null(config.Inference?.ContextTier);
    }

    /// <summary>
    ///     Proves a selection from the catalog carries the catalog's capabilities into the session's
    ///     inference options on create, resume and the engine path alike (#49): tool calling, vision and
    ///     reasoning effort the model has, and its maximum output tokens. The runtime deep-merges them
    ///     over its own, so a runtime whose own model list failed does not fall back to defaults.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_Selection_CarriesTheCatalogCapabilities_OnEveryPath()
    {
        // Arrange
        var selection = CopilotModelCatalogTests.Selection();

        // Act
        var create = CopilotAgentFactory.BuildSessionConfig([MakeTool("doc_read")], null, null, selection: selection);
        var resume = CopilotAgentFactory.BuildResumeSessionConfig([MakeTool("doc_read")], null, null, selection: selection);
        var engine = CopilotAgentFactory.BuildEngineSessionConfig([], null, model: null, selection: selection);

        // Assert
        Assert.All(
            new SessionOptionsBase[] { create, resume, engine },
            config =>
            {
                var capabilities = config.Inference.Capabilities!;
                Assert.True(capabilities.Supports!.ToolCalls);
                Assert.True(capabilities.Supports.Vision);
                Assert.True(capabilities.Supports.ReasoningEffort);
                Assert.Equal(128_000, capabilities.Limits!.MaxOutputTokens);
            });
    }

    /// <summary>
    ///     Proves the context window and the prompt limit are deliberately not copied: both depend on the
    ///     context tier the session runs on, and a wrong value would be worse than the runtime's default.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_Selection_DoesNotCopyTheContextWindowOrThePromptLimit()
    {
        // Arrange: the fixture's catalog entry states both (1,000,000 window, 936,000 prompt)
        var selection = CopilotModelCatalogTests.Selection(window: 4000);

        // Act
        var config = CopilotAgentFactory.BuildEngineSessionConfig([], null, model: null, selection: selection);

        // Assert
        Assert.Null(config.Inference.Capabilities!.Limits!.MaxContextWindowTokens);
        Assert.Null(config.Inference.Capabilities.Limits.MaxPromptTokens);
    }

    /// <summary>
    ///     Proves the catalog's vision limits are copied, and the image count, size and media types
    ///     arrive as the catalog stated them.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_Selection_CopiesTheVisionLimits()
    {
        // Arrange: a catalog entry that states vision limits
        var model = CopilotModelCatalogTests.Haiku();
        model.Capabilities.Limits!.Vision = new ModelCapabilitiesLimitsVision
        {
            MaxPromptImages = 5,
            MaxPromptImageSize = 3_145_728,
            SupportedMediaTypes = ["image/png", "image/jpeg"],
        };
        var selection = new Core.ModelSettings("claude-haiku-5.5").Bind(CopilotModelCatalog.Map(model));

        // Act
        var config = CopilotAgentFactory.BuildSessionConfig([MakeTool("doc_read")], null, null, selection: selection);

        // Assert
        var vision = config.Inference.Capabilities!.Limits!.Vision!;
        Assert.Equal(5, vision.MaxPromptImages);
        Assert.Equal(3_145_728, vision.MaxPromptImageSize);
        Assert.Equal(["image/png", "image/jpeg"], vision.SupportedMediaTypes);
    }

    /// <summary>
    ///     Proves nothing is sent when there is no selection, and nothing is invented when the model
    ///     description states nothing: a hand-built description carries no capability, and sending
    ///     <c>false</c> for one could switch off what the runtime would have used.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_NoSelectionOrAnEmptyDescription_SendsNoCapabilities()
    {
        // Arrange
        var bare = new Core.ModelSettings("bare").Bind(
            new Core.ModelInfo { Provider = CopilotModelCatalog.ProviderId, Id = "bare", DisplayName = "bare" });

        // Act
        var none = CopilotAgentFactory.BuildSessionConfig([MakeTool("doc_read")], null, null, model: "gpt-6");
        var empty = CopilotAgentFactory.BuildSessionConfig([MakeTool("doc_read")], null, null, selection: bare);

        // Assert
        Assert.Null(none.Inference?.Capabilities);
        Assert.Null(empty.Inference?.Capabilities);
        Assert.Null(CopilotAgentFactory.CreateCapabilitiesOverride(new Core.ModelInfo
        {
            Provider = CopilotModelCatalog.ProviderId,
            Id = "bare",
            DisplayName = "bare",
        }));
    }

    /// <summary>
    ///     Proves only what the catalog states is sent: a model that does not offer vision or effort is not
    ///     sent as supporting them.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_CreateCapabilitiesOverride_SendsOnlyWhatTheCatalogStates()
    {
        // Arrange
        var model = new Core.ModelInfo
        {
            Provider = CopilotModelCatalog.ProviderId,
            Id = "plain",
            DisplayName = "plain",
            Capabilities = Core.ModelCapabilities.ToolCalls,
            MaxOutputTokens = 4096,
        };

        // Act
        var capabilities = CopilotAgentFactory.CreateCapabilitiesOverride(model)!;

        // Assert
        Assert.True(capabilities.Supports!.ToolCalls);
        Assert.Null(capabilities.Supports.Vision);
        Assert.Null(capabilities.Supports.ReasoningEffort);
        Assert.Equal(4096, capabilities.Limits!.MaxOutputTokens);
        Assert.Null(capabilities.Limits.Vision);
    }

    /// <summary>
    ///     Proves a resumed session and an engine session are configured with the same selection as a
    ///     created one, so the settings hold for the life of the conversation.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_ResumeAndEnginePaths_CarryTheSameSelection()
    {
        // Arrange
        var selection = CopilotModelCatalogTests.Selection(effort: "low", tier: "default");

        // Act
        var resume = CopilotAgentFactory.BuildResumeSessionConfig([MakeTool("doc_read")], null, null, selection: selection);
        var engine = CopilotAgentFactory.BuildEngineSessionConfig([], null, model: null, selection: selection);

        // Assert
        Assert.All(
            new SessionOptionsBase[] { resume, engine },
            config =>
            {
                Assert.Equal("claude-haiku-5.5", config.Model);
                Assert.Equal("low", config.Inference?.ReasoningEffort);
                Assert.Equal(ContextTier.Default, config.Inference?.ContextTier);
            });
    }

    /// <summary>
    ///     Proves a model named twice, or a selection of another provider's model, is refused.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_Create_ConflictingOrForeignSelection_Throws()
    {
        // Arrange
        var runtime = RuntimeThatCannotStart();
        var selection = CopilotModelCatalogTests.Selection();
        var foreign = new Core.ModelSettings("qwen3")
            .Bind(new Core.ModelInfo { Provider = "ollama", Id = "qwen3", DisplayName = "qwen3" });
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        // Act / Assert
        var both = Assert.Throws<ArgumentException>(
            () => CopilotAgentFactory.Create(runtime, tools, model: "gpt-6", selection: selection));
        var other = Assert.Throws<ArgumentException>(
            () => CopilotAgentFactory.Create(runtime, tools, selection: foreign));
        Assert.Contains("not both", both.Message, StringComparison.Ordinal);
        Assert.Contains("provider 'ollama'", other.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a selection carrying a context window is refused by the plain agent, which accounts
    ///     its sessions against no window, rather than the window being silently dropped.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_Create_SelectionWithAWindow_Throws()
    {
        // Arrange: a window the catalog validated, so only this path can refuse it
        var runtime = RuntimeThatCannotStart();
        var selection = CopilotModelCatalogTests.Selection(window: 4000);
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        // Act
        var failure = Assert.Throws<ArgumentException>(
            () => CopilotAgentFactory.Create(runtime, tools, selection: selection));

        // Assert: the setting is named, with the reason and the path that applies it
        Assert.Equal("selection", failure.ParamName);
        Assert.Contains("ContextWindowTokens cannot be applied here", failure.Message, StringComparison.Ordinal);
        Assert.Contains("CopilotProviderSessionFactory", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a selection carrying an output limit — which only a hand-built Copilot model
    ///     description can grant — is refused, because the runtime takes no output limit.
    /// </summary>
    [Fact]
    public void CopilotAgentFactory_Create_SelectionWithAnOutputLimit_Throws()
    {
        // Arrange
        var runtime = RuntimeThatCannotStart();
        var selection = HandBuiltSelectionWithAnOutputLimit();
        var tools = new List<AIFunction> { MakeTool("doc_read") };

        // Act
        var failure = Assert.Throws<ArgumentException>(
            () => CopilotAgentFactory.Create(runtime, tools, selection: selection));

        // Assert
        Assert.Equal("selection", failure.ParamName);
        Assert.Contains("MaxOutputTokens cannot be applied on Copilot", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Builds a selection of a hand-built Copilot model description that grants an output limit,
    ///     which the Copilot catalog never does.
    /// </summary>
    /// <returns>The validated selection, carrying a 1,000-token output limit.</returns>
    internal static Core.ModelSelection HandBuiltSelectionWithAnOutputLimit() =>
        new Core.ModelSettings("hand-built") { MaxOutputTokens = 1000 }.Bind(new Core.ModelInfo
        {
            Provider = CopilotModelCatalog.ProviderId,
            Id = "hand-built",
            DisplayName = "Hand built",
            Capabilities = Core.ModelCapabilities.ToolCalls,
            Adjustments = Core.ModelAdjustments.MaxOutputTokens,
        });

    /// <summary>
    ///     Proves an agent never starts its runtime again once the host has disposed it. The SDK
    ///     restarts a disposed client on demand, so a run that reached the client would bring a
    ///     runtime the host had stopped back to life. A run without a conversation, the first run of a
    ///     conversation and a run that resumes one must each fail with the runtime's disposal instead.
    /// </summary>
    [Fact]
    public async Task CopilotAgentFactory_Create_RuntimeDisposedAfterCreation_RunsFailWithoutStartingTheRuntime()
    {
        // Arrange: an agent on a runtime whose client can never start, so an attempt to start it
        // would fail as a start failure rather than as the runtime's disposal
        var runtime = RuntimeThatCannotStart();
        var agent = CopilotAgentFactory.Create(runtime, [MakeTool("doc_read")]);
        var conversation = await agent.CreateSessionAsync(TestContext.Current.CancellationToken);
        var resumable = (CopilotAgentSession)await agent.CreateSessionAsync(TestContext.Current.CancellationToken);
        resumable.SessionId = "session-1";
        await runtime.DisposeAsync();

        // Act
        var oneOff = await Assert.ThrowsAsync<ObjectDisposedException>(
            () => agent.RunAsync("q", cancellationToken: TestContext.Current.CancellationToken));
        var first = await Assert.ThrowsAsync<ObjectDisposedException>(
            () => agent.RunAsync("q", conversation, cancellationToken: TestContext.Current.CancellationToken));
        var resumed = await Assert.ThrowsAsync<ObjectDisposedException>(
            () => agent.RunAsync("q", resumable, cancellationToken: TestContext.Current.CancellationToken));

        // Assert: each run was refused by the runtime itself, before any start was attempted
        Assert.Equal(nameof(CopilotRuntime), oneOff.ObjectName);
        Assert.Equal(nameof(CopilotRuntime), first.ObjectName);
        Assert.Equal(nameof(CopilotRuntime), resumed.ObjectName);
    }

    /// <summary>
    ///     Builds a runtime over a client that can never start: its runtime path names no file, so
    ///     an attempt to start it fails, spawning nothing, rather than succeeding unseen.
    /// </summary>
    /// <returns>The runtime. Nothing has been started.</returns>
    private static CopilotRuntime RuntimeThatCannotStart()
    {
        var temporary = Path.GetTempPath();
        var unique = Guid.NewGuid().ToString("N");
        return new CopilotRuntime(
            new CopilotClient(new CopilotClientOptions
            {
                Mode = CopilotClientMode.Empty,
                Runtime = RuntimeConnection.ForSpawnedStdio(
                    path: Path.Join(temporary, "agentkit-no-such-runtime-" + unique),
                    baseDirectory: Path.Join(temporary, unique)),
            }),
            Path.Join(temporary, unique));
    }

    /// <summary>
    ///     Builds a no-op tool carrying the given name.
    /// </summary>
    /// <param name="name">The tool name.</param>
    /// <returns>An <see cref="AIFunction"/> that returns a fixed string.</returns>
    private static AIFunction MakeTool(string name) =>
        AIFunctionFactory.Create(() => "ok", name);
}
