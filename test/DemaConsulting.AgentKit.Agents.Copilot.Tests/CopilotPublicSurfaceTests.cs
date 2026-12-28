using System.Reflection;
using DemaConsulting.AgentKit.Core;

namespace DemaConsulting.AgentKit.Agents.Copilot.Tests;

/// <summary>
///     A mechanical check on the Copilot package's public surface, so what an application can depend on is
///     a deliberate list rather than whatever happened to be left public.
/// </summary>
public class CopilotPublicSurfaceTests
{
    /// <summary>
    ///     Proves the package exports exactly the types it means to. The tool-free call work added members to
    ///     an existing public session type and no new type; a type becoming public is a decision someone
    ///     makes, not an accident, and the version gate for the tool-turn limit is internal on purpose.
    /// </summary>
    [Fact]
    public void AgentKitAgentsCopilot_PublicSurface_IsTheDeliberateSet()
    {
        // Arrange / Act
        var exported = typeof(CopilotAgentFactory).Assembly
            .GetExportedTypes()
            .Select(type => type.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        // Assert
        string[] expected =
        [
            "CopilotAgentFactory",
            "CopilotAgentSession",
            "CopilotCli",
            "CopilotCliSearchResult",
            "CopilotGitHubToken",
            "CopilotGitHubTokenRequest",
            "CopilotModelCatalog",
            "CopilotProviderSession",
            "CopilotProviderSessionFactory",
            "CopilotRuntime",
            "CopilotRuntimeOptions",
            "CopilotRuntimeSource",
            "CopilotSignInSource",
            "CopilotSummarizer",
        ];
        Assert.Equal(expected, exported);
    }

    /// <summary>
    ///     Proves the provider session publishes the per-call surface: its capabilities and the options
    ///     overload of the send, which is how an application learns what Copilot honors and asks for it.
    /// </summary>
    [Fact]
    public void AgentKitAgentsCopilot_ProviderSession_PublishesCapabilitiesAndTheOptionsSend()
    {
        // Arrange
        var session = typeof(CopilotProviderSession);

        // Act
        var capabilities = session.GetProperty(nameof(CopilotProviderSession.Capabilities), BindingFlags.Public | BindingFlags.Instance);
        var send = session.GetMethod(
            nameof(CopilotProviderSession.SendAsync),
            [typeof(string), typeof(ProviderCallOptions), typeof(CancellationToken)]);

        // Assert
        Assert.Equal(typeof(ProviderCapabilities), capabilities?.PropertyType);
        Assert.True(send?.IsPublic);
        Assert.DoesNotContain(
            typeof(CopilotCli).GetProperties(BindingFlags.Public | BindingFlags.Static),
            property => property.Name == "MaxToolTurnsMinimumVersion");
    }
}
