using FluentAssertions;
using LaboMax.Core;
using LaboMax.Shared.Models;
using Xunit;

namespace LaboMax.Tests.Integration;

/// <summary>
/// Integration tests for LLM Gateway.
/// Note: Full integration tests require LLM provider API access.
/// These tests verify configuration and model contracts.
/// </summary>
public class LlmGatewayIntegrationTests
{
    [Fact]
    public void LlmOptions_WithProviders_ShouldBeConfigurable()
    {
        // Arrange & Act
        var options = new LlmOptions
        {
            DefaultProvider = "openai",
            DefaultModel = "gpt-4o-mini",
            Providers = new Dictionary<string, LlmProviderOptions>
            {
                ["openai"] = new LlmProviderOptions
                {
                    BaseUrl = "https://api.openai.com/v1",
                    Enabled = true,
                    Priority = 1
                }
            }
        };

        // Assert
        options.Providers.Should().ContainKey("openai");
        options.Providers["openai"].Enabled.Should().BeTrue();
    }

    [Fact]
    public void Prompt_ShouldRequireMessages()
    {
        // Arrange & Act
        var prompt = new Prompt
        {
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Hello" }]
        };

        // Assert
        prompt.Messages.Should().HaveCount(1);
        prompt.Messages[0].Role.Should().Be(ChatRole.User);
        prompt.Messages[0].Content.Should().Be("Hello");
    }

    [Fact]
    public void Prompt_WithSystemMessage_ShouldSetCorrectly()
    {
        // Arrange & Act
        var prompt = new Prompt
        {
            SystemMessage = "You are a helpful assistant",
            Messages = [new ChatMessage { Role = ChatRole.User, Content = "Hi" }]
        };

        // Assert
        prompt.SystemMessage.Should().Be("You are a helpful assistant");
    }

    [Fact]
    public void Completion_ShouldHaveRequiredFields()
    {
        // Arrange & Act
        var completion = new Completion
        {
            Content = "Hello! How can I help you?",
            ModelId = "gpt-4o-mini",
            Provider = "openai",
            FinishReason = FinishReason.Stop,
            Usage = new TokenUsage
            {
                PromptTokens = 10,
                CompletionTokens = 8
            }
        };

        // Assert
        completion.Content.Should().NotBeNullOrEmpty();
        completion.ModelId.Should().Be("gpt-4o-mini");
        completion.Provider.Should().Be("openai");
        completion.FinishReason.Should().Be(FinishReason.Stop);
        completion.Usage.TotalTokens.Should().Be(18);
    }

    [Fact]
    public void TokenUsage_TotalTokens_ShouldBeCalculated()
    {
        // Arrange & Act
        var usage = new TokenUsage
        {
            PromptTokens = 100,
            CompletionTokens = 50
        };

        // Assert
        usage.TotalTokens.Should().Be(150);
    }

    [Fact]
    public void ChatRole_ShouldHaveExpectedValues()
    {
        // Assert
        Enum.GetValues<ChatRole>().Should().Contain(ChatRole.System);
        Enum.GetValues<ChatRole>().Should().Contain(ChatRole.User);
        Enum.GetValues<ChatRole>().Should().Contain(ChatRole.Assistant);
        Enum.GetValues<ChatRole>().Should().Contain(ChatRole.Tool);
    }

    [Fact]
    public void FinishReason_ShouldHaveExpectedValues()
    {
        // Assert
        Enum.GetValues<FinishReason>().Should().Contain(FinishReason.Stop);
        Enum.GetValues<FinishReason>().Should().Contain(FinishReason.Length);
        Enum.GetValues<FinishReason>().Should().Contain(FinishReason.ToolCalls);
        Enum.GetValues<FinishReason>().Should().Contain(FinishReason.ContentFilter);
    }

    [Fact]
    public void ToolDefinition_ShouldInitializeCorrectly()
    {
        // Arrange & Act
        var tool = new ToolDefinition
        {
            Name = "get_weather",
            Description = "Get the current weather",
            ParametersSchema = """{"type":"object","properties":{"location":{"type":"string"}}}"""
        };

        // Assert
        tool.Name.Should().Be("get_weather");
        tool.Description.Should().Contain("weather");
        tool.ParametersSchema.Should().Contain("location");
    }
}
