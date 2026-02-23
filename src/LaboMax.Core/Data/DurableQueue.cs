using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace LaboMax.Core.Data;

/// <summary>
/// SQLite-backed durable queue for reliable message processing.
/// </summary>
/// <remarks>
/// Architecture: Provides at-least-once delivery with WAL mode.
/// Supports priority, scheduling, and retry with backoff.
/// Thread Safety: Thread-safe via database locking.
/// </remarks>
public sealed class SqliteDurableQueue : IDurableQueue
{
    private readonly ILogger<SqliteDurableQueue> _logger;
    private readonly DatabaseOptions _options;
    private readonly string _instanceId;
    private readonly SemaphoreSlim _dequeueLock = new(1, 1);

    public SqliteDurableQueue(
        ILogger<SqliteDurableQueue> logger,
        IOptions<DatabaseOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _instanceId = $"{Environment.MachineName}-{Environment.ProcessId}";
    }

    /// <inheritdoc />
    public async Task<Result<string>> EnqueueAsync<T>(
        string queueName,
        T payload,
        int priority = 0,
        DateTimeOffset? scheduledAt = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueName);
        ArgumentNullException.ThrowIfNull(payload);

        var id = Guid.NewGuid().ToString("N");
        var payloadJson = JsonSerializer.Serialize(payload);
        var now = DateTimeOffset.UtcNow;

        await using var connection = new SqliteConnection(_options.ConnectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO durable_queue (
                id, queue_name, payload_json, status, priority,
                created_at, scheduled_at, retry_count, max_retries
            ) VALUES (
                @id, @queue_name, @payload_json, 'pending', @priority,
                @created_at, @scheduled_at, 0, @max_retries
            )
            """;

        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@queue_name", queueName);
        command.Parameters.AddWithValue("@payload_json", payloadJson);
        command.Parameters.AddWithValue("@priority", priority);
        command.Parameters.AddWithValue("@created_at", now.ToString("O"));
        command.Parameters.AddWithValue("@scheduled_at", (scheduledAt ?? now).ToString("O"));
        command.Parameters.AddWithValue("@max_retries", _options.DefaultMaxRetries);

        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        _logger.LogDebug("Enqueued message {Id} to queue {Queue}", id, queueName);
        return id;
    }

    /// <inheritdoc />
    public async Task<Result<QueueMessage<T>?>> DequeueAsync<T>(
        string queueName,
        TimeSpan lockDuration,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueName);

        await _dequeueLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var connection = new SqliteConnection(_options.ConnectionString);
            await connection.OpenAsync(ct).ConfigureAwait(false);

            var now = DateTimeOffset.UtcNow;
            var lockedUntil = now.Add(lockDuration);

            // Find and lock a message atomically
            await using var transaction = connection.BeginTransaction();

            await using var selectCommand = connection.CreateCommand();
            selectCommand.Transaction = transaction;
            selectCommand.CommandText = """
                SELECT id, payload_json, retry_count, created_at
                FROM durable_queue
                WHERE queue_name = @queue_name
                  AND status = 'pending'
                  AND scheduled_at <= @now
                  AND (locked_until IS NULL OR locked_until < @now)
                ORDER BY priority DESC, created_at ASC
                LIMIT 1
                """;

            selectCommand.Parameters.AddWithValue("@queue_name", queueName);
            selectCommand.Parameters.AddWithValue("@now", now.ToString("O"));

            await using var reader = await selectCommand.ExecuteReaderAsync(ct).ConfigureAwait(false);

            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                await transaction.CommitAsync(ct).ConfigureAwait(false);
                return Result.Success<QueueMessage<T>?>(null);
            }

            var id = reader.GetString(0);
            var payloadJson = reader.GetString(1);
            var retryCount = reader.GetInt32(2);
            var createdAt = DateTimeOffset.Parse(reader.GetString(3));

            await reader.CloseAsync().ConfigureAwait(false);

            // Lock the message
            await using var updateCommand = connection.CreateCommand();
            updateCommand.Transaction = transaction;
            updateCommand.CommandText = """
                UPDATE durable_queue
                SET status = 'processing',
                    started_at = @started_at,
                    locked_by = @locked_by,
                    locked_until = @locked_until
                WHERE id = @id
                """;

            updateCommand.Parameters.AddWithValue("@id", id);
            updateCommand.Parameters.AddWithValue("@started_at", now.ToString("O"));
            updateCommand.Parameters.AddWithValue("@locked_by", _instanceId);
            updateCommand.Parameters.AddWithValue("@locked_until", lockedUntil.ToString("O"));

            await updateCommand.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);

            var payload = JsonSerializer.Deserialize<T>(payloadJson);
            if (payload is null)
            {
                return Error.Internal($"Failed to deserialize message payload: {id}");
            }

            _logger.LogDebug("Dequeued message {Id} from queue {Queue}", id, queueName);

            return new QueueMessage<T>
            {
                Id = id,
                QueueName = queueName,
                Payload = payload,
                RetryCount = retryCount,
                CreatedAt = createdAt,
                LockedUntil = lockedUntil
            };
        }
        finally
        {
            _dequeueLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<Result<Unit>> CompleteAsync(string messageId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);

        await using var connection = new SqliteConnection(_options.ConnectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE durable_queue
            SET status = 'completed',
                completed_at = @completed_at,
                locked_by = NULL,
                locked_until = NULL
            WHERE id = @id
            """;

        command.Parameters.AddWithValue("@id", messageId);
        command.Parameters.AddWithValue("@completed_at", DateTimeOffset.UtcNow.ToString("O"));

        var affected = await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        if (affected == 0)
        {
            return Error.NotFound($"Message {messageId} not found");
        }

        _logger.LogDebug("Completed message {Id}", messageId);
        return Result.Success();
    }

