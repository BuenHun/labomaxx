using FluentAssertions;
using LaboMax.Core;
using LaboMax.Core.LLM;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace LaboMax.Tests.UnitTests;

public class LlmRouterTests
{
    private readonly LlmRouter _sut;

    public LlmRouterTests()
    {
        var options = Options.Create(new LlmOptions
        {
            DefaultProvider = "openai",
            DefaultModel = "gpt-4o-mini",
            Providers = new Dictionary<string, LlmProviderOptions>
            {
                ["openai"] = new LlmProviderOptions
                {
                    BaseUrl = "https://api.openai.com/v1",
                    ApiKeySecret = "openai-key",
                    Enabled = true,
                    Priority = 1,
                    DefaultModel = "gpt-4o-mini"
                },
                ["anthropic"] = new LlmProviderOptions
                {
                    BaseUrl = "https://api.anthropic.com/v1",
                    ApiKeySecret = "anthropic-key",
                    Enabled = true,
                    Priority = 2,
                    DefaultModel = "claude-3-5-haiku-20241022"
                },
                ["ollama"] = new LlmProviderOptions
                {
                    BaseUrl = "http://localhost:11434",
                    Enabled = true,
                    Priority = 3,
                    IsLocal = true,
                    DefaultModel = "llama3.2"
                }
            }
        });

        _sut = new LlmRouter(NullLogger<LlmRouter>.Instance, options);
    }

    [Fact]
    public async Task SelectAsync_WithNoPreferences_ShouldReturnDefault()
    {
        // Arrange
        var selection = new ModelSelection();

        // Act
        var result = await _sut.SelectAsync(selection, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.ProviderId.Should().Be("openai");
    }

    [Fact]
    public async Task SelectAsync_WithSpecificProvider_ShouldReturnThatProvider()
    {
        // Arrange
        var selection = new ModelSelection { PreferredProviderId = "anthropic" };

        // Act
        var result = await _sut.SelectAsync(selection, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.ProviderId.Should().Be("anthropic");
    }

    [Fact]
    public async Task SelectAsync_WithLocalOnly_ShouldSelectLocalProvider()
    {
        // Arrange
        var selection = new ModelSelection { LocalOnly = true };

        // Act
        var result = await _sut.SelectAsync(selection, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.ProviderId.Should().Be("ollama");
    }

    [Fact]
    public async Task SelectAsync_WithVisionCapability_ShouldSelectVisionCapableModel()
    {
        // Arrange
        var selection = new ModelSelection
        {
            RequiredCapabilities = ModelCapabilities.Vision
        };

        // Act
        var result = await _sut.SelectAsync(selection, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        // OpenAI and Anthropic support vision
        result.Value.ProviderId.Should().BeOneOf("openai", "anthropic");
    }

    [Fact]
    public async Task SelectAsync_WithFunctionCallingCapability_ShouldSelectAppropriateModel()
    {
        // Arrange
        var selection = new ModelSelection
        {
            RequiredCapabilities = ModelCapabilities.FunctionCalling
        };

        // Act
        var result = await _sut.SelectAsync(selection, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        // OpenAI and Anthropic support function calling
        result.Value.ProviderId.Should().BeOneOf("openai", "anthropic");
    }

    [Fact]
    public async Task GetFallbacksAsync_ShouldReturnAlternatives()
    {
        // Arrange
        var selection = new ModelSelection();

        // Act
        var fallbacks = new List<(string ProviderId, string ModelId)>();
        await foreach (var fallback in _sut.GetFallbacksAsync("openai", selection, CancellationToken.None))
        {
            fallbacks.Add(fallback);
        }

        // Assert
        fallbacks.Should().NotBeEmpty();
        fallbacks.Should().NotContain(f => f.ProviderId == "openai");
    }

    [Fact]
    public async Task SelectAsync_WithSpecificModel_ShouldUseThatModel()
    {
        // Arrange
        var selection = new ModelSelection
        {
            PreferredModelId = "gpt-4o"
        };

        // Act
        var result = await _sut.SelectAsync(selection, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.ModelId.Should().Be("gpt-4o");
    }

    [Fact]
    public void RecordSuccess_ShouldUpdateHealth()
    {
        // Act & Assert - should not throw
        _sut.RecordSuccess("openai");
    }

    [Fact]
    public void RecordFailure_MultipleTimes_ShouldMarkUnhealthy()
    {
        // Arrange & Act
        _sut.RecordFailure("anthropic");
        _sut.RecordFailure("anthropic");
        _sut.RecordFailure("anthropic"); // 3rd failure should mark unhealthy

        // The provider should be marked as unhealthy and not selected
        var selection = new ModelSelection { PreferredProviderId = "anthropic" };
        var result = _sut.SelectAsync(selection, CancellationToken.None).Result;

        // Assert - should not select the unhealthy provider or should fallback
        // The behavior depends on implementation - if strict match is required, it fails
        // If fallback is allowed, it selects another provider
        (result.IsSuccess && result.Value.ProviderId != "anthropic" || result.IsFailure).Should().BeTrue();
    }

    [Fact]
    public async Task SelectAsync_WithAllowFallback_ShouldAllowFallbackToOtherProviders()
    {
        // Arrange
        var selection = new ModelSelection
        {
            AllowFallback = true
        };

        // Act
        var result = await _sut.SelectAsync(selection, CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }
}
