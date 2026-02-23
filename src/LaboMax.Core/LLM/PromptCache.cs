using LaboMax.Shared.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LaboMax.Core.LLM;

/// <summary>
/// In-memory prompt cache with LRU eviction.
/// </summary>
/// <remarks>
/// Architecture: Caches LLM completions to reduce cost and latency.
/// Thread Safety: Thread-safe via IMemoryCache.
/// </remarks>
public sealed class PromptCache : IPromptCache
{
    private readonly IMemoryCache _cache;
    private readonly ILogger<PromptCache> _logger;
    private long _hits;
    private long _misses;

    public PromptCache(IMemoryCache cache, ILogger<PromptCache> logger)
    {
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public Task<Completion?> GetAsync(string cacheKey, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(cacheKey, out Completion? completion))
        {
            Interlocked.Increment(ref _hits);
            _logger.LogTrace("Cache hit for key: {Key}", cacheKey[..Math.Min(16, cacheKey.Length)]);
            return Task.FromResult(completion);
        }

        Interlocked.Increment(ref _misses);
        return Task.FromResult<Completion?>(null);
    }

    /// <inheritdoc />
    public Task SetAsync(
        string cacheKey,
        Completion completion,
        TimeSpan ttl,
        CancellationToken ct = default)
    {
        var options = new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = ttl,
            Size = EstimateSize(completion)
        };

        _cache.Set(cacheKey, completion, options);
        _logger.LogTrace("Cached completion for key: {Key}, TTL: {TTL}",
            cacheKey[..Math.Min(16, cacheKey.Length)], ttl);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public string GenerateKey(Prompt prompt, string modelId)
    {
        // Create a deterministic hash of the prompt content
        var contentToHash = new StringBuilder();
        contentToHash.Append(modelId);
        contentToHash.Append('|');
        contentToHash.Append(prompt.SystemMessage ?? string.Empty);
        contentToHash.Append('|');
        contentToHash.Append(prompt.Temperature.ToString("F2"));
        contentToHash.Append('|');

        foreach (var message in prompt.Messages)
        {
            contentToHash.Append(message.Role.ToString());
            contentToHash.Append(':');
            contentToHash.Append(message.Content ?? string.Empty);
            contentToHash.Append('|');
        }

        var bytes = Encoding.UTF8.GetBytes(contentToHash.ToString());
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash);
    }

    /// <summary>
    /// Gets cache statistics.
    /// </summary>
    public CacheStats GetStats()
    {
        var hits = Interlocked.Read(ref _hits);
        var misses = Interlocked.Read(ref _misses);
        var total = hits + misses;

        return new CacheStats
        {
            Hits = hits,
            Misses = misses,
            HitRate = total > 0 ? (double)hits / total : 0
        };
    }

    private static long EstimateSize(Completion completion)
    {
        // Rough estimate of memory size
        return (completion.Content?.Length ?? 0) * 2 + 200;
    }
}

/// <summary>
/// Cache statistics.
/// </summary>
public readonly record struct CacheStats
{
    public long Hits { get; init; }
    public long Misses { get; init; }
    public double HitRate { get; init; }
}
