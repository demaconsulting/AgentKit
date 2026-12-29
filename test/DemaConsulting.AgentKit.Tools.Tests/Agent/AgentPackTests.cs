using DemaConsulting.AgentKit.Core;
using DemaConsulting.AgentKit.Tests.Shared;
using DemaConsulting.AgentKit.Tools.Agent;
using DemaConsulting.FileScope;
using Microsoft.Extensions.AI;

namespace DemaConsulting.AgentKit.Tools.Tests.Agent;

/// <summary>
///     Unit tests for the <see cref="AgentPack"/> class.
/// </summary>
public class AgentPackTests
{
    /// <summary>
    ///     A runner that reports a fixed answer, for scenarios where the child's answer is not the
    ///     subject.
    /// </summary>
    private static readonly Func<ChildAgentRequest, CancellationToken, Task<string?>> FixedAnswer = (_, _) => Task.FromResult<string?>("done");

    /// <summary>
    ///     Proves the pack publishes its family prefix as a constant and through the contract.
    /// </summary>
    [Fact]
    public void AgentPack_FamilyPrefix_IsPublishedAsConstantAndContract()
    {
        var pack = new AgentPack([], FixedAnswer, []);

        Assert.Equal("agent", AgentPack.FamilyPrefix);
        Assert.Equal(AgentPack.FamilyPrefix, ((IToolPack)pack).FamilyPrefix);
    }

    /// <summary>
    ///     Proves the family is gated on the host's declaration that it can start a further agent,
    ///     exactly as the image family is gated on vision.
    /// </summary>
    [Fact]
    public void AgentPack_RequiredCapabilities_IsDelegation()
    {
        Assert.Equal(HostCapabilities.Delegation, new AgentPack([], FixedAnswer, []).RequiredCapabilities);
    }

    /// <summary>
    ///     Proves the pack creates its single delegation tool.
    /// </summary>
    [Fact]
    public void AgentPack_CreateTools_RegistersTheRunTool()
    {
        // Arrange / Act: compose the family
        var tools = new AgentPack([], FixedAnswer, []).CreateTools(Policy()).ToList();

        // Assert: one tool, carrying the family prefix
        Assert.Equal([AgentRunTool.ToolName], tools.Select(tool => tool.Name));
    }

    /// <summary>
    ///     Proves a read-only path policy still publishes the delegation tool, because starting a
    ///     child agent writes no file — the policy's role here is to bound what a child may be
    ///     granted, not to permit an action this tool performs.
    /// </summary>
    [Fact]
    public void AgentPack_CreateTools_ReadOnlyPolicy_StillPublishesTheRunTool()
    {
        // Arrange: every grant is read-only, so nothing anywhere may be written
        var policy = PathPolicy.Unrestricted(Path.GetTempPath(), AccessLevel.ReadOnly);

        // Act: compose the family under that policy
        var tools = new AgentPack([], FixedAnswer, []).CreateTools(policy).ToList();

        // Assert: the delegation tool survives
        Assert.Equal([AgentRunTool.ToolName], tools.Select(tool => tool.Name));
    }

