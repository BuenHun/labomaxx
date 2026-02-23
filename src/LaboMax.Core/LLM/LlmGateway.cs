using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Telemetry = LaboMax.Shared.Telemetry;

namespace LaboMax.Core.LLM;

/// <summary>
/// LLM Router interface for model selection.
/// </summary>
public interface ILlmRouter
{
    /// <summary>
    /// Selects the best provider and model for a request.
    /// </summary>
    Task<Result<(string ProviderId, string ModelId)>> SelectAsync(
        ModelSelection selection,
        CancellationToken ct = default);

    /// <summary>
    /// Gets fallback options for a failed provider.
    /// </summary>
    IAsyncEnumerable<(string ProviderId, string ModelId)> GetFallbacksAsync(
        string failedProviderId,
        ModelSelection selection,
        CancellationToken ct = default);
}

/// <summary>
/// LLM Firewall interface for security.
/// </summary>
public interface ILlmFirewall
{
    /// <summary>
    /// Validates input prompt for injection attacks.
    /// </summary>
    Task<Result<Unit>> ValidateInputAsync(Prompt prompt, CancellationToken ct = default);

    /// <summary>
    /// Validates LLM output for hallucination and safety.
    /// </summary>
    Task<Result<Unit>> ValidateOutputAsync(
        Completion completion,
        Prompt originalPrompt,
        CancellationToken ct = default);
}

/// <summary>
/// Prompt cache interface.
/// </summary>
public interface IPromptCache
{
    /// <summary>
    /// Gets a cached completion.
    /// </summary>
    Task<Completion?> GetAsync(string cacheKey, CancellationToken ct = default);

    /// <summary>
    /// Sets a cached completion.
    /// </summary>
    Task SetAsync(string cacheKey, Completion completion, TimeSpan ttl, CancellationToken ct = default);

    /// <summary>
    /// Generates a cache key for a prompt.
    /// </summary>
    string GenerateKey(Prompt prompt, string modelId);
}

/// <summary>
/// Multi-provider LLM Gateway with routing, caching, and security.
/// </summary>
/// <remarks>
/// Architecture: Facade pattern for LLM access with resilience.
/// Thread Safety: Thread-safe.
/// </remarks>
public sealed class LlmGateway : ILlmGateway
{
    private readonly ILogger<LlmGateway> _logger;
    private readonly ILlmRouter _router;
    private readonly ILlmFirewall _firewall;
    private readonly IPromptCache _cache;
    private readonly ISecretsManager _secrets;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly LlmOptions _options;
    private readonly Dictionary<string, ILlmProvider> _providers = new();

    public LlmGateway(
        ILogger<LlmGateway> logger,
        ILlmRouter router,
        ILlmFirewall firewall,
        IPromptCache cache,
        ISecretsManager secrets,
        IHttpClientFactory httpClientFactory,
        IOptions<LlmOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _router = router ?? throw new ArgumentNullException(nameof(router));
        _firewall = firewall ?? throw new ArgumentNullException(nameof(firewall));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
        _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

        InitializeProviders();
    }

    private void InitializeProviders()
    {
        foreach (var (id, config) in _options.Providers)
        {
            if (!config.Enabled)
            {
                continue;
            }

            ILlmProvider provider = id.ToLowerInvariant() switch
            {
                "openai" => new OpenAiProvider(config, _secrets, _httpClientFactory, _logger),
                "anthropic" => new AnthropicProvider(config, _secrets, _httpClientFactory, _logger),
                "ollama" => new OllamaProvider(config, _httpClientFactory, _logger),
                _ => new GenericOpenAiProvider(id, config, _secrets, _httpClientFactory, _logger)
            };

            _providers[id] = provider;
            _logger.LogInformation("Initialized LLM provider: {ProviderId}", id);
        }
    }

