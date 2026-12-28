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
        Assert.Null(metadata.RequestedModelId);
        Assert.Null(metadata.ModelId);
        Assert.Null(metadata.ModelVersion);
        Assert.Null(metadata.SessionSelectedModelId);
        Assert.Null(metadata.RuntimeVersion);
        Assert.Null(metadata.CatalogObservation);
        Assert.False(metadata.Usage.IsReported);
        Assert.Null(metadata.FinishReason);
        Assert.Null(metadata.RequestedOptions);
        Assert.Null(metadata.SentOptions);
        Assert.Null(metadata.ConfiguredSessionMaxAiCredits);
        Assert.Equal(StructuredOutputMode.None, metadata.StructuredOutput);
        Assert.Equal("unknown", ProviderCallMetadata.Unreported().Provider);
        Assert.Throws<ArgumentException>(() => ProviderCallMetadata.Unreported(" "));
    }

    /// <summary>
    ///     Proves unknown timing stays null rather than a plausible-looking default.
    /// </summary>
    [Fact]
    public void ProviderCallMetadata_Timing_IsNullWhenUnknown()
    {
        // Act
        var metadata = ProviderCallMetadata.Unreported("fake");

        // Assert
        Assert.Null(metadata.StartedAt);
        Assert.Null(metadata.Duration);
    }

    /// <summary>
    ///     Proves a catalog observation is a separate fact: it never populates the model version or
    ///     the answering model.
    /// </summary>
    [Fact]
    public void ProviderCallMetadata_CatalogObservation_IsSeparateFromModelVersion()
    {
        // Arrange
        var observedAt = DateTimeOffset.UnixEpoch;
        var metadata = new ProviderCallMetadata
        {
            Provider = "fake",
            CatalogObservation = new ProviderCatalogObservation("qwen3:8b", "sha256:abc", observedAt, FromCache: true),
        };

        // Act and assert
        Assert.Null(metadata.ModelVersion);
        Assert.Null(metadata.ModelId);
        Assert.Equal("sha256:abc", metadata.CatalogObservation.Digest);
        Assert.Equal(observedAt, metadata.CatalogObservation.ObservedAt);
        Assert.True(metadata.CatalogObservation.FromCache);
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
    ///     Proves the stamping keys are the documented, stable strings.
    /// </summary>
    [Fact]
    public void ProviderCallMetadata_Keys_AreTheDocumentedStrings()
    {
        // Act and assert: adapters and decorators in different packages agree on these strings
        Assert.Equal("agentkit.model_version", ProviderCallMetadata.ModelVersionKey);
        Assert.Equal("agentkit.catalog_observation", ProviderCallMetadata.CatalogObservationKey);
        Assert.NotEqual(ProviderCallMetadata.ModelVersionKey, ProviderCallMetadata.CatalogObservationKey);
    }
}
