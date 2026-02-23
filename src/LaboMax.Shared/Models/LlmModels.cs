using System.Text.Json.Serialization;

namespace LaboMax.Shared.Models;

/// <summary>
/// Represents a prompt to be sent to an LLM.
/// </summary>
public sealed record Prompt
{
    /// <summary>
    /// System prompt/instructions.
    /// </summary>
    public string? SystemMessage { get; init; }

    /// <summary>
    /// Conversation messages.
    /// </summary>
    public required IReadOnlyList<ChatMessage> Messages { get; init; }

    /// <summary>
    /// Temperature for response generation.
    /// </summary>
    public double Temperature { get; init; } = 0.7;

    /// <summary>
    /// Maximum tokens to generate.
    /// </summary>
    public int? MaxTokens { get; init; }

    /// <summary>
    /// Stop sequences.
    /// </summary>
    public IReadOnlyList<string>? StopSequences { get; init; }

    /// <summary>
    /// JSON schema for structured output.
    /// </summary>
    public string? ResponseSchema { get; init; }

    /// <summary>
    /// Tools/functions available to the model.
    /// </summary>
    public IReadOnlyList<ToolDefinition>? Tools { get; init; }

    /// <summary>
    /// Whether to force JSON output.
    /// </summary>
    public bool ForceJson { get; init; }
}

/// <summary>
/// A message in a chat conversation.
/// </summary>
public sealed record ChatMessage
{
    public required ChatRole Role { get; init; }
    public required string Content { get; init; }
    public string? Name { get; init; }
    public IReadOnlyList<ToolCall>? ToolCalls { get; init; }
    public string? ToolCallId { get; init; }
}

/// <summary>
/// Role of a message sender.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ChatRole
{
    System,
    User,
    Assistant,
    Tool
}

/// <summary>
/// Definition of a tool/function the model can call.
/// </summary>
public sealed record ToolDefinition
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string ParametersSchema { get; init; }
}

/// <summary>
/// A tool call made by the model.
/// </summary>
public sealed record ToolCall
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Arguments { get; init; }
}

/// <summary>
/// Model selection criteria.
/// </summary>
public sealed record ModelSelection
{
    /// <summary>
    /// Specific model ID to use.
    /// </summary>
    public string? ModelId { get; init; }

    /// <summary>
    /// Preferred model ID (alias for ModelId for backwards compatibility).
    /// </summary>
    public string? PreferredModelId { get; init; }

    /// <summary>
    /// Preferred provider.
    /// </summary>
    public string? PreferredProvider { get; init; }

    /// <summary>
    /// Preferred provider ID (alias for PreferredProvider for backwards compatibility).
    /// </summary>
    public string? PreferredProviderId { get; init; }

    /// <summary>
    /// Whether to restrict to local providers only.
    /// </summary>
    public bool LocalOnly { get; init; }

    /// <summary>
    /// Capability requirements.
    /// </summary>
    public ModelCapabilities? RequiredCapabilities { get; init; }

    /// <summary>
    /// Maximum cost per 1K tokens (in USD cents).
    /// </summary>
    public double? MaxCostPerKToken { get; init; }

    /// <summary>
    /// Maximum latency in milliseconds.
    /// </summary>
    public int? MaxLatencyMs { get; init; }

    /// <summary>
    /// Whether to allow fallback to other models.
    /// </summary>
    public bool AllowFallback { get; init; } = true;
}

/// <summary>
/// Model capability flags.
/// </summary>
[Flags]
public enum ModelCapabilities
{
    None = 0,
    Text = 1 << 0,
    Vision = 1 << 1,
    Audio = 1 << 2,
    FunctionCalling = 1 << 3,
    JsonMode = 1 << 4,
    LongContext = 1 << 5,     // 32K+ tokens
    VeryLongContext = 1 << 6,  // 100K+ tokens
    Streaming = 1 << 7,
    Embedding = 1 << 8,
    All = Text | Vision | Audio | FunctionCalling | JsonMode | LongContext | VeryLongContext | Streaming | Embedding
}

/// <summary>
/// Completion response from an LLM.
/// </summary>
public sealed record Completion
{
    /// <summary>
    /// Generated text content.
    /// </summary>
    public required string Content { get; init; }

    /// <summary>
    /// Model that generated the response.
    /// </summary>
    public required string ModelId { get; init; }

    /// <summary>
    /// Provider that served the request.
    /// </summary>
    public required string Provider { get; init; }

    /// <summary>
    /// Tool calls made by the model.
    /// </summary>
    public IReadOnlyList<ToolCall>? ToolCalls { get; init; }

    /// <summary>
    /// Reason the model stopped generating.
    /// </summary>
    public FinishReason FinishReason { get; init; }

    /// <summary>
    /// Token usage statistics.
    /// </summary>
    public required TokenUsage Usage { get; init; }

    /// <summary>
    /// Latency in milliseconds.
    /// </summary>
    public long LatencyMs { get; init; }

    /// <summary>
    /// Confidence score (0-1) if available.
    /// </summary>
    public double? ConfidenceScore { get; init; }

    /// <summary>
    /// Whether the response was served from cache.
    /// </summary>
    public bool FromCache { get; init; }
}