    /// <inheritdoc />
    public async Task<Result<Completion>> CompleteAsync(
        Prompt prompt,
        ModelSelection? selection = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(prompt);

        selection ??= new ModelSelection();

        using var activity = Telemetry.StartActivity("LlmGateway.Complete");

        // Validate input
        var inputValidation = await _firewall.ValidateInputAsync(prompt, ct).ConfigureAwait(false);
        if (inputValidation.IsFailure)
        {
            _logger.LogWarning("Input validation failed: {Error}", inputValidation.Error);
            return inputValidation.Error;
        }

        // Route to best provider
        var routeResult = await _router.SelectAsync(selection, ct).ConfigureAwait(false);
        if (routeResult.IsFailure)
        {
            return routeResult.Error;
        }

        var (providerId, modelId) = routeResult.Value;

        // Check cache
        if (_options.EnablePromptCache)
        {
            var cacheKey = _cache.GenerateKey(prompt, modelId);
            var cached = await _cache.GetAsync(cacheKey, ct).ConfigureAwait(false);
            if (cached is not null)
            {
                _logger.LogDebug("Cache hit for prompt");
                Telemetry.LlmCacheHits.Add(1);
                return cached with { FromCache = true };
            }
        }

        // Execute with fallbacks
        var attempts = new List<(string Provider, Error Error)>();
        var currentProviderId = providerId;
        var currentModelId = modelId;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            if (!_providers.TryGetValue(currentProviderId, out var provider))
            {
                _logger.LogError("Provider {ProviderId} not found", currentProviderId);
                attempts.Add((currentProviderId, Error.NotFound($"Provider {currentProviderId} not found")));

                if (!await TryNextFallbackAsync())
                {
                    break;
                }
                continue;
            }

            using var llmActivity = Telemetry.StartLlmActivity(currentProviderId, currentModelId);
            var stopwatch = Stopwatch.StartNew();

            try
            {
                Telemetry.LlmRequests.Add(1,
                    new KeyValuePair<string, object?>("provider", currentProviderId));

                var result = await provider.CompleteAsync(prompt, currentModelId, ct)
                    .ConfigureAwait(false);

                stopwatch.Stop();

                if (result.IsFailure)
                {
                    Telemetry.LlmErrors.Add(1,
                        new KeyValuePair<string, object?>("provider", currentProviderId),
                        new KeyValuePair<string, object?>("error.code", result.Error.Code));

                    attempts.Add((currentProviderId, result.Error));

                    if (!await TryNextFallbackAsync())
                    {
                        break;
                    }
                    continue;
                }

                var completion = result.Value;

                // Record metrics
                Telemetry.LlmLatency.Record(
                    stopwatch.ElapsedMilliseconds,
                    new KeyValuePair<string, object?>("provider", currentProviderId));

                Telemetry.LlmTokensUsed.Add(
                    completion.Usage.TotalTokens,
                    new KeyValuePair<string, object?>("provider", currentProviderId));

                // Validate output
                var outputValidation = await _firewall.ValidateOutputAsync(completion, prompt, ct)
                    .ConfigureAwait(false);

                if (outputValidation.IsFailure)
                {
                    _logger.LogWarning("Output validation failed: {Error}", outputValidation.Error);
                    return outputValidation.Error;
                }

                // Cache successful response
                if (_options.EnablePromptCache)
                {
                    var cacheKey = _cache.GenerateKey(prompt, currentModelId);
                    await _cache.SetAsync(
                        cacheKey,
                        completion,
                        TimeSpan.FromMinutes(_options.CacheTtlMinutes),
                        ct).ConfigureAwait(false);
                }

                _logger.LogDebug(
                    "LLM completion: {Model} - {Tokens} tokens in {Duration}ms",
                    completion.ModelId,
                    completion.Usage.TotalTokens,
                    stopwatch.ElapsedMilliseconds);

                return completion;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                _logger.LogError(ex, "LLM request failed for provider {ProviderId}", currentProviderId);
                Telemetry.RecordException(llmActivity, ex);
                Telemetry.LlmErrors.Add(1,
                    new KeyValuePair<string, object?>("provider", currentProviderId),
                    new KeyValuePair<string, object?>("error.type", ex.GetType().Name));

                attempts.Add((currentProviderId, Error.LlmError(currentProviderId, ex.Message)));

                if (!await TryNextFallbackAsync())
                {
                    break;
                }
            }
        }

