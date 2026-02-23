using System.Text.Json.Serialization;

namespace LaboMax.Shared.Models;

/// <summary>
/// Queue message with metadata.
/// </summary>
public sealed record QueueMessage<T>
{
    public required string Id { get; init; }
    public required string QueueName { get; init; }
    public required T Payload { get; init; }
    public required int RetryCount { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset LockedUntil { get; init; }
}

/// <summary>
/// Queue statistics.
/// </summary>
public sealed record QueueStats
{
    public required string QueueName { get; init; }
    public required int PendingCount { get; init; }
    public required int ProcessingCount { get; init; }
    public required int CompletedCount { get; init; }
    public required int FailedCount { get; init; }
    public int TotalCount => PendingCount + ProcessingCount + CompletedCount + FailedCount;
}
