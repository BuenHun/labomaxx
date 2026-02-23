using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Runtime.CompilerServices;

namespace LaboMax.Core.LLM;

/// <summary>
/// Intelligent LLM router with capability-based model selection.
/// </summary>
/// <remarks>
/// Architecture: Selects best provider/model based on capabilities, cost, and availability.
/// Thread Safety: Thread-safe.
/// </remarks>
public sealed class LlmRouter : ILlmRouter
{
    private readonly ILogger<LlmRouter> _logger;
    private readonly LlmOptions _options;
    private readonly Dictionary<string, ProviderHealth> _providerHealth = new();
    private readonly object _healthLock = new();

    public LlmRouter(ILogger<LlmRouter> logger, IOptions<LlmOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

        InitializeProviderHealth();
    }

    private void InitializeProviderHealth()
    {
        lock (_healthLock)
        {
            foreach (var (id, config) in _options.Providers)
            {
                if (config.Enabled)
                {
                    _providerHealth[id] = new ProviderHealth
                    {
                        ProviderId = id,
                        IsHealthy = true,
                        SuccessCount = 0,
                        FailureCount = 0,
                        LastSuccessAt = null,
                        LastFailureAt = null
                    };
                }
            }
        }
    }

    /// <inheritdoc />
    public Task<Result<(string ProviderId, string ModelId)>> SelectAsync(
        ModelSelection selection,
        CancellationToken ct = default)
    {
        // Find eligible providers based on requirements
        var eligibleProviders = GetEligibleProviders(selection);

        if (eligibleProviders.Count == 0)
        {
            _logger.LogWarning("No eligible providers found for selection criteria");
            return Task.FromResult<Result<(string, string)>>(
                Error.NotFound("No eligible LLM providers available"));
        }

        // Sort by priority (lower is better) and health
        var sortedProviders = eligibleProviders
            .OrderBy(p => !GetProviderHealth(p.Id).IsHealthy)  // Healthy first
            .ThenBy(p => p.Config.Priority)
            .ToList();

        var selected = sortedProviders.First();
        var modelId = SelectModelForProvider(selected, selection);

        _logger.LogDebug(
            "Selected provider {ProviderId} with model {ModelId}",
            selected.Id,
            modelId);

        return Task.FromResult(Result.Success((selected.Id, modelId)));
    }

    /// <inheritdoc />
#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously
    public async IAsyncEnumerable<(string ProviderId, string ModelId)> GetFallbacksAsync(
        string failedProviderId,
        ModelSelection selection,
        [EnumeratorCancellation] CancellationToken ct = default)
#pragma warning restore CS1998
    {
        // Mark the failed provider as unhealthy temporarily
        RecordFailure(failedProviderId);

        var eligibleProviders = GetEligibleProviders(selection)
            .Where(p => p.Id != failedProviderId)
            .OrderBy(p => !GetProviderHealth(p.Id).IsHealthy)
            .ThenBy(p => p.Config.Priority)
            .ToList();

        foreach (var provider in eligibleProviders)
        {
            if (ct.IsCancellationRequested)
            {
                yield break;
            }

            var modelId = SelectModelForProvider(provider, selection);
            yield return (provider.Id, modelId);
        }
    }

    /// <summary>
    /// Records a successful request for health tracking.
    /// </summary>
    public void RecordSuccess(string providerId)
    {
        lock (_healthLock)
        {
            if (_providerHealth.TryGetValue(providerId, out var health))
            {
                health.SuccessCount++;
                health.LastSuccessAt = DateTimeOffset.UtcNow;
                health.IsHealthy = true;
                health.ConsecutiveFailures = 0;
            }
        }
    }

    /// <summary>
    /// Records a failed request for health tracking.
    /// </summary>
    public void RecordFailure(string providerId)
    {
        lock (_healthLock)
        {
            if (_providerHealth.TryGetValue(providerId, out var health))
            {
                health.FailureCount++;
                health.LastFailureAt = DateTimeOffset.UtcNow;
                health.ConsecutiveFailures++;

                // Mark unhealthy after 3 consecutive failures
                if (health.ConsecutiveFailures >= 3)
                {
                    health.IsHealthy = false;
                    health.UnhealthyUntil = DateTimeOffset.UtcNow.AddMinutes(5);
                    _logger.LogWarning(
                        "Provider {ProviderId} marked unhealthy after {Failures} consecutive failures",
                        providerId,
                        health.ConsecutiveFailures);
                }
            }
        }
    }

