using FluentAssertions;
using LaboMax.Core;
using LaboMax.Core.LLM;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace LaboMax.Tests.Chaos;

/// <summary>
/// Chaos tests for LLM fallback behavior.
/// Simulates provider failures and verifies fallback mechanisms.
/// </summary>
public class LlmFallbackChaosTests
{
    private readonly Mock<ILogger<LlmRouter>> _loggerMock;
    private readonly LlmRouter _router;

    public LlmFallbackChaosTests()
    {
        _loggerMock = new Mock<ILogger<LlmRouter>>();
        var options = Options.Create(new LlmOptions
        {
            DefaultProvider = "openai",
            DefaultModel = "gpt-4o",
            Providers = new Dictionary<string, LlmProviderOptions>
            {
                ["openai"] = new() { Enabled = true, Priority = 1 },
                ["anthropic"] = new() { Enabled = true, Priority = 2 },
                ["ollama"] = new() { Enabled = true, Priority = 3, IsLocal = true, DefaultModel = "qwen2.5" }
            }
        });
        _router = new LlmRouter(_loggerMock.Object, options);
    }

    #region Provider Selection

    [Fact]
    public async Task LlmRouter_WithAllHealthy_ShouldSelectHighestPriority()
    {
        // Arrange
        var selection = new ModelSelection();

        // Act
        var result = await _router.SelectAsync(selection);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.ProviderId.Should().Be("openai");
    }

    [Fact]
    public async Task LlmRouter_WithLocalOnly_ShouldSelectOllama()
    {
        // Arrange
        var selection = new ModelSelection { LocalOnly = true };

        // Act
        var result = await _router.SelectAsync(selection);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.ProviderId.Should().Be("ollama");
        result.Value.ModelId.Should().Be("qwen2.5");
    }

    [Fact]
    public async Task LlmRouter_WithPreferredProvider_ShouldRespect()
    {
        // Arrange
        var selection = new ModelSelection { PreferredProviderId = "anthropic" };

        // Act
        var result = await _router.SelectAsync(selection);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.ProviderId.Should().Be("anthropic");
    }

    #endregion

    #region Fallback Scenarios

    [Fact]
    public async Task LlmRouter_WhenPrimaryFails_ShouldProvideFallbacks()
    {
        // Arrange
        var selection = new ModelSelection();
        var fallbacks = new List<(string ProviderId, string ModelId)>();

        // Act
        await foreach (var fallback in _router.GetFallbacksAsync("openai", selection))
        {
            fallbacks.Add(fallback);
        }

        // Assert
        fallbacks.Should().HaveCountGreaterOrEqualTo(1);
        fallbacks.Should().NotContain(f => f.ProviderId == "openai");
    }

    [Fact]
    public async Task LlmRouter_AfterFailure_ShouldMarkUnhealthy()
    {
        // Arrange
        const string failedProvider = "openai";

        // Act - Record multiple failures
        _router.RecordFailure(failedProvider);
        _router.RecordFailure(failedProvider);
        _router.RecordFailure(failedProvider);

        // Get new selection
        var selection = new ModelSelection();
        var result = await _router.SelectAsync(selection);

        // Assert - Should select different provider
        result.IsSuccess.Should().BeTrue();
        result.Value.ProviderId.Should().NotBe(failedProvider);
    }

    [Fact]
    public async Task LlmRouter_WithSuccessfulRecovery_ShouldRestoreProvider()
    {
        // Arrange
        const string provider = "openai";

        // Fail it
        _router.RecordFailure(provider);
        _router.RecordFailure(provider);
        _router.RecordFailure(provider);

        // Act - Record success (simulating recovery)
        _router.RecordSuccess(provider);

        var selection = new ModelSelection();
        var result = await _router.SelectAsync(selection);

        // Assert - Should be able to select it again
        result.IsSuccess.Should().BeTrue();
        result.Value.ProviderId.Should().Be(provider);
    }

    #endregion

    #region Capability-Based Routing

    [Fact]
    public async Task LlmRouter_WithVisionRequired_ShouldSelectCapableModel()
    {
        // Arrange
        var selection = new ModelSelection
        {
            RequiredCapabilities = ModelCapabilities.Vision
        };

        // Act
        var result = await _router.SelectAsync(selection);

        // Assert
        result.IsSuccess.Should().BeTrue();
        // Vision-capable model should be selected
        result.Value.ModelId.Should().BeOneOf("gpt-4o", "claude-3-5-sonnet-20241022");
    }