/// <summary>
/// Reason the model stopped generating.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FinishReason
{
    Stop,
    Length,
    ToolCalls,
    ContentFilter,
    Error
}

/// <summary>
/// Token usage statistics.
/// </summary>
public sealed record TokenUsage
{
    public int PromptTokens { get; init; }
    public int CompletionTokens { get; init; }
    public int TotalTokens => PromptTokens + CompletionTokens;
    public double? EstimatedCostUsd { get; init; }
}

/// <summary>
/// Text embedding vector.
/// </summary>
public sealed record Embedding
{
    public required float[] Vector { get; init; }
    public required string Text { get; init; }
    public required string ModelId { get; init; }
    public int Dimensions => Vector.Length;
}

/// <summary>
/// LLM provider configuration.
/// </summary>
public sealed record LlmProviderConfig
{
    public required string ProviderId { get; init; }
    public required string DisplayName { get; init; }
    public required string BaseUrl { get; init; }
    public LlmProviderType Type { get; init; }
    public bool IsLocal { get; init; }
    public bool IsEnabled { get; init; } = true;
    public int Priority { get; init; } = 100;
    public IReadOnlyList<ModelInfo>? AvailableModels { get; init; }
    public int? RateLimitPerMinute { get; init; }
    public int DefaultTimeoutMs { get; init; } = 60000;
}

/// <summary>
/// Type of LLM provider.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LlmProviderType
{
    OpenAI,
    Anthropic,
    Google,
    Azure,
    Ollama,
    LMStudio,
    Custom
}

/// <summary>
/// Information about a specific model.
/// </summary>
public sealed record ModelInfo
{
    public required string ModelId { get; init; }
    public required string DisplayName { get; init; }
    public ModelCapabilities Capabilities { get; init; }
    public int? ContextLength { get; init; }
    public double? InputCostPerKToken { get; init; }
    public double? OutputCostPerKToken { get; init; }
}

/// <summary>
/// LLM budget configuration.
/// </summary>
public sealed record LlmBudgetConfig
{
    public int DailyTokenLimit { get; init; } = 1_000_000;
    public decimal MonthlyCostLimitUsd { get; init; } = 50m;
    public int PerTaskTokenLimit { get; init; } = 10_000;
    public IReadOnlyList<BudgetAlert>? Alerts { get; init; }
}

/// <summary>
/// Budget alert configuration.
/// </summary>
public sealed record BudgetAlert
{
    public int ThresholdPercent { get; init; }
    public BudgetAlertAction Action { get; init; }
}

/// <summary>
/// Action to take when budget threshold is reached.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BudgetAlertAction
{
    WarningNotification,
    ThrottleToLocalOnly,
    FallbackToCachedSkills,
    StopProcessing
}

/// <summary>
/// Request to send to an LLM provider (provider-level request).
/// </summary>
public sealed record LlmRequest
{
    public required string Model { get; init; }
    public required IReadOnlyList<LlmMessage> Messages { get; init; }
    public IReadOnlyList<LlmTool>? Tools { get; init; }
    public double? Temperature { get; init; }
    public int? MaxTokens { get; init; }
    public double? TopP { get; init; }
    public IReadOnlyList<string>? Stop { get; init; }
    public bool JsonMode { get; init; }
    public string? RequestId { get; init; }
    public IDictionary<string, object>? Metadata { get; init; }
}

/// <summary>
/// Message in LLM conversation.
/// </summary>
public sealed record LlmMessage
{
    public required string Role { get; init; }
    public string? Content { get; init; }
    public IReadOnlyList<LlmToolCall>? ToolCalls { get; init; }
    public string? ToolCallId { get; init; }
}

/// <summary>
/// Tool definition for LLM.
/// </summary>
public sealed record LlmTool
{
    public required string Name { get; init; }
    public string? Description { get; init; }
    public object? Parameters { get; init; }
}

/// <summary>
/// Response from an LLM provider.
/// </summary>
public sealed record LlmResponse
{
    public string? Content { get; init; }
    public IReadOnlyList<LlmToolCall>? ToolCalls { get; init; }
    public string? FinishReason { get; init; }
    public required string Model { get; init; }
    public LlmUsage? Usage { get; init; }
    public string? RequestId { get; init; }
    public IDictionary<string, object>? Metadata { get; init; }
}

/// <summary>
/// Token usage statistics for LLM requests.
/// </summary>
public sealed record LlmUsage
{
    public int PromptTokens { get; init; }
    public int CompletionTokens { get; init; }
    public int TotalTokens { get; init; }
}

/// <summary>
/// A chunk from streaming LLM response.
/// </summary>
public sealed record LlmStreamChunk
{
    public string? Content { get; init; }
    public IReadOnlyList<LlmToolCall>? ToolCalls { get; init; }
    public string? FinishReason { get; init; }
    public string? Model { get; init; }
    public LlmUsage? Usage { get; init; }
}

/// <summary>
/// Embedding response from LLM.
/// </summary>
public sealed record LlmEmbedding
{
    public required float[] Vector { get; init; }
    public required string Model { get; init; }
    public int TokensUsed { get; init; }
}

/// <summary>
/// Tool call in LLM context.
/// </summary>
public sealed record LlmToolCall
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public Dictionary<string, object> Arguments { get; init; } = new();
}
