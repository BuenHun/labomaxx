using FluentAssertions;
using LaboMax.Core.LLM;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace LaboMax.Tests.UnitTests;

public class PromptCacheTests
{
    private readonly PromptCache _sut;
    private readonly IMemoryCache _memoryCache;

    public PromptCacheTests()
    {
        _memoryCache = new MemoryCache(Options.Create(new MemoryCacheOptions
        {
            SizeLimit = 1000
        }));

        _sut = new PromptCache(_memoryCache, NullLogger<PromptCache>.Instance);
    }

    [Fact]
    public async Task GetAsync_WhenNotCached_ShouldReturnNull()
    {
        // Arrange
        var prompt = new Prompt
        {
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Hello" }]
        };
        var cacheKey = _sut.GenerateKey(prompt, "gpt-4");

        // Act
        var result = await _sut.GetAsync(cacheKey, CancellationToken.None);

        // Assert
        result.Should().BeNull();
    }

    [Fact]
    public async Task SetAsync_ThenGet_ShouldReturnCachedValue()
    {
        // Arrange
        var prompt = new Prompt
        {
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "What is 2+2?" }]
        };
        var cacheKey = _sut.GenerateKey(prompt, "gpt-4");

        var completion = new Completion
        {
            Content = "4",
            ModelId = "gpt-4",
            Provider = "openai",
            FinishReason = FinishReason.Stop,
            Usage = new TokenUsage()
        };

        // Act
        await _sut.SetAsync(cacheKey, completion, TimeSpan.FromMinutes(30), CancellationToken.None);
        var result = await _sut.GetAsync(cacheKey, CancellationToken.None);

        // Assert
        result.Should().NotBeNull();
        result!.Content.Should().Be("4");
    }

    [Fact]
    public async Task GetAsync_DifferentPrompts_ShouldReturnDifferentResults()
    {
        // Arrange
        var prompt1 = new Prompt
        {
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Question 1" }]
        };

        var prompt2 = new Prompt
        {
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Question 2" }]
        };

        var key1 = _sut.GenerateKey(prompt1, "gpt-4");
        var key2 = _sut.GenerateKey(prompt2, "gpt-4");

        var completion1 = new Completion
        {
            Content = "Answer 1",
            ModelId = "gpt-4",
            Provider = "openai",
            FinishReason = FinishReason.Stop,
            Usage = new TokenUsage()
        };

        var completion2 = new Completion
        {
            Content = "Answer 2",
            ModelId = "gpt-4",
            Provider = "openai",
            FinishReason = FinishReason.Stop,
            Usage = new TokenUsage()
        };

        // Act
        await _sut.SetAsync(key1, completion1, TimeSpan.FromMinutes(30), CancellationToken.None);
        await _sut.SetAsync(key2, completion2, TimeSpan.FromMinutes(30), CancellationToken.None);

        var result1 = await _sut.GetAsync(key1, CancellationToken.None);
        var result2 = await _sut.GetAsync(key2, CancellationToken.None);

        // Assert
        result1!.Content.Should().Be("Answer 1");
        result2!.Content.Should().Be("Answer 2");
    }

    [Fact]
    public async Task GetAsync_SameContentDifferentModel_ShouldNotMatch()
    {
        // Arrange
        var prompt = new Prompt
        {
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Hello" }]
        };

        var key1 = _sut.GenerateKey(prompt, "gpt-4");
        var key2 = _sut.GenerateKey(prompt, "gpt-3.5-turbo");

        var completion = new Completion
        {
            Content = "Hi there!",
            ModelId = "gpt-4",
            Provider = "openai",
            FinishReason = FinishReason.Stop,
            Usage = new TokenUsage()
        };

        // Act
        await _sut.SetAsync(key1, completion, TimeSpan.FromMinutes(30), CancellationToken.None);
        var result = await _sut.GetAsync(key2, CancellationToken.None);

        // Assert - Different model should produce different cache key
        key1.Should().NotBe(key2);
        result.Should().BeNull();
    }

    [Fact]
    public async Task GetStats_ShouldReturnCacheStatistics()
    {
        // Arrange
        var prompt = new Prompt
        {
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Stats test" }]
        };
        var cacheKey = _sut.GenerateKey(prompt, "gpt-4");

        var completion = new Completion
        {
            Content = "Response",
            ModelId = "gpt-4",
            Provider = "openai",
            FinishReason = FinishReason.Stop,
            Usage = new TokenUsage()
        };

        await _sut.SetAsync(cacheKey, completion, TimeSpan.FromMinutes(30), CancellationToken.None);

        // Cache hit
        await _sut.GetAsync(cacheKey, CancellationToken.None);

        // Cache miss
        await _sut.GetAsync("nonexistent-key", CancellationToken.None);

        // Act
        var stats = _sut.GetStats();

        // Assert
        stats.Hits.Should().BeGreaterOrEqualTo(1);
        stats.Misses.Should().BeGreaterOrEqualTo(1);
    }

    [Fact]
    public async Task SetAsync_WithSystemMessage_ShouldIncludeInCacheKey()
    {
        // Arrange
        var prompt1 = new Prompt
        {
            SystemMessage = "You are helpful",
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Hello" }]
        };

        var prompt2 = new Prompt
        {
            SystemMessage = "You are formal",
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Hello" }]
        };

        var key1 = _sut.GenerateKey(prompt1, "gpt-4");
        var key2 = _sut.GenerateKey(prompt2, "gpt-4");

        var completion1 = new Completion
        {
            Content = "Hi!",
            ModelId = "gpt-4",
            Provider = "openai",
            FinishReason = FinishReason.Stop,
            Usage = new TokenUsage()
        };

        var completion2 = new Completion
        {
            Content = "Good day.",
            ModelId = "gpt-4",
            Provider = "openai",
            FinishReason = FinishReason.Stop,
            Usage = new TokenUsage()
        };

        // Act
        await _sut.SetAsync(key1, completion1, TimeSpan.FromMinutes(30), CancellationToken.None);
        await _sut.SetAsync(key2, completion2, TimeSpan.FromMinutes(30), CancellationToken.None);

        var result1 = await _sut.GetAsync(key1, CancellationToken.None);
        var result2 = await _sut.GetAsync(key2, CancellationToken.None);

        // Assert - Different system prompts should result in different cache keys
        key1.Should().NotBe(key2);
        result1!.Content.Should().Be("Hi!");
        result2!.Content.Should().Be("Good day.");
    }

    [Fact]
    public void GenerateKey_SamePrompt_ShouldBeDeterministic()
    {
        // Arrange
        var prompt = new Prompt
        {
            SystemMessage = "Test system",
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Hello" }],
            Temperature = 0.7f
        };

        // Act
        var key1 = _sut.GenerateKey(prompt, "gpt-4");
        var key2 = _sut.GenerateKey(prompt, "gpt-4");

        // Assert
        key1.Should().Be(key2);
    }
}
