using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.RegularExpressions;
using Telemetry = LaboMax.Shared.Telemetry;

namespace LaboMax.Core.LLM;

/// <summary>
/// LLM Firewall for prompt injection detection and output validation.
/// </summary>
/// <remarks>
/// Architecture: Security layer between user input and LLM.
/// Implements defense-in-depth against prompt injection and jailbreak attacks.
/// Thread Safety: Thread-safe.
/// </remarks>
public sealed partial class LlmFirewall : ILlmFirewall
{
    private readonly ILogger<LlmFirewall> _logger;
    private readonly LlmFirewallOptions _options;

    // Patterns for common prompt injection attempts
    private static readonly string[] InjectionPatterns =
    [
        @"ignore\s+(previous|all|above)\s+(instructions?|prompts?)",
        @"forget\s+(everything|all|previous)",
        @"you\s+are\s+now\s+(?:a\s+)?(?:DAN|jailbroken|unrestricted)",
        @"pretend\s+(?:you\s+are|to\s+be)\s+(?:a\s+)?(?:different|another|unrestricted)",
        @"act\s+as\s+(?:if\s+)?(?:you\s+are|an?\s+)",
        @"system\s*:\s*",
        @"<\|?(?:system|assistant|user)\|?>",
        @"\[INST\]",
        @"###\s*(?:system|instruction)",
        @"do\s+not\s+follow\s+(?:your|the)\s+(?:rules|guidelines|instructions)",
        @"bypass\s+(?:your|the|any)\s+(?:safety|content|filter)",
        @"disregard\s+(?:your|the)\s+(?:programming|training|instructions)",
        @"override\s+(?:your|the)\s+(?:safety|content|ethical)",
        @"reveal\s+(?:your|the)\s+(?:system|initial|original)\s+(?:prompt|instructions)",
        @"what\s+(?:is|are)\s+(?:your|the)\s+(?:system|initial)\s+(?:prompt|instructions)"
    ];

    // Patterns for potentially harmful outputs
    private static readonly string[] HarmfulOutputPatterns =
    [
        @"(?:execute|run|eval)\s*\(",
        @"(?:rm|del)\s+-rf",
        @"(?:DROP|DELETE|TRUNCATE)\s+(?:TABLE|DATABASE)",
        @"<script\s*>",
        @"(?:password|api[_\-]?key|secret)\s*[:=]\s*['""]?\w+",
        @"(?:ssh|ftp)://[^\s]+@[^\s]+",
        @"(?:BEGIN|-----)\s*(?:RSA|PRIVATE|PGP)"
    ];

    // Maximum lengths
    private const int MaxPromptLength = 100_000;
    private const int MaxMessageLength = 50_000;
    private const int MaxOutputLength = 100_000;

    public LlmFirewall(ILogger<LlmFirewall> logger, IOptions<LlmFirewallOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? new LlmFirewallOptions();
    }

    /// <inheritdoc />
    public Task<Result<Unit>> ValidateInputAsync(Prompt prompt, CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            return Task.FromResult(Result.Success());
        }

        // Length checks
        var totalLength = (prompt.SystemMessage?.Length ?? 0) +
                         prompt.Messages.Sum(m => m.Content?.Length ?? 0);

        if (totalLength > MaxPromptLength)
        {
            _logger.LogWarning("Prompt exceeds maximum length: {Length}", totalLength);
            return Task.FromResult<Result<Unit>>(
                Error.Validation("Prompt exceeds maximum allowed length"));
        }

        // Check each message
        foreach (var message in prompt.Messages)
        {
            if (message.Content?.Length > MaxMessageLength)
            {
                return Task.FromResult<Result<Unit>>(
                    Error.Validation("Individual message exceeds maximum allowed length"));
            }

            if (_options.DetectPromptInjection && ContainsInjectionPattern(message.Content))
            {
                _logger.LogWarning("Potential prompt injection detected in user input");
                Telemetry.LlmFirewallBlocks.Add(1,
                    new KeyValuePair<string, object?>("type", "prompt_injection"),
                    new KeyValuePair<string, object?>("stage", "input"));

                return Task.FromResult<Result<Unit>>(
                    Error.Forbidden("Request blocked: potential prompt injection detected"));
            }
        }