    [Fact]
    public async Task LlmRouter_WithFunctionCallingRequired_ShouldSelectCapableProvider()
    {
        // Arrange
        var selection = new ModelSelection
        {
            RequiredCapabilities = ModelCapabilities.FunctionCalling
        };

        // Act
        var result = await _router.SelectAsync(selection);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.ProviderId.Should().BeOneOf("openai", "anthropic");
    }

    #endregion

    #region Concurrent Failure Handling

    [Fact]
    public async Task LlmRouter_ConcurrentFailures_ShouldHandleThreadSafely()
    {
        // Arrange
        const string provider = "openai";
        var tasks = new List<Task>();

        // Act - Concurrent failure recordings
        for (int i = 0; i < 100; i++)
        {
            tasks.Add(Task.Run(() => _router.RecordFailure(provider)));
        }

        await Task.WhenAll(tasks);

        // Assert - Should not throw and provider should be unhealthy
        var selection = new ModelSelection();
        var result = await _router.SelectAsync(selection);

        result.IsSuccess.Should().BeTrue();
        // After many failures, should fall back
        result.Value.ProviderId.Should().NotBe(provider);
    }

    [Fact]
    public async Task LlmRouter_RapidSelections_ShouldBeConsistent()
    {
        // Arrange
        var selection = new ModelSelection();
        var tasks = new List<Task<Result<(string ProviderId, string ModelId)>>>();

        // Act - Many concurrent selections
        for (int i = 0; i < 50; i++)
        {
            tasks.Add(_router.SelectAsync(selection));
        }

        var results = await Task.WhenAll(tasks);

        // Assert - All should succeed
        results.Should().AllSatisfy(r => r.IsSuccess.Should().BeTrue());
    }

    #endregion

    #region All Providers Down

    [Fact]
    public async Task LlmRouter_WhenAllProvidersDown_ShouldReturnError()
    {
        // Arrange - Create router with single provider
        var singleProviderOptions = Options.Create(new LlmOptions
        {
            DefaultProvider = "openai",
            Providers = new Dictionary<string, LlmProviderOptions>
            {
                ["openai"] = new() { Enabled = true, Priority = 1 }
            }
        });
        var singleRouter = new LlmRouter(_loggerMock.Object, singleProviderOptions);

        // Fail the only provider
        for (int i = 0; i < 5; i++)
            singleRouter.RecordFailure("openai");

        // Act
        var result = await singleRouter.SelectAsync(new ModelSelection());

        // Assert - Should fail gracefully
        result.IsFailure.Should().BeTrue();
    }

    #endregion

    #region Configuration Tests

    [Fact]
    public void LlmOptions_ShouldHaveDefaults()
    {
        // Arrange & Act
        var options = new LlmOptions();

        // Assert
        options.DefaultProvider.Should().Be("openai");
        options.DefaultModel.Should().Be("gpt-4o");
        options.DailyTokenLimit.Should().Be(1_000_000);
        options.DefaultTimeoutMs.Should().Be(60000);
        options.EnablePromptCache.Should().BeTrue();
    }

    [Fact]
    public void LlmProviderOptions_ShouldHaveDefaults()
    {
        // Arrange & Act
        var options = new LlmProviderOptions();

        // Assert
        options.Enabled.Should().BeTrue();
        options.Priority.Should().Be(100);
        options.TimeoutMs.Should().Be(60000);
        options.IsLocal.Should().BeFalse();
    }

    [Fact]
    public void ModelSelection_AllowFallback_ShouldDefaultTrue()
    {
        // Arrange & Act
        var selection = new ModelSelection();

        // Assert
        selection.AllowFallback.Should().BeTrue();
        selection.LocalOnly.Should().BeFalse();
    }

    [Fact]
    public void ModelCapabilities_All_ShouldIncludeAllFlags()
    {
        // Assert
        ModelCapabilities.All.Should().HaveFlag(ModelCapabilities.Text);
        ModelCapabilities.All.Should().HaveFlag(ModelCapabilities.Vision);
        ModelCapabilities.All.Should().HaveFlag(ModelCapabilities.FunctionCalling);
        ModelCapabilities.All.Should().HaveFlag(ModelCapabilities.JsonMode);
        ModelCapabilities.All.Should().HaveFlag(ModelCapabilities.Streaming);
    }

    #endregion
}