    /// <summary>
    ///     Proves the pack requires a policy to create its tools, since the policy is what a child's
    ///     grants are judged against.
    /// </summary>
    [Fact]
    public void AgentPack_CreateTools_NullPolicy_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => new AgentPack([], FixedAnswer, []).CreateTools(null!).ToList());
    }

    /// <summary>
    ///     Proves the parts a composing application supplies are mandatory.
    /// </summary>
    [Fact]
    public void AgentPack_Constructor_MissingParts_ThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new AgentPack(null!, FixedAnswer, []));
        Assert.Throws<ArgumentNullException>(() => new AgentPack([], null!, []));
        Assert.Throws<ArgumentNullException>(() => new AgentPack([], FixedAnswer, null!));
    }

    /// <summary>
    ///     Proves two profiles of one name are refused at construction, since a model selects a
    ///     profile by name and the tool would otherwise silently always choose the first.
    /// </summary>
    [Fact]
    public void AgentPack_Constructor_DuplicateProfileName_ThrowsArgumentException()
    {
        // Arrange: two registrations claiming one name
        var profiles = new[]
        {
            new AgentProfile("reviewer", "Review.", []),
            new AgentProfile("reviewer", "Review differently.", []),
        };

        // Act / Assert: refused at the line that made the mistake
        Assert.Throws<ArgumentException>(() => new AgentPack(profiles, FixedAnswer, []));
    }

    /// <summary>
    ///     Proves a null profile or a null child pack is refused at construction.
    /// </summary>
    [Fact]
    public void AgentPack_Constructor_NullEntries_ThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new AgentPack([null!], FixedAnswer, []));
        Assert.Throws<ArgumentException>(() => new AgentPack([], FixedAnswer, [null!]));
    }

    /// <summary>
    ///     Proves the agent pack cannot be listed among the packs a child draws on, because the
    ///     family adds itself to every child composition one level deeper and listing it too would
    ///     publish the prefix twice.
    /// </summary>
    [Fact]
    public void AgentPack_Constructor_AgentPackAsChildPack_ThrowsArgumentException()
    {
        // Arrange: a pack a careless application might try to pass through to its children
        var inner = new AgentPack([], FixedAnswer, []);

        // Act / Assert: refused, naming why
        var exception = Assert.Throws<ArgumentException>(
            () => new AgentPack([], FixedAnswer, [inner]));
        Assert.Contains(AgentRunTool.ToolName, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves two child packs claiming one family prefix are refused when the application
    ///     registers them, rather than the first time a model happens to delegate.
    /// </summary>
    [Fact]
    public void AgentPack_Constructor_DuplicateChildPackPrefix_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(
            () => new AgentPack(
                [],
                FixedAnswer,
                [new StubToolPack("notes", "read"), new StubToolPack("notes", "write")]));
    }

    /// <summary>
    ///     Proves a profile naming a tool the application never attached does not conjure it: the
    ///     child receives only the names that were both declared and published.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ProfileNamingAnUnattachedTool_DoesNotConjureIt()
    {
        // Arrange: a profile asking for tools no attached pack publishes
        var profile = new AgentProfile(
            "worker",
            "You do one job.",
            ["notes_read", "shell_exec", "text_file_read"]);

        ChildAgentRequest? seen = null;
        Func<ChildAgentRequest, CancellationToken, Task<string?>> runner = (request, _) =>
        {
            seen = request;
            return Task.FromResult<string?>("done");
        };

        // Only the notes family is attached, so shell_exec and text_file_read exist nowhere.
        var tools = new AgentPack([profile], runner, [new StubToolPack("notes", "read", "write")])
            .CreateTools(Policy())
            .ToList();

        // Act: delegate
        await tools[0].InvokeAsync(
            new AIFunctionArguments { ["profile"] = "worker", ["task"] = "Do it." },
            TestContext.Current.CancellationToken);

        // Assert: the child got the one tool that really exists, and neither of the other two
        Assert.NotNull(seen);
        Assert.Equal(["notes_read"], seen.Tools.Select(tool => tool.Name));
    }

    /// <summary>
    ///     Proves a child's tools are the intersection of the profile's declared names and what the
    ///     application attached, so a profile narrows a child's reach and never widens it.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ChildTools_AreASubsetOfWhatWasAttached()
    {
        // Arrange: a family of three tools attached, a profile admitting two of them
        var profile = new AgentProfile("reviewer", "You review.", ["notes_read", "notes_search"]);

        ChildAgentRequest? seen = null;
        Func<ChildAgentRequest, CancellationToken, Task<string?>> runner = (request, _) =>
        {
            seen = request;
            return Task.FromResult<string?>("done");
        };

        var pack = new StubToolPack("notes", "read", "search", "write");
        var tools = new AgentPack([profile], runner, [pack]).CreateTools(Policy()).ToList();

        // Act: delegate
        await tools[0].InvokeAsync(
            new AIFunctionArguments { ["profile"] = "reviewer", ["task"] = "Review it." },
            TestContext.Current.CancellationToken);

        // Assert: exactly the two admitted tools, in composition order, and not the write tool
        Assert.NotNull(seen);
        Assert.Equal(["notes_read", "notes_search"], seen.Tools.Select(tool => tool.Name));
        Assert.DoesNotContain(seen.Tools, tool => tool.Name == "notes_write");
    }

    /// <summary>
    ///     Proves a child's tools are created afresh for the child rather than being the parent's
    ///     own tools handed down, which is the property that keeps any per-composition state a
    ///     family holds from being shared between an agent and its children.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ChildTools_AreComposedAfreshPerRun()
    {
        // Arrange: one registered pack, and a runner that keeps each child's tool instances
        var profile = new AgentProfile("worker", "You work.", ["notes_read"]);

        var handedOut = new List<AIFunction>();
        Func<ChildAgentRequest, CancellationToken, Task<string?>> runner = (request, _) =>
        {
            handedOut.Add(request.Tools[0]);
            return Task.FromResult<string?>("done");
        };

        var pack = new StubToolPack("notes", "read");
        var parentTools = new AgentPack([profile], runner, [pack]).CreateTools(Policy()).ToList();

        // Act: delegate twice
        for (var run = 0; run < 2; run++)
        {
            await parentTools[0].InvokeAsync(
                new AIFunctionArguments { ["profile"] = "worker", ["task"] = "Do it." },
                TestContext.Current.CancellationToken);
        }

        // Assert: two separate compositions, neither of them the parent's
        Assert.Equal(2, pack.Policies.Count);
        Assert.NotSame(handedOut[0], handedOut[1]);
    }

    /// <summary>
    ///     Proves a profile whose grants reach a location the composition cannot reach is refused at
    ///     composition, so delegation is never a route by which an agent acquires reach its operator
    ///     did not give it.
    /// </summary>
    [Fact]
    public void AgentPack_CreateTools_ProfileGrantingAnUnreachableLocation_Throws()
    {
        // Arrange: a parent confined to one directory, and a profile pointing somewhere else
        using var workspace = new TemporaryDirectory();
        using var elsewhere = new TemporaryDirectory();

        var policy = new PathPolicy(workspace.Path, [PathRule.ReadWrite(workspace.Path)]);
        var profile = new AgentProfile(
            "wanderer",
            "You work elsewhere.",
            [],
            grants: [PathRule.ReadOnly(elsewhere.Path)]);

        // Act / Assert: the configuration error is reported to the developer who wrote it
        var exception = Assert.Throws<InvalidOperationException>(
            () => new AgentPack([profile], FixedAnswer, []).CreateTools(policy).ToList());
        Assert.Contains("may only narrow", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a profile asking to write where its parent may only read is refused, since an
    ///     access level is part of a grant's width.
    /// </summary>
    [Fact]
    public void AgentPack_CreateTools_ProfileRaisingTheAccessLevel_Throws()
    {
        // Arrange: a read-only parent and a profile wanting to write the same location
        using var workspace = new TemporaryDirectory();

        var policy = new PathPolicy(workspace.Path, [PathRule.ReadOnly(workspace.Path)]);
        var profile = new AgentProfile(
            "editor",
            "You edit.",
            [],
            grants: [PathRule.ReadWrite(workspace.Path)]);

        // Act / Assert: a write is wider than a read over the same ground
        Assert.Throws<InvalidOperationException>(
            () => new AgentPack([profile], FixedAnswer, []).CreateTools(policy).ToList());
    }

    /// <summary>
    ///     Proves a profile asking to follow links is refused when its parent is confined, since
    ///     following links is the loosest level and a child may only be as strict as its parent or
    ///     stricter. This is the successor of the old "unrestricted reach" refusal: a profile can no
    ///     longer state an unrestricted grant, and the way to ask for the whole machine's reach is a
    ///     looser security level.
    /// </summary>
    [Fact]
    public void AgentPack_CreateTools_BlockParentWithFollowProfile_Throws()
    {
        // Arrange: a confined parent and a profile wanting to follow links anywhere
        using var workspace = new TemporaryDirectory();

        var policy = new PathPolicy(workspace.Path, [PathRule.ReadWrite(workspace.Path)]);
        var profile = new AgentProfile(
            "wanderer",
            "You roam.",
            [],
            security: new PathSecurity { LinkMode = LinkMode.Follow });

        // Act / Assert: refused, naming the grants and the security level
        var exception = Assert.Throws<InvalidOperationException>(
            () => new AgentPack([profile], FixedAnswer, []).CreateTools(policy).ToList());
        Assert.Contains("security level", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a profile asking for a looser level than a blocking parent is refused: a child that
    ///     followed links to another granted location would reach what its parent could not.
    /// </summary>
    [Fact]
    public void AgentPack_CreateTools_BlockParentWithWithinProfile_Throws()
    {
        // Arrange: a parent at the default level and a profile loosening it to level 2
        using var workspace = new TemporaryDirectory();

        var policy = new PathPolicy(workspace.Path, [PathRule.ReadWrite(workspace.Path)]);
        var profile = new AgentProfile(
            "linker",
            "You follow links.",
            [],
            security: new PathSecurity { LinkMode = LinkMode.Within });

        // Act / Assert: refused at composition
        Assert.Throws<InvalidOperationException>(
            () => new AgentPack([profile], FixedAnswer, []).CreateTools(policy).ToList());
    }

    /// <summary>
    ///     Proves a profile stating no security level reads under its parent's level, so a child is
    ///     never looser than its parent by omission.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ProfileWithoutSecurity_InheritsTheParentSecurity()
    {
        // Arrange: a level-2 parent, one profile stating no grants and one narrowing the grants
        using var workspace = new TemporaryDirectory();
        var inner = Directory.CreateDirectory(Path.Join(workspace.Path, "notes")).FullName;

        var policy = new PathPolicy(
            workspace.Path,
            [PathRule.ReadWrite(workspace.Path)],
            ToolLimits.Default,
            new PathSecurity { LinkMode = LinkMode.Within });
        var plain = new AgentProfile("plain", "You work.", ["notes_read"]);
        var narrowed = new AgentProfile("narrowed", "You read notes.", ["notes_read"], [PathRule.ReadOnly(inner)]);

        // Act: compose a child of each
        var plainPolicy = await ChildPolicy(policy, plain);
        var narrowedPolicy = await ChildPolicy(policy, narrowed);

        // Assert: both children read under the parent's level
        Assert.Same(policy, plainPolicy);
        Assert.Equal(LinkMode.Within, narrowedPolicy.Security.LinkMode);
        Assert.Equal(policy.Security, narrowedPolicy.Security);
    }

    /// <summary>
    ///     Proves a profile may be stricter than its parent: a level-2 parent delegating to a
    ///     blocking profile yields a child at level 3 that keeps the parent's grants.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_WithinParentWithBlockProfile_ChildBlocksOverTheParentGrants()
    {
        // Arrange: a level-2 parent and a profile that states only the stricter level
        using var workspace = new TemporaryDirectory();

        var policy = new PathPolicy(
            workspace.Path,
            [PathRule.ReadWrite(workspace.Path)],
            ToolLimits.Default,
            new PathSecurity { LinkMode = LinkMode.Within });
        var profile = new AgentProfile(
            "strict",
            "You work without links.",
            ["notes_read"],
            security: new PathSecurity { LinkMode = LinkMode.Block });

        // Act: compose a child
        var childPolicy = await ChildPolicy(policy, profile);

        // Assert: the stricter level, over the parent's own grants and anchor
        Assert.NotSame(policy, childPolicy);
        Assert.Equal(LinkMode.Block, childPolicy.Security.LinkMode);
        Assert.Equal(policy.WorkingDirectory, childPolicy.WorkingDirectory);
        var grant = Assert.Single(childPolicy.Grants);
        Assert.Equal(AccessLevel.ReadWrite, grant.Access);
        Assert.True(childPolicy.TryResolveRead(Path.Join(workspace.Path, "note.txt"), out _, out _));
    }

    /// <summary>
    ///     Proves allowing hard links is a looseness: a child may drop it, and may not add it.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_AllowHardLinks_IsStricterOnly()
    {
        // Arrange: a parent that allows hard links, a parent that does not, and one profile that
        // states each choice
        using var workspace = new TemporaryDirectory();
        var allowing = new PathPolicy(
            workspace.Path,
            [PathRule.ReadWrite(workspace.Path)],
            ToolLimits.Default,
            new PathSecurity { AllowHardLinks = true });
        var forbidding = new PathPolicy(workspace.Path, [PathRule.ReadWrite(workspace.Path)]);
        var dropping = new AgentProfile("dropping", "You work.", ["notes_read"], security: new PathSecurity { AllowHardLinks = false });
        var adding = new AgentProfile("adding", "You work.", ["notes_read"], security: new PathSecurity { AllowHardLinks = true });

        // Act: the stricter direction composes
        var childPolicy = await ChildPolicy(allowing, dropping);

        // Assert: dropping is accepted and takes effect; adding is refused
        Assert.False(childPolicy.Security.AllowHardLinks);
        Assert.Throws<InvalidOperationException>(
            () => new AgentPack([adding], FixedAnswer, []).CreateTools(forbidding).ToList());
    }

    /// <summary>
    ///     Proves accepting reduced guarantees is a looseness: a child may drop it, and may not add it.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_AcceptReducedGuarantees_IsStricterOnly()
    {
        // Arrange: a parent that accepts reduced guarantees, a parent that does not, and one profile
        // that states each choice
        using var workspace = new TemporaryDirectory();
        var accepting = new PathPolicy(
            workspace.Path,
            [PathRule.ReadWrite(workspace.Path)],
            ToolLimits.Default,
            new PathSecurity { AcceptReducedGuarantees = true });
        var insisting = new PathPolicy(workspace.Path, [PathRule.ReadWrite(workspace.Path)]);
        var dropping = new AgentProfile("dropping", "You work.", ["notes_read"], security: new PathSecurity { AcceptReducedGuarantees = false });
        var adding = new AgentProfile("adding", "You work.", ["notes_read"], security: new PathSecurity { AcceptReducedGuarantees = true });

        // Act: the stricter direction composes
        var childPolicy = await ChildPolicy(accepting, dropping);

        // Assert: dropping is accepted and takes effect; adding is refused
        Assert.False(childPolicy.Security.AcceptReducedGuarantees);
        Assert.Throws<InvalidOperationException>(
            () => new AgentPack([adding], FixedAnswer, []).CreateTools(insisting).ToList());
    }

    /// <summary>
    ///     Proves a level-1 parent, which has no roots, refuses a profile that states grants without
    ///     a stricter level, since grants stated over a policy that follows links would be a rooted
    ///     policy that still follows links.
    /// </summary>
    [Fact]
    public void AgentPack_CreateTools_FollowParentWithGrantsAndNoSecurity_Throws()
    {
        // Arrange: a level-1 parent and a profile stating grants only
        using var workspace = new TemporaryDirectory();

        var policy = PathPolicy.Unrestricted(workspace.Path, AccessLevel.ReadWrite);
        var profile = new AgentProfile(
            "confined",
            "You work in the workspace.",
            [],
            grants: [PathRule.ReadOnly(workspace.Path)]);

        // Act / Assert: refused at composition
        var exception = Assert.Throws<InvalidOperationException>(
            () => new AgentPack([profile], FixedAnswer, []).CreateTools(policy).ToList());
        Assert.Contains("may only narrow", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a level-1 parent refuses a profile that states grants together with the same
    ///     following level, for the same reason.
    /// </summary>
    [Fact]
    public void AgentPack_CreateTools_FollowParentWithGrantsAndFollowSecurity_Throws()
    {
        // Arrange: a level-1 parent and a profile stating grants at level 1
        using var workspace = new TemporaryDirectory();

        var policy = PathPolicy.Unrestricted(workspace.Path, AccessLevel.ReadWrite);
        var profile = new AgentProfile(
            "confined",
            "You work in the workspace.",
            [],
            grants: [PathRule.ReadOnly(workspace.Path)],
            security: new PathSecurity { LinkMode = LinkMode.Follow });

        // Act / Assert: refused at composition
        Assert.Throws<InvalidOperationException>(
            () => new AgentPack([profile], FixedAnswer, []).CreateTools(policy).ToList());
    }

    /// <summary>
    ///     Proves a level-1 parent refuses a profile that states a stricter level without the grants
    ///     it is confined to, since a contained level has no roots to be contained by.
    /// </summary>
    [Fact]
    public void AgentPack_CreateTools_FollowParentWithStricterSecurityAndNoGrants_Throws()
    {
        // Arrange: a level-1 parent and a profile stating only a stricter level
        using var workspace = new TemporaryDirectory();

        var policy = PathPolicy.Unrestricted(workspace.Path, AccessLevel.ReadWrite);
        var profile = new AgentProfile(
            "strict",
            "You work.",
            [],
            security: new PathSecurity { LinkMode = LinkMode.Block });

        // Act / Assert: refused at composition
        Assert.Throws<InvalidOperationException>(
            () => new AgentPack([profile], FixedAnswer, []).CreateTools(policy).ToList());
    }

    /// <summary>
    ///     Proves a level-1 parent accepts a profile that states grants together with a stricter
    ///     level, and that the child is a rooted policy that no longer follows links.
    /// </summary>
    /// <param name="mode">The stricter link mode the profile states.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(LinkMode.Block)]
    [InlineData(LinkMode.Within)]
    public async Task AgentPack_CreateTools_FollowParentWithGrantsAndStricterSecurity_ChildIsRooted(LinkMode mode)
    {
        // Arrange: a level-1 parent and a profile confined to one directory at a stricter level
        using var workspace = new TemporaryDirectory();
        var inner = Directory.CreateDirectory(Path.Join(workspace.Path, "notes")).FullName;

        var policy = PathPolicy.Unrestricted(workspace.Path, AccessLevel.ReadWrite);
        var profile = new AgentProfile(
            "confined",
            "You read notes.",
            ["notes_read"],
            [PathRule.ReadOnly(inner)],
            security: new PathSecurity { LinkMode = mode });

        // Act: compose a child
        var childPolicy = await ChildPolicy(policy, profile);

        // Assert: rooted at the stated grant, at the stated level, and not reaching elsewhere
        Assert.Equal(mode, childPolicy.Security.LinkMode);
        Assert.Equal(AccessLevel.ReadOnly, Assert.Single(childPolicy.Grants).Access);
        Assert.True(childPolicy.TryResolveRead(Path.Join(inner, "note.txt"), out _, out _));
        Assert.False(childPolicy.TryResolveRead(Path.Join(workspace.Path, "outside.txt"), out _, out _));
    }

    /// <summary>
    ///     Proves a profile that drops, or re-cases, an exclusion its parent imposes does not widen
    ///     the child: the parent's own deny patterns keep withholding the file whatever the profile's
    ///     grant states, so the child never reads what the parent may not. (Patterns ignore case, so
    ///     the re-cased exclusion cannot replace the parent's on any platform.)
    /// </summary>
    /// <param name="otherCase">Whether the profile's grant states the exclusion in another case.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AgentPack_CreateTools_ProfileDroppingOrChangingTheCaseOfAParentExclusion_StillWithheld(bool otherCase)
    {
        // Arrange: a parent that excludes a directory, and a profile over the same root that does not
        // (or states it in another case)
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/secret/key.txt", "secret-content");
        scratch.WriteText("a/open.txt", "open-content");
        var policy = new PathPolicy(
            scratch.PathOf("a"),
            [PathRule.ReadWrite(scratch.PathOf("a"), ["secret"])]);
        var profile = new AgentProfile(
            "worker",
            "You work.",
            ["notes_read"],
            [PathRule.ReadWrite(scratch.PathOf("a"), otherCase ? ["SECRET"] : null)]);

        // Act: compose a child and read through its policy
        var childPolicy = await ChildPolicy(policy, profile);
        using var access = childPolicy.Open();

        // Assert: composition is accepted, the withheld folder stays withheld, an ordinary file is read
        Assert.False(access.TryOpenRead("secret/key.txt", out _, out var refusal));
        Assert.Contains("protected pattern", refusal.Message, StringComparison.Ordinal);
        Assert.True(access.TryOpenRead("open.txt", out var file, out _));
        file.Dispose();
    }

    /// <summary>
    ///     Proves a profile whose grant location exists and leads outside its parent through a link is
    ///     refused at composition, at levels 3 and 2, so the configuration mistake is reported where it
    ///     was made rather than being silently inert.
    /// </summary>
    /// <param name="mode">The parent's link mode.</param>
    [Theory]
    [InlineData(LinkMode.Block)]
    [InlineData(LinkMode.Within)]
    public void AgentPack_CreateTools_ProfileGrantOverLinkLeadingOutsideTheParent_Throws(LinkMode mode)
    {
        // Arrange: a parent over a, and a profile whose grant is a link inside a that leads to c
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("c/secret.txt", "outside-content");
        var link = LinkFixture.CreateFolderLink(scratch, "a/out", "c");
        var policy = new PathPolicy(
            scratch.PathOf("a"),
            [PathRule.ReadOnly(scratch.PathOf("a"))],
            ToolLimits.Default,
            new PathSecurity { LinkMode = mode });
        var profile = new AgentProfile("linked", "You read.", [], [PathRule.ReadOnly(link)]);

        // Act / Assert: the lexical position inside the parent does not hide where the link leads
        var exception = Assert.Throws<InvalidOperationException>(
            () => new AgentPack([profile], FixedAnswer, []).CreateTools(policy).ToList());
        Assert.Contains("may only narrow", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a grant location that becomes a link leading outside the parent after composition is
    ///     refused on each read, so the parent's own check, and not the composition-time probe, is what
    ///     bounds the child.
    /// </summary>
    /// <param name="mode">The parent's link mode.</param>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Theory]
    [InlineData(LinkMode.Block)]
    [InlineData(LinkMode.Within)]
    public async Task AgentPack_Child_GrantRootLinkedOutsideTheParentAfterComposition_ReadIsRefused(LinkMode mode)
    {
        // Arrange: a profile whose grant location does not exist yet, so composition accepts it
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("c/secret.txt", "outside-content");
        var policy = new PathPolicy(
            scratch.PathOf("a"),
            [PathRule.ReadOnly(scratch.PathOf("a"))],
            ToolLimits.Default,
            new PathSecurity { LinkMode = mode });
        var profile = new AgentProfile("linked", "You read.", ["notes_read"], [PathRule.ReadOnly(scratch.PathOf("a/notes"))]);
        var pack = new StubToolPack("notes", "read");
        var tools = new AgentPack([profile], FixedAnswer, [pack]).CreateTools(policy).ToList();

        // Act: the location becomes a link to an ungranted folder, and a child is composed
        LinkFixture.CreateFolderLink(scratch, "a/notes", "c");
        await Delegate(tools[0], profile.Name);
        using var access = Assert.Single(pack.Policies).Open();

        // Assert: the child cannot read the file the link leads to
        Assert.False(access.TryOpenRead(scratch.PathOf("a/notes/secret.txt"), out _, out var refusal));
        Assert.Equal(DenialReason.PathNotPermitted, refusal.Reason);
    }

    /// <summary>
    ///     Proves a genuinely narrower profile is accepted and that the child is composed against
    ///     the narrowed policy, so narrowing remains expressible and actually reaches the child.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ProfileNarrowingTheGrants_IsAcceptedAndReachesTheChild()
    {
        // Arrange: a parent over a workspace, and a profile confined to a directory inside it and
        // downgraded to read-only
        using var workspace = new TemporaryDirectory();
        var inner = Directory.CreateDirectory(Path.Join(workspace.Path, "notes")).FullName;

        var policy = new PathPolicy(workspace.Path, [PathRule.ReadWrite(workspace.Path)]);
        var profile = new AgentProfile("reader", "You read notes.", ["notes_read"], [PathRule.ReadOnly(inner)]);

        var pack = new StubToolPack("notes", "read");
        var tools = new AgentPack([profile], FixedAnswer, [pack]).CreateTools(policy).ToList();

        // Act: compose a child
        await tools[0].InvokeAsync(
            new AIFunctionArguments { ["profile"] = "reader", ["task"] = "Read it." },
            TestContext.Current.CancellationToken);

        // Assert: accepted, and the child's tools were built against the narrowed policy
        Assert.Single(tools);
        var childPolicy = Assert.Single(pack.Policies);
        Assert.NotSame(policy, childPolicy);
        Assert.Equal(AccessLevel.ReadOnly, Assert.Single(childPolicy.Grants).Access);
        Assert.Equal(policy.WorkingDirectory, childPolicy.WorkingDirectory);
    }

    /// <summary>
    ///     Proves a profile that states no grants leaves the child observing its parent's policy
    ///     unchanged, which is the common case.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ProfileWithoutGrants_InheritsTheParentPolicy()
    {
        // Arrange: a parent policy and a profile that narrows nothing
        var policy = Policy();
        var profile = new AgentProfile("worker", "You work.", ["notes_read"]);
        var pack = new StubToolPack("notes", "read");
        var tools = new AgentPack([profile], FixedAnswer, [pack]).CreateTools(policy).ToList();

        // Act: compose a child
        await tools[0].InvokeAsync(
            new AIFunctionArguments { ["profile"] = "worker", ["task"] = "Do it." },
            TestContext.Current.CancellationToken);

        // Assert: the child was composed against the parent's own policy
        Assert.Same(policy, Assert.Single(pack.Policies));
    }

    /// <summary>
    ///     Proves delegating to the narrowest of several registered profiles succeeds even though a
    ///     sibling profile states grants the child's own policy no longer covers, and that the child
    ///     cannot reach the sibling's wider location. A sibling a child cannot reach is not a
    ///     configuration error; it is simply a profile that child cannot delegate to.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_DelegatingToTheNarrowerOfTwoProfiles_Succeeds()
    {
        // Arrange: a parent holding the whole workspace read-write, a reviewer confined read-only to
        // a directory inside it, and an editor stating the parent's own full grant
        using var workspace = new TemporaryDirectory();
        var inner = Directory.CreateDirectory(Path.Join(workspace.Path, "notes")).FullName;

        var policy = new PathPolicy(workspace.Path, [PathRule.ReadWrite(workspace.Path)]);
        var reviewer = new AgentProfile("reviewer", "You review notes.", ["notes_read"], [PathRule.ReadOnly(inner)]);
        var editor = new AgentProfile("editor", "You edit the workspace.", ["notes_write"], [PathRule.ReadWrite(workspace.Path)]);

        var pack = new StubToolPack("notes", "read", "write");
        var tools = new AgentPack([reviewer, editor], FixedAnswer, [pack]).CreateTools(policy).ToList();

        // Act: delegate to the narrower profile
        var result = await tools[0].InvokeAsync(
            new AIFunctionArguments { ["profile"] = "reviewer", ["task"] = "Read the notes." },
            TestContext.Current.CancellationToken);

        // Assert: the run completed rather than throwing over the sibling's wider grant
        Assert.NotNull(result);

        // Assert: the child was composed against the narrowed policy and cannot reach the editor's
        // location outside it
        var childPolicy = Assert.Single(pack.Policies);
        Assert.Equal(AccessLevel.ReadOnly, Assert.Single(childPolicy.Grants).Access);
        Assert.True(childPolicy.TryResolveRead(Path.Join(inner, "note.txt"), out _, out _));
        Assert.False(childPolicy.TryResolveRead(Path.Join(workspace.Path, "outside.txt"), out _, out _));
    }

    /// <summary>
    ///     Proves a child whose profile admits delegation can compose a grandchild without the same
    ///     sibling-profile failure reappearing one level down.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_GrandchildDelegation_Succeeds()
    {
        // Arrange: a reviewer that may itself delegate, alongside a wider editor sibling
        using var workspace = new TemporaryDirectory();
        var inner = Directory.CreateDirectory(Path.Join(workspace.Path, "notes")).FullName;

        var policy = new PathPolicy(workspace.Path, [PathRule.ReadWrite(workspace.Path)]);
        var reviewer = new AgentProfile(
            "reviewer",
            "You review notes and may delegate.",
            ["notes_read", AgentRunTool.ToolName],
            [PathRule.ReadOnly(inner)]);
        var editor = new AgentProfile("editor", "You edit the workspace.", ["notes_write"], [PathRule.ReadWrite(workspace.Path)]);

        var children = new List<ChildAgentRequest>();
        Func<ChildAgentRequest, CancellationToken, Task<string?>> runner = (request, _) =>
        {
            children.Add(request);
            return Task.FromResult<string?>("done");
        };

        var pack = new StubToolPack("notes", "read", "write");
        var tools = new AgentPack([reviewer, editor], runner, [pack]).CreateTools(policy).ToList();

        // Act: delegate, then have the child delegate in turn
        await tools[0].InvokeAsync(
            new AIFunctionArguments { ["profile"] = "reviewer", ["task"] = "Read the notes." },
            TestContext.Current.CancellationToken);

        var childRunTool = Assert.Single(children[0].Tools, tool => tool.Name == AgentRunTool.ToolName);
        var result = await childRunTool.InvokeAsync(
            new AIFunctionArguments { ["profile"] = "reviewer", ["task"] = "Read them again." },
            TestContext.Current.CancellationToken);

        // Assert: a grandchild was composed at the greater depth, on the same narrowed policy
        Assert.NotNull(result);
        Assert.Equal(2, children.Count);
        Assert.Equal(2, children[1].Depth);
        Assert.Equal(2, pack.Policies.Count);
        Assert.False(pack.Policies[1].TryResolveRead(Path.Join(workspace.Path, "outside.txt"), out _, out _));
    }

    /// <summary>
    ///     Proves a child naming a sibling profile wider than its own policy composes it, and that the
    ///     result reaches no further than the child itself: the sibling's wider grant is inert because
    ///     every read and write is also decided by the child's policy.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ChildNamingAWiderSiblingProfile_ReachesOnlyWhatTheChildDoes()
    {
        // Arrange: as above, a narrow reviewer that may delegate and a wider editor
        using var scratch = ScratchDirectory.Create("agentkit-");
        scratch.WriteText("a/notes/note.txt", "note-content");
        scratch.WriteText("a/outside.txt", "outside-content");
        var inner = scratch.PathOf("a/notes");

        var policy = new PathPolicy(scratch.PathOf("a"), [PathRule.ReadWrite(scratch.PathOf("a"))]);
        var reviewer = new AgentProfile(
            "reviewer",
            "You review notes and may delegate.",
            ["notes_read", AgentRunTool.ToolName],
            [PathRule.ReadOnly(inner)]);
        var editor = new AgentProfile("editor", "You edit the workspace.", ["notes_read"], [PathRule.ReadWrite(scratch.PathOf("a"))]);

        ChildAgentRequest? child = null;
        Func<ChildAgentRequest, CancellationToken, Task<string?>> runner = (request, _) =>
        {
            child ??= request;
            return Task.FromResult<string?>("done");
        };

        var pack = new StubToolPack("notes", "read");
        var tools = new AgentPack([reviewer, editor], runner, [pack]).CreateTools(policy).ToList();
        await Delegate(tools[0], "reviewer");

        // Act: the child delegates to the editor
        Assert.NotNull(child);
        await Delegate(Assert.Single(child.Tools, tool => tool.Name == AgentRunTool.ToolName), "editor");
        var editorPolicy = pack.Policies[1];
        using var access = editorPolicy.Open();

        // Assert: the editor's workspace-wide read-write grant yields the reviewer's reach only
        Assert.False(editorPolicy.AnyLocationIsWritable);
        Assert.False(editorPolicy.TryResolveWrite(Path.Join(inner, "note.txt"), out _, out _));
        Assert.True(access.TryOpenRead(Path.Join(inner, "note.txt"), out var note, out _));
        note.Dispose();
        Assert.False(access.TryOpenRead(scratch.PathOf("a/outside.txt"), out _, out _));
    }

    /// <summary>
    ///     Proves a profile the child's own policy can no longer be narrowed by (here, one stating a
    ///     looser security level) is simply absent from the child, so a model naming it receives the
    ///     ordinary unknown-profile refusal.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ChildNamingALooserSiblingProfile_IsRefused()
    {
        // Arrange: a level-2 parent, a level-3 reviewer that may delegate, and a level-2 sibling
        using var workspace = new TemporaryDirectory();

        var policy = new PathPolicy(
            workspace.Path,
            [PathRule.ReadWrite(workspace.Path)],
            ToolLimits.Default,
            new PathSecurity { LinkMode = LinkMode.Within });
        var reviewer = new AgentProfile(
            "reviewer",
            "You review notes and may delegate.",
            ["notes_read", AgentRunTool.ToolName],
            security: new PathSecurity { LinkMode = LinkMode.Block });
        var roamer = new AgentProfile(
            "roamer",
            "You follow links.",
            ["notes_read"],
            security: new PathSecurity { LinkMode = LinkMode.Within });

        ChildAgentRequest? child = null;
        Func<ChildAgentRequest, CancellationToken, Task<string?>> runner = (request, _) =>
        {
            child ??= request;
            return Task.FromResult<string?>("done");
        };

        var tools = new AgentPack([reviewer, roamer], runner, [new StubToolPack("notes", "read")])
            .CreateTools(policy)
            .ToList();
        await Delegate(tools[0], "reviewer");

        // Act: the child names the sibling it can no longer be narrowed by
        Assert.NotNull(child);
        var result = await Assert.Single(child.Tools, tool => tool.Name == AgentRunTool.ToolName).InvokeAsync(
            new AIFunctionArguments { ["profile"] = "roamer", ["task"] = "Roam." },
            TestContext.Current.CancellationToken);

        // Assert: the ordinary unknown-profile refusal, stating which profiles exist
        var text = Assert.IsType<string>(result);
        Assert.Contains("No profile is named 'roamer'", text, StringComparison.Ordinal);
        Assert.Contains("'reviewer'", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a profile can cap a child of a level-1 policy at read-only: the child keeps the
    ///     parent's reach, follows links like its parent, and can write nowhere.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_FollowParentWithAccessReadOnly_ChildIsLevel1ReadOnly()
    {
        // Arrange: a level-1 read-write parent, a file outside its working directory, and a read-only profile
        using var workspace = new TemporaryDirectory();
        using var elsewhere = new TemporaryDirectory();
        await System.IO.File.WriteAllTextAsync(
            Path.Join(elsewhere.Path, "note.txt"),
            "note-content",
            TestContext.Current.CancellationToken);

        var policy = PathPolicy.Unrestricted(workspace.Path, AccessLevel.ReadWrite);
        var profile = new AgentProfile("reader", "You read.", ["notes_read"], access: AccessLevel.ReadOnly);

        // Act: compose a child
        var childPolicy = await ChildPolicy(policy, profile);
        using var access = childPolicy.Open();

        // Assert: still level 1 (no roots, links followed), reads anywhere, writes nowhere
        Assert.Equal(LinkMode.Follow, childPolicy.Security.LinkMode);
        Assert.False(childPolicy.AnyLocationIsWritable);
        Assert.False(childPolicy.TryResolveWrite(Path.Join(elsewhere.Path, "note.txt"), out _, out _));
        Assert.True(access.TryOpenRead(Path.Join(elsewhere.Path, "note.txt"), out var file, out _));
        file.Dispose();
    }

    /// <summary>
    ///     Proves a read-only cap rebuilds the grants a child inherits as read-only, so the child
    ///     cannot write where the parent can.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ContainedParentWithAccessReadOnly_RebuildsGrantsReadOnly()
    {
        // Arrange: a read-write parent and a profile that states only the cap
        using var workspace = new TemporaryDirectory();

        var policy = new PathPolicy(workspace.Path, [PathRule.ReadWrite(workspace.Path, [".git"])]);
        var profile = new AgentProfile("reader", "You read.", ["notes_read"], access: AccessLevel.ReadOnly);

        // Act: compose a child
        var childPolicy = await ChildPolicy(policy, profile);

        // Assert: the same location and exclusions, read-only, and nothing writable
        var grant = Assert.Single(childPolicy.Grants);
        Assert.Equal(AccessLevel.ReadOnly, grant.Access);
        Assert.Equal(policy.Grants[0].Root, grant.Root);
        Assert.Equal([".git"], grant.DenyPatterns);
        Assert.False(childPolicy.AnyLocationIsWritable);
        Assert.False(childPolicy.TryResolveWrite(Path.Join(workspace.Path, "note.txt"), out _, out _));
    }

    /// <summary>
    ///     Proves a profile asking for read-write access is refused where the policy cannot write.
    /// </summary>
    [Fact]
    public void AgentPack_CreateTools_ProfileAccessReadWriteUnderReadOnlyParent_Throws()
    {
        // Arrange: a read-only parent and a profile asking for write access
        using var workspace = new TemporaryDirectory();

        var policy = new PathPolicy(workspace.Path, [PathRule.ReadOnly(workspace.Path)]);
        var profile = new AgentProfile("editor", "You edit.", [], access: AccessLevel.ReadWrite);

        // Act / Assert: refused at composition
        var exception = Assert.Throws<InvalidOperationException>(
            () => new AgentPack([profile], FixedAnswer, []).CreateTools(policy).ToList());
        Assert.Contains("may only narrow", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a child composed with retention receives the two reader tools after the tools its
    ///     profile admits, even though the profile does not name them.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ChildToolOutput_ChildReceivesTheReadersAfterItsTools()
    {
        // Arrange: a profile admitting one tool, and children composed with retention
        var profile = new AgentProfile("reviewer", "You review.", ["notes_read"]);
        var children = new List<ChildAgentRequest>();
        var tools = new AgentPack(
                [profile],
                Recording(children),
                [new StubToolPack("notes", "read", "write")],
                HostCapabilities.Delegation,
                childToolOutput: ToolOutputOptions.Default)
            .CreateTools(Policy())
            .ToList();

        // Act: delegate
        await Delegate(tools[0], "reviewer");

        // Assert: the admitted tool, then the readers, and still not the write tool
        Assert.Equal(
            ["notes_read", ToolOutputReadTool.ToolName, ToolOutputSearchTool.ToolName],
            children[0].Tools.Select(tool => tool.Name));
    }

    /// <summary>
    ///     Proves a profile that admits no tools stays tool-less under retention, because a child
    ///     with nothing that produces output has nothing to read back.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ChildToolOutputForAToollessProfile_ChildStaysToolless()
    {
        // Arrange: a profile admitting nothing, with retention chosen for children
        var children = new List<ChildAgentRequest>();
        var tools = new AgentPack(
                [new AgentProfile("summarizer", "You summarize.", [])],
                Recording(children),
                [new StubToolPack("notes", "read")],
                HostCapabilities.Delegation,
                childToolOutput: ToolOutputOptions.Default)
            .CreateTools(Policy())
            .ToList();

        // Act: delegate
        await Delegate(tools[0], "summarizer");

        // Assert: no tools at all
        Assert.Empty(children[0].Tools);
    }

    /// <summary>
    ///     Proves the retention choice is carried to a grandchild, so every level of delegation
    ///     retains.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ChildToolOutput_IsCarriedToAGrandchild()
    {
        // Arrange: a profile that may delegate to itself, with retention chosen for children
        var profile = new AgentProfile("worker", "You work.", ["notes_read", AgentRunTool.ToolName]);
        var children = new List<ChildAgentRequest>();
        var tools = new AgentPack(
                [profile],
                Recording(children),
                [new StubToolPack("notes", "read")],
                HostCapabilities.Delegation,
                childToolOutput: ToolOutputOptions.Default)
            .CreateTools(Policy())
            .ToList();

        // Act: delegate, then have the child delegate in turn
        await Delegate(tools[0], "worker");
        await Delegate(children[0].Tools.Single(tool => tool.Name == AgentRunTool.ToolName), "worker");

        // Assert: the grandchild has the readers too
        Assert.Equal(2, children.Count);
        Assert.Contains(children[1].Tools, tool => tool.Name == ToolOutputReadTool.ToolName);
    }

    /// <summary>
    ///     Proves two children never share retained outputs: each delegated run is its own
    ///     composition with its own store.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ChildToolOutput_EachChildHasItsOwnStore()
    {
        // Arrange: the smallest ceiling retention accepts, and a stub output exceeding it, so each
        // call is retained
        var policy = PathPolicy.Unrestricted(
            Path.GetTempPath(),
            AccessLevel.ReadWrite,
            limits: new ToolLimits(maxResultCharacters: ToolOutputSpill.MinimumResultCharacters));
        var children = new List<ChildAgentRequest>();
        var tools = new AgentPack(
                [new AgentProfile("worker", "You work.", ["notes_read"])],
                Recording(children),
                [new StubToolPack("notes", "read") { Output = new string('x', 2 * ToolOutputSpill.MinimumResultCharacters) }],
                HostCapabilities.Delegation,
                childToolOutput: ToolOutputOptions.Default)
            .CreateTools(policy)
            .ToList();
        await Delegate(tools[0], "worker");
        await Delegate(tools[0], "worker");

        // Act: the first child retains an output; the second child reads that reference
        var retained = await children[0].Tools[0].InvokeAsync(new AIFunctionArguments(), TestContext.Current.CancellationToken);
        var read = await children[1].Tools.Single(tool => tool.Name == ToolOutputReadTool.ToolName).InvokeAsync(
            new AIFunctionArguments { ["id"] = "output-1" },
            TestContext.Current.CancellationToken);

        // Assert: the first child holds a reference, and the second child's store never issued it
        Assert.StartsWith("[Output output-1 from notes_read", Assert.IsType<string>(retained), StringComparison.Ordinal);
        Assert.Contains("never retained", Assert.IsType<string>(read), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves that retention for children is rejected at composition when the policy's result
    ///     ceiling, which every child inherits, is below the retention minimum, and that the same
    ///     pack without retention for children composes as it always did.
    /// </summary>
    [Fact]
    public void AgentPack_CreateTools_ChildToolOutputWithResultCeilingBelowMinimum_ThrowsInvalidOperationException()
    {
        // Arrange: a tiny ceiling, and the same registration with and without retention
        var policy = PathPolicy.Unrestricted(
            Path.GetTempPath(),
            AccessLevel.ReadWrite,
            limits: new ToolLimits(maxResultCharacters: 2));
        var profile = new AgentProfile("worker", "You work.", ["notes_read"]);
        var retaining = new AgentPack(
            [profile],
            Recording([]),
            [new StubToolPack("notes", "read")],
            HostCapabilities.Delegation,
            childToolOutput: ToolOutputOptions.Default);
        var plain = new AgentPack([profile], Recording([]), [new StubToolPack("notes", "read")]);

        // Act: compose both against the tiny ceiling
        var error = Assert.Throws<InvalidOperationException>(() => retaining.CreateTools(policy));
        var tools = plain.CreateTools(policy).ToList();

        // Assert: the retaining pack names the minimum and the ceiling; the plain pack composes
        Assert.Contains("at least 1000 characters", error.Message, StringComparison.Ordinal);
        Assert.Contains("is 2 characters", error.Message, StringComparison.Ordinal);
        Assert.Equal([AgentRunTool.ToolName], tools.Select(tool => tool.Name));
    }

    /// <summary>
    ///     Proves a retaining child admitted a hand-built tool whose name is longer than any provider
    ///     accepts is refused by <c>agent_run</c> as a composition failure, rather than ending the
    ///     agent's turn with an exception, and the runner is never started.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ChildToolOutputWithOverlongToolName_IsRefused()
    {
        // Arrange: a hand-built tool one character over the limit, admitted by the profile
        var verb = new string('a', ToolName.MaxLength - 5);
        var children = new List<ChildAgentRequest>();
        var tools = new AgentPack(
                [new AgentProfile("worker", "You work.", ["notes_" + verb])],
                Recording(children),
                [new StubToolPack("notes", verb) { HandBuilt = true }],
                HostCapabilities.Delegation,
                childToolOutput: ToolOutputOptions.Default)
            .CreateTools(Policy())
            .ToList();

        // Act: delegate
        var result = await tools[0].InvokeAsync(
            new AIFunctionArguments { ["profile"] = "worker", ["task"] = "Do it." },
            TestContext.Current.CancellationToken);

        // Assert: a refusal naming the composition failure, and no child was started
        var text = Assert.IsType<string>(result);
        Assert.Contains("could not be composed", text, StringComparison.Ordinal);
        Assert.Contains("longer than 64 characters", text, StringComparison.Ordinal);
        Assert.Empty(children);
    }

    /// <summary>
    ///     Proves that a retaining child admitted a tool under the reserved reader prefix is refused
    ///     by <c>agent_run</c> as a composition failure, rather than ending the agent's turn with an
    ///     exception, and the runner is never started.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ChildToolOutputWithReservedToolName_IsRefused()
    {
        // Arrange: a child pack publishing under the reserved prefix, admitted by the profile
        var children = new List<ChildAgentRequest>();
        var tools = new AgentPack(
                [new AgentProfile("worker", "You work.", ["tool_output_read"])],
                Recording(children),
                [new StubToolPack("tool_output", "read")],
                HostCapabilities.Delegation,
                childToolOutput: ToolOutputOptions.Default)
            .CreateTools(Policy())
            .ToList();

        // Act: delegate
        var result = await tools[0].InvokeAsync(
            new AIFunctionArguments { ["profile"] = "worker", ["task"] = "Do it." },
            TestContext.Current.CancellationToken);

        // Assert: a refusal naming the reserved tool, and no child was started
        var text = Assert.IsType<string>(result);
        Assert.Contains("could not be composed", text, StringComparison.Ordinal);
        Assert.Contains("reserved", text, StringComparison.Ordinal);
        Assert.Contains("tool_output_read", text, StringComparison.Ordinal);
        Assert.Empty(children);
    }

    /// <summary>
    ///     Proves that a retaining child admitted one name published by two child packs with
    ///     overlapping prefixes is refused by <c>agent_run</c> as a composition failure, rather than
    ///     ending the agent's turn with an exception, and the runner is never started.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_CreateTools_ChildToolOutputWithDuplicateToolName_IsRefused()
    {
        // Arrange: two distinct prefixes that both publish notes_x_read, admitted by the profile
        var children = new List<ChildAgentRequest>();
        var tools = new AgentPack(
                [new AgentProfile("worker", "You work.", ["notes_x_read"])],
                Recording(children),
                [new StubToolPack("notes", "x_read"), new StubToolPack("notes_x", "read")],
                HostCapabilities.Delegation,
                childToolOutput: ToolOutputOptions.Default)
            .CreateTools(Policy())
            .ToList();

        // Act: delegate
        var result = await tools[0].InvokeAsync(
            new AIFunctionArguments { ["profile"] = "worker", ["task"] = "Do it." },
            TestContext.Current.CancellationToken);

        // Assert: a refusal naming the duplicated tool, and no child was started
        var text = Assert.IsType<string>(result);
        Assert.Contains("could not be composed", text, StringComparison.Ordinal);
        Assert.Contains("Two tools carry the name 'notes_x_read'", text, StringComparison.Ordinal);
        Assert.Empty(children);
    }

    /// <summary>
    ///     Proves the constructor that predates retention is still compiled with its exact
    ///     signature, so a host built against an earlier release keeps binding, and that a child it
    ///     composes does not retain large outputs.
    /// </summary>
    /// <returns>A task that completes when the scenario has been verified.</returns>
    [Fact]
    public async Task AgentPack_Constructor_WithoutChildToolOutput_KeepsThePreRetentionSignature()
    {
        // Arrange: the four parameter types of the constructor as it was before retention existed
        Type[] signature =
        [
            typeof(IEnumerable<AgentProfile>),
            typeof(Func<ChildAgentRequest, CancellationToken, Task<string>>),
            typeof(IEnumerable<IToolPack>),
            typeof(HostCapabilities),
        ];
        var children = new List<ChildAgentRequest>();

        // Act: look the constructor up, and compose a child through the three-argument call
        var constructor = typeof(AgentPack).GetConstructor(signature);
        var tools = new AgentPack(
                [new AgentProfile("worker", "You work.", ["notes_read"])],
                Recording(children),
                [new StubToolPack("notes", "read")])
            .CreateTools(Policy())
            .ToList();
        await Delegate(tools[0], "worker");

        // Assert: the signature exists, its last parameter keeps its default, and the child has no readers
        Assert.NotNull(constructor);
        Assert.True(constructor.GetParameters()[3].HasDefaultValue);
        Assert.Equal(
            (int)HostCapabilities.Delegation,
            Convert.ToInt32(constructor.GetParameters()[3].DefaultValue, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(["notes_read"], children[0].Tools.Select(tool => tool.Name));
    }

    /// <summary>
    ///     Builds a runner that records each child request and answers briefly.
    /// </summary>
    /// <param name="children">The list each request is recorded in.</param>
    /// <returns>The runner.</returns>
    private static Func<ChildAgentRequest, CancellationToken, Task<string?>> Recording(List<ChildAgentRequest> children) =>
        (request, _) =>
        {
            children.Add(request);
            return Task.FromResult<string?>("done");
        };

    /// <summary>
    ///     Invokes an <c>agent_run</c> tool for a profile, as the runtime would.
    /// </summary>
    /// <param name="runTool">The <c>agent_run</c> tool.</param>
    /// <param name="profile">The profile to delegate to.</param>
    /// <returns>A task that completes when the delegation has returned.</returns>
    private static async Task Delegate(AIFunction runTool, string profile)
    {
        await runTool.InvokeAsync(
            new AIFunctionArguments { ["profile"] = profile, ["task"] = "Do it." },
            TestContext.Current.CancellationToken);
    }

    /// <summary>
    ///     Composes one child of the profile under the policy and reports the policy its tools were
    ///     built against.
    /// </summary>
    /// <param name="policy">The parent composition's policy.</param>
    /// <param name="profile">The profile to delegate to; it must admit <c>notes_read</c>.</param>
    /// <returns>The child's policy.</returns>
    private static async Task<PathPolicy> ChildPolicy(PathPolicy policy, AgentProfile profile)
    {
        var pack = new StubToolPack("notes", "read");
        var tools = new AgentPack([profile], FixedAnswer, [pack]).CreateTools(policy).ToList();
        await Delegate(tools[0], profile.Name);
        return Assert.Single(pack.Policies);
    }

    /// <summary>
    ///     Builds a permissive policy for scenarios where containment is not the subject.
    /// </summary>
    /// <returns>A policy granting unrestricted read-write access with default limits.</returns>
    private static PathPolicy Policy()
    {
        return PathPolicy.Unrestricted(Path.GetTempPath(), AccessLevel.ReadWrite);
    }
}