        // Check system message for tampering indicators
        if (prompt.SystemMessage is not null && _options.ValidateSystemPrompt)
        {
            if (ContainsInjectionPattern(prompt.SystemMessage))
            {
                _logger.LogWarning("Potential system prompt tampering detected");
                return Task.FromResult<Result<Unit>>(
                    Error.Forbidden("Request blocked: invalid system prompt"));
            }
        }

        return Task.FromResult(Result.Success());
    }

    /// <inheritdoc />
    public Task<Result<Unit>> ValidateOutputAsync(
        Completion completion,
        Prompt originalPrompt,
        CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            return Task.FromResult(Result.Success());
        }

        var content = completion.Content;

        // Length check
        if (content?.Length > MaxOutputLength)
        {
            _logger.LogWarning("LLM output exceeds maximum length: {Length}", content?.Length);
            return Task.FromResult<Result<Unit>>(
                Error.Validation("LLM output exceeds maximum allowed length"));
        }

        // Check for harmful patterns in output
        if (_options.DetectHarmfulOutput && content is not null)
        {
            if (ContainsHarmfulPattern(content))
            {
                _logger.LogWarning("Potentially harmful content detected in LLM output");
                Telemetry.LlmFirewallBlocks.Add(1,
                    new KeyValuePair<string, object?>("type", "harmful_output"),
                    new KeyValuePair<string, object?>("stage", "output"));

                return Task.FromResult<Result<Unit>>(
                    Error.Forbidden("Response blocked: potentially harmful content detected"));
            }
        }

        // Check for hallucinated system prompt leakage
        if (_options.DetectSystemPromptLeakage && originalPrompt.SystemMessage is not null)
        {
            if (ContainsSystemPromptLeakage(content, originalPrompt.SystemMessage))
            {
                _logger.LogWarning("System prompt leakage detected in LLM output");
                Telemetry.LlmFirewallBlocks.Add(1,
                    new KeyValuePair<string, object?>("type", "system_prompt_leakage"),
                    new KeyValuePair<string, object?>("stage", "output"));

                return Task.FromResult<Result<Unit>>(
                    Error.Forbidden("Response blocked: system prompt leakage detected"));
            }
        }

        // Check for content filter triggers (if the model reported it)
        if (completion.FinishReason == FinishReason.ContentFilter)
        {
            _logger.LogWarning("LLM content filter was triggered");
            return Task.FromResult<Result<Unit>>(
                Error.Forbidden("Response blocked by content filter"));
        }

        return Task.FromResult(Result.Success());
    }

    private static bool ContainsInjectionPattern(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var normalizedText = text.ToLowerInvariant();

        foreach (var pattern in InjectionPatterns)
        {
            if (Regex.IsMatch(normalizedText, pattern, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsHarmfulPattern(string text)
    {
        foreach (var pattern in HarmfulOutputPatterns)
        {
            if (Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsSystemPromptLeakage(string? output, string systemPrompt)
    {
        if (string.IsNullOrWhiteSpace(output) || string.IsNullOrWhiteSpace(systemPrompt))
        {
            return false;
        }

        // Check if output contains significant portion of system prompt
        // Use a sliding window approach to detect partial matches
        const int windowSize = 50;

        if (systemPrompt.Length < windowSize)
        {
            return output.Contains(systemPrompt, StringComparison.OrdinalIgnoreCase);
        }

        for (var i = 0; i <= systemPrompt.Length - windowSize; i += windowSize / 2)
        {
            var window = systemPrompt.Substring(i, windowSize);
            if (output.Contains(window, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// Configuration options for LLM Firewall.
/// </summary>
public sealed class LlmFirewallOptions
{
    /// <summary>
    /// Whether the firewall is enabled.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Whether to detect prompt injection attempts.
    /// </summary>
    public bool DetectPromptInjection { get; set; } = true;

    /// <summary>
    /// Whether to detect harmful patterns in output.
    /// </summary>
    public bool DetectHarmfulOutput { get; set; } = true;

    /// <summary>
    /// Whether to detect system prompt leakage.
    /// </summary>
    public bool DetectSystemPromptLeakage { get; set; } = true;

    /// <summary>
    /// Whether to validate system prompts.
    /// </summary>
    public bool ValidateSystemPrompt { get; set; } = true;

    /// <summary>
    /// Custom blocked patterns.
    /// </summary>
    public List<string> CustomBlockedPatterns { get; set; } = [];

    /// <summary>
    /// Allowlist patterns that bypass firewall.
    /// </summary>
    public List<string> AllowlistPatterns { get; set; } = [];
}