    private List<(string Id, LlmProviderOptions Config)> GetEligibleProviders(ModelSelection selection)
    {
        var eligible = new List<(string Id, LlmProviderOptions Config)>();

        foreach (var (id, config) in _options.Providers)
        {
            if (!config.Enabled)
            {
                continue;
            }

            // Check health timeout
            var health = GetProviderHealth(id);
            if (!health.IsHealthy && health.UnhealthyUntil > DateTimeOffset.UtcNow)
            {
                continue;
            }

            // Check if provider supports required capabilities
            if (selection.RequiredCapabilities != ModelCapabilities.None)
            {
                var providerCapabilities = GetProviderCapabilities(id);
                if ((providerCapabilities & selection.RequiredCapabilities) != selection.RequiredCapabilities)
                {
                    continue;
                }
            }

            // Check if specific provider requested
            if (selection.PreferredProviderId is not null &&
                !id.Equals(selection.PreferredProviderId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Check local-only preference
            if (selection.LocalOnly && !IsLocalProvider(id))
            {
                continue;
            }

            eligible.Add((id, config));
        }

        return eligible;
    }

    private string SelectModelForProvider(
        (string Id, LlmProviderOptions Config) provider,
        ModelSelection selection)
    {
        // If specific model requested, use it
        if (selection.PreferredModelId is not null)
        {
            return selection.PreferredModelId;
        }

        // Return default model based on task complexity
        return provider.Id.ToLowerInvariant() switch
        {
            "openai" => (selection.RequiredCapabilities?.HasFlag(ModelCapabilities.Vision) ?? false)
                ? "gpt-4o"
                : (selection.RequiredCapabilities?.HasFlag(ModelCapabilities.FunctionCalling) ?? false)
                    ? "gpt-4o-mini"
                    : "gpt-4o-mini",

            "anthropic" => (selection.RequiredCapabilities?.HasFlag(ModelCapabilities.Vision) ?? false)
                ? "claude-3-5-sonnet-20241022"
                : "claude-3-5-haiku-20241022",

            "ollama" => provider.Config.DefaultModel ?? "llama3.2",

            _ => provider.Config.DefaultModel ?? "gpt-4o-mini"
        };
    }

    private ProviderHealth GetProviderHealth(string providerId)
    {
        lock (_healthLock)
        {
            return _providerHealth.TryGetValue(providerId, out var health)
                ? health
                : new ProviderHealth { ProviderId = providerId, IsHealthy = true };
        }
    }

    private static ModelCapabilities GetProviderCapabilities(string providerId)
    {
        return providerId.ToLowerInvariant() switch
        {
            "openai" => ModelCapabilities.All,
            "anthropic" => ModelCapabilities.JsonMode |
                          ModelCapabilities.FunctionCalling |
                          ModelCapabilities.Vision |
                          ModelCapabilities.LongContext,
            // Modern Ollama models (qwen2.5, llama3.2, etc.) support function calling
            "ollama" => ModelCapabilities.JsonMode |
                       ModelCapabilities.FunctionCalling |
                       ModelCapabilities.LongContext,
            _ => ModelCapabilities.JsonMode
        };
    }

    private static bool IsLocalProvider(string providerId)
    {
        return providerId.ToLowerInvariant() switch
        {
            "ollama" => true,
            _ => false
        };
    }

    private class ProviderHealth
    {
        public required string ProviderId { get; init; }
        public bool IsHealthy { get; set; }
        public int SuccessCount { get; set; }
        public int FailureCount { get; set; }
        public int ConsecutiveFailures { get; set; }
        public DateTimeOffset? LastSuccessAt { get; set; }
        public DateTimeOffset? LastFailureAt { get; set; }
        public DateTimeOffset? UnhealthyUntil { get; set; }
    }
}