    /// <inheritdoc />
    public async Task<Result<Unit>> FailAsync(
        string messageId,
        string errorMessage,
        bool retry = true,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);

        await using var connection = new SqliteConnection(_options.ConnectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);

        // Get current retry count and max
        await using var selectCommand = connection.CreateCommand();
        selectCommand.CommandText = """
            SELECT retry_count, max_retries FROM durable_queue WHERE id = @id
            """;
        selectCommand.Parameters.AddWithValue("@id", messageId);

        await using var reader = await selectCommand.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return Error.NotFound($"Message {messageId} not found");
        }

        var retryCount = reader.GetInt32(0);
        var maxRetries = reader.GetInt32(1);
        await reader.CloseAsync().ConfigureAwait(false);

        var shouldRetry = retry && retryCount < maxRetries;
        var now = DateTimeOffset.UtcNow;

        await using var updateCommand = connection.CreateCommand();

        if (shouldRetry)
        {
            // Calculate exponential backoff
            var delaySeconds = Math.Min(300, Math.Pow(2, retryCount) * 5);
            var scheduledAt = now.AddSeconds(delaySeconds);

            updateCommand.CommandText = """
                UPDATE durable_queue
                SET status = 'pending',
                    retry_count = retry_count + 1,
                    scheduled_at = @scheduled_at,
                    error_message = @error_message,
                    locked_by = NULL,
                    locked_until = NULL
                WHERE id = @id
                """;

            updateCommand.Parameters.AddWithValue("@scheduled_at", scheduledAt.ToString("O"));
            _logger.LogWarning(
                "Message {Id} failed, scheduling retry {Retry}/{Max} at {ScheduledAt}",
                messageId, retryCount + 1, maxRetries, scheduledAt);
        }
        else
        {
            updateCommand.CommandText = """
                UPDATE durable_queue
                SET status = 'failed',
                    completed_at = @completed_at,
                    error_message = @error_message,
                    locked_by = NULL,
                    locked_until = NULL
                WHERE id = @id
                """;

            updateCommand.Parameters.AddWithValue("@completed_at", now.ToString("O"));
            _logger.LogError("Message {Id} failed permanently: {Error}", messageId, errorMessage);
        }

        updateCommand.Parameters.AddWithValue("@id", messageId);
        updateCommand.Parameters.AddWithValue("@error_message", errorMessage);

        await updateCommand.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return Result.Success();
    }

    /// <inheritdoc />
    public async Task<Result<QueueStats>> GetStatsAsync(
        string queueName,
        CancellationToken ct = default)
    {
        await using var connection = new SqliteConnection(_options.ConnectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT status, COUNT(*) as count
            FROM durable_queue
            WHERE queue_name = @queue_name
            GROUP BY status
            """;

        command.Parameters.AddWithValue("@queue_name", queueName);

        var stats = new Dictionary<string, int>();
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);

        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            stats[reader.GetString(0)] = reader.GetInt32(1);
        }

        return new QueueStats
        {
            QueueName = queueName,
            PendingCount = stats.GetValueOrDefault("pending", 0),
            ProcessingCount = stats.GetValueOrDefault("processing", 0),
            CompletedCount = stats.GetValueOrDefault("completed", 0),
            FailedCount = stats.GetValueOrDefault("failed", 0)
        };
    }

    /// <inheritdoc />
    public async Task<Result<int>> GetPendingCountAsync(
        string queueName,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueName);

        await using var connection = new SqliteConnection(_options.ConnectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*)
            FROM durable_queue
            WHERE queue_name = @queue_name
              AND status = 'pending'
              AND scheduled_at <= @now
            """;

        command.Parameters.AddWithValue("@queue_name", queueName);
        command.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));

        var count = (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L);
        return (int)count;
    }

    /// <inheritdoc />
    public async Task<Result<Unit>> UpdateJobAsync<T>(
        string messageId,
        T updatedPayload,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        ArgumentNullException.ThrowIfNull(updatedPayload);

        var payloadJson = JsonSerializer.Serialize(updatedPayload);

        await using var connection = new SqliteConnection(_options.ConnectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE durable_queue
            SET payload_json = @payload_json
            WHERE id = @id
            """;

        command.Parameters.AddWithValue("@id", messageId);
        command.Parameters.AddWithValue("@payload_json", payloadJson);

        var affected = await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        if (affected == 0)
        {
            return Error.NotFound($"Message {messageId} not found");
        }

        _logger.LogDebug("Updated message {Id}", messageId);
        return Result.Success();
    }

    /// <inheritdoc />
    public async Task<Result<Job?>> GetJobAsync(string jobId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);

        await using var connection = new SqliteConnection(_options.ConnectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT payload_json FROM durable_queue
            WHERE id = @id AND queue_name = 'jobs'
            """;

        command.Parameters.AddWithValue("@id", jobId);

        var result = await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
        if (result is null)
        {
            return Result.Success<Job?>(null);
        }

        var job = JsonSerializer.Deserialize<Job>((string)result);
        return Result.Success(job);
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<Job>>> GetJobsByStatusAsync(JobStatus status, int limit = 100, CancellationToken ct = default)
    {
        await using var connection = new SqliteConnection(_options.ConnectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT payload_json FROM durable_queue
            WHERE queue_name = 'jobs'
            ORDER BY priority DESC, created_at ASC
            LIMIT @limit
            """;

        command.Parameters.AddWithValue("@limit", limit);

        var jobs = new List<Job>();
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);

        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var payloadJson = reader.GetString(0);
            var job = JsonSerializer.Deserialize<Job>(payloadJson);
            if (job != null && job.Status == status)
            {
                jobs.Add(job);
            }
        }

        return Result.Success<IReadOnlyList<Job>>(jobs);
    }

    /// <summary>
    /// Releases expired locks on stale messages.
    /// </summary>
    public async Task<int> ReleaseExpiredLocksAsync(CancellationToken ct = default)
    {
        await using var connection = new SqliteConnection(_options.ConnectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE durable_queue
            SET status = 'pending',
                locked_by = NULL,
                locked_until = NULL,
                retry_count = retry_count + 1
            WHERE status = 'processing'
              AND locked_until < @now
            """;

        command.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));

        var affected = await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        if (affected > 0)
        {
            _logger.LogWarning("Released {Count} expired message locks", affected);
        }

        return affected;
    }
}