        // All attempts failed
        var lastError = attempts.LastOrDefault().Error ?? Error.LlmError("unknown", "No providers available");
        return lastError;

        async Task<bool> TryNextFallbackAsync()
        {
            if (!selection.AllowFallback)
            {
                return false;
            }

            await foreach (var fallback in _router.GetFallbacksAsync(currentProviderId, selection, ct))
            {
                if (attempts.Any(a => a.Provider == fallback.ProviderId))
                {
                    continue;
                }

                _logger.LogInformation(
                    "Falling back from {Current} to {Fallback}",
                    currentProviderId,
                    fallback.ProviderId);

                currentProviderId = fallback.ProviderId;
                currentModelId = fallback.ModelId;
                return true;
            }

            return false;
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<Result<string>> StreamCompleteAsync(
        Prompt prompt,
        ModelSelection? selection = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(prompt);

        selection ??= new ModelSelection();

        // Validate input
        var inputValidation = await _firewall.ValidateInputAsync(prompt, ct).ConfigureAwait(false);
        if (inputValidation.IsFailure)
        {
            yield return inputValidation.Error;
            yield break;
        }

        // Route to best provider
        var routeResult = await _router.SelectAsync(selection, ct).ConfigureAwait(false);
        if (routeResult.IsFailure)
        {
            yield return routeResult.Error;
            yield break;
        }

        var (providerId, modelId) = routeResult.Value;

        if (!_providers.TryGetValue(providerId, out var provider))
        {
            yield return Error.NotFound($"Provider {providerId} not found");
            yield break;
        }

        Telemetry.LlmRequests.Add(1,
            new KeyValuePair<string, object?>("provider", providerId),
            new KeyValuePair<string, object?>("streaming", true));

        await foreach (var chunk in provider.StreamCompleteAsync(prompt, modelId, ct))
        {
            yield return chunk;
        }
    }

    /// <inheritdoc />
    public async Task<Result<Embedding[]>> EmbedAsync(
        string[] texts,
        string? modelId = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(texts);

        if (texts.Length == 0)
        {
            return Array.Empty<Embedding>();
        }

        // Use default embedding model
        var providerId = _options.DefaultProvider;
        modelId ??= "text-embedding-3-small";

        if (!_providers.TryGetValue(providerId, out var provider))
        {
            return Error.NotFound($"Provider {providerId} not found");
        }

        return await provider.EmbedAsync(texts, modelId, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<LlmProviderConfig>> GetProvidersAsync(CancellationToken ct = default)
    {
        var configs = _providers.Values
            .Select(p => p.Config)
            .ToList();

        return Task.FromResult<IReadOnlyList<LlmProviderConfig>>(configs);
    }

    /// <inheritdoc />
    public Task<TokenUsage> GetUsageAsync(DateTimeOffset? since = null, CancellationToken ct = default)
    {
        // In a real implementation, this would query stored usage data
        return Task.FromResult(new TokenUsage
        {
            PromptTokens = 0,
            CompletionTokens = 0
        });
    }
}

/// <summary>
/// Base interface for LLM providers.
/// </summary>
public interface ILlmProvider
{
    LlmProviderConfig Config { get; }
    Task<Result<Completion>> CompleteAsync(Prompt prompt, string modelId, CancellationToken ct);
    IAsyncEnumerable<Result<string>> StreamCompleteAsync(Prompt prompt, string modelId, CancellationToken ct);
    Task<Result<Embedding[]>> EmbedAsync(string[] texts, string modelId, CancellationToken ct);
}
