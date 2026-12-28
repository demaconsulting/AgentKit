namespace DemaConsulting.AgentKit.Core.Tests;

/// <summary>
///     Unit tests for <see cref="ProviderCallMetadata"/>, <see cref="ProviderTokenUsage"/> and the
///     metadata a <see cref="ProviderTurn"/> carries.
/// </summary>
public class ProviderCallMetadataTests
{
    /// <summary>
    ///     Proves "not reported" is an explicit value, distinct from zero tokens.
    /// </summary>
    [Fact]
    public void ProviderTokenUsage_NotReported_IsDistinctFromZero()
    {
        // Act and assert: not reported has no figures; zero is a reported figure
        Assert.False(ProviderTokenUsage.NotReported.IsReported);
        Assert.Null(ProviderTokenUsage.NotReported.InputTokens);
        Assert.Null(ProviderTokenUsage.NotReported.OutputTokens);
        Assert.True(new ProviderTokenUsage(0, null).IsReported);
        Assert.True(new ProviderTokenUsage(null, 0).IsReported);
        Assert.NotEqual(ProviderTokenUsage.NotReported, new ProviderTokenUsage(0, 0));
    }

    /// <summary>
    ///     Proves the unreported factory leaves every optional fact explicitly absent.
    /// </summary>
    [Fact]
    public void ProviderCallMetadata_Unreported_LeavesEveryOptionalFactAbsent()
    {
        // Act
        var metadata = ProviderCallMetadata.Unreported("fake");

        // Assert
        Assert.Equal("fake", metadata.Provider);
        Assert.Null(metadata.ModelId);
        Assert.Null(metadata.ModelVersion);
        Assert.Null(metadata.RuntimeVersion);
        Assert.False(metadata.Usage.IsReported);
        Assert.Equal(ProviderFinishReason.NotReported, metadata.FinishReason);
        Assert.Null(metadata.RawFinishReason);
        Assert.Equal(StructuredOutputMode.None, metadata.StructuredOutput);
        Assert.Same(ProviderCallOptions.Default, metadata.EffectiveOptions);
        Assert.Equal("unknown", ProviderCallMetadata.Unreported().Provider);
        Assert.Throws<ArgumentException>(() => ProviderCallMetadata.Unreported(" "));
    }

    /// <summary>
    ///     Proves a turn always has metadata, whether or not the adapter supplied any.
    /// </summary>
    [Fact]
    public void ProviderTurn_Metadata_IsNeverNull()
    {
        // Arrange: one turn with no metadata and one with
        var supplied = new ProviderCallMetadata { Provider = "fake", ModelId = "m" };

        // Act
        var bare = new ProviderTurn("answer");
        var described = new ProviderTurn("answer", null, supplied);

        // Assert
        Assert.Equal(ProviderCallMetadata.Unreported(), bare.Metadata);
        Assert.Same(supplied, described.Metadata);
    }

    /// <summary>
    ///     Proves the model-version key is the documented, stable string.
    /// </summary>
    [Fact]
    public void ProviderCallMetadata_ModelVersionKey_IsTheDocumentedString()
    {
        // Act and assert: adapters and decorators in different packages agree on this string
        Assert.Equal("agentkit.model_version", ProviderCallMetadata.ModelVersionKey);
    }
}
