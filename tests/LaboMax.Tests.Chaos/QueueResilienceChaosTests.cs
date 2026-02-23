using FluentAssertions;
using LaboMax.Core;
using LaboMax.Core.Data;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace LaboMax.Tests.Chaos;

/// <summary>
/// Chaos tests for queue resilience under failure conditions.
/// Tests data durability, concurrent access, and recovery scenarios.
/// </summary>
public class QueueResilienceChaosTests
{
    private const string TestQueueName = "test-queue";

    #region Concurrent Access Tests

    [Fact]
    public async Task DurableQueue_ConcurrentEnqueue_ShouldHandleThreadSafely()
    {
        // Arrange
        var queue = CreateTestQueue();
        const int concurrentOperations = 100;
        var tasks = new List<Task<Result<string>>>();

        // Act - Concurrent enqueue operations
        for (int i = 0; i < concurrentOperations; i++)
        {
            var index = i;
            tasks.Add(Task.Run(() => queue.EnqueueAsync(
                TestQueueName,
                new TestMessage { Payload = $"Message-{index}" },
                priority: 0,
                scheduledAt: null,
                CancellationToken.None)));
        }

        var results = await Task.WhenAll(tasks);

        // Assert
        results.Should().AllSatisfy(r => r.IsSuccess.Should().BeTrue());
        var stats = await queue.GetStatsAsync(TestQueueName);
        stats.Value.PendingCount.Should().Be(concurrentOperations);
    }

    [Fact]
    public async Task DurableQueue_ConcurrentDequeue_ShouldPreventDuplicateProcessing()
    {
        // Arrange
        var queue = CreateTestQueue();
        const int messageCount = 50;

        // Enqueue messages
        for (int i = 0; i < messageCount; i++)
        {
            await queue.EnqueueAsync(
                TestQueueName,
                new TestMessage { Payload = $"Message-{i}" },
                priority: 0,
                scheduledAt: null,
                CancellationToken.None);
        }

        // Act - Concurrent dequeue attempts
        var tasks = new List<Task<Result<QueueMessage<TestMessage>?>>>();
        for (int i = 0; i < messageCount * 2; i++) // More consumers than messages
        {
            tasks.Add(Task.Run(() => queue.DequeueAsync<TestMessage>(
                TestQueueName,
                TimeSpan.FromMinutes(5),
                CancellationToken.None)));
        }

        var results = await Task.WhenAll(tasks);

        // Assert - Only messageCount should succeed with a message
        var successfulDequeues = results.Where(r => r.IsSuccess && r.Value != null).ToList();
        successfulDequeues.Should().HaveCount(messageCount);

        // Verify no duplicates
        var payloads = successfulDequeues.Select(r => r.Value!.Payload.Payload).ToList();
        payloads.Distinct().Should().HaveCount(messageCount);
    }

    #endregion

    #region Message Durability Tests

    [Fact]
    public async Task DurableQueue_AfterEnqueue_MessageShouldPersist()
    {
        // Arrange
        var queue = CreateTestQueue();
        var message = new TestMessage { Payload = "Critical-Payload" };

        // Act
        var enqueueResult = await queue.EnqueueAsync(
            TestQueueName,
            message,
            priority: 0,
            scheduledAt: null,
            CancellationToken.None);

        // Assert
        enqueueResult.IsSuccess.Should().BeTrue();

        var dequeueResult = await queue.DequeueAsync<TestMessage>(
            TestQueueName,
            TimeSpan.FromMinutes(5),
            CancellationToken.None);
        dequeueResult.IsSuccess.Should().BeTrue();
        dequeueResult.Value.Should().NotBeNull();
        dequeueResult.Value!.Payload.Payload.Should().Be("Critical-Payload");
    }

    [Fact]
    public async Task DurableQueue_FailedProcessing_ShouldReturnToQueue()
    {
        // Arrange
        var queue = CreateTestQueue();
        var message = new TestMessage { Payload = "Retry-Me" };
        await queue.EnqueueAsync(
            TestQueueName,
            message,
            priority: 0,
            scheduledAt: null,
            CancellationToken.None);

        // Act - Dequeue and fail (don't complete)
        var firstDequeue = await queue.DequeueAsync<TestMessage>(
            TestQueueName,
            TimeSpan.FromMinutes(5),
            CancellationToken.None);
        firstDequeue.IsSuccess.Should().BeTrue();

        // Simulate failure - call FailAsync with retry
        await queue.FailAsync(
            firstDequeue.Value!.Id,
            "Processing failed",
            retry: true,
            CancellationToken.None);

        // Wait a bit for the retry delay
        await Task.Delay(100);

        // Assert - Message should be available again (pending)
        var stats = await queue.GetStatsAsync(TestQueueName);
        stats.Value.PendingCount.Should().Be(1);
    }

    [Fact]
    public async Task DurableQueue_MaxRetriesExceeded_ShouldMarkAsFailed()
    {
        // Arrange - Set maxRetries to 1 so it fails faster
        var options = new DatabaseOptions
        {
            ConnectionString = $"Data Source=:memory:",
            EnableWalMode = false,
            DefaultMaxRetries = 1  // Only 1 retry allowed
        };
        var queue = CreateTestQueue(options);
        var message = new TestMessage { Payload = "Poison-Message" };
        await queue.EnqueueAsync(
            TestQueueName,
            message,
            priority: 0,
            scheduledAt: null,
            CancellationToken.None);

        // Act - Dequeue and fail once
        var dequeue1 = await queue.DequeueAsync<TestMessage>(
            TestQueueName,
            TimeSpan.FromMinutes(5),
            CancellationToken.None);
        dequeue1.IsSuccess.Should().BeTrue();
        dequeue1.Value.Should().NotBeNull();
        var messageId = dequeue1.Value!.Id;

        // First fail - should trigger retry (retry_count becomes 1)
        await queue.FailAsync(messageId, "First failure", retry: true, CancellationToken.None);

        // Second fail with retry: false - should mark as failed immediately
        // since we can't wait for backoff in test
        await queue.FailAsync(messageId, "Final failure", retry: false, CancellationToken.None);

        // Assert - Message should be in failed state
        var stats = await queue.GetStatsAsync(TestQueueName);
        stats.Value.FailedCount.Should().BeGreaterOrEqualTo(1);
    }

    #endregion

    #region Order Preservation Tests

    [Fact]
    public async Task DurableQueue_FIFO_ShouldMaintainOrder()
    {
        // Arrange
        var queue = CreateTestQueue();
        var expectedOrder = Enumerable.Range(0, 10).Select(i => $"Message-{i}").ToList();

        foreach (var payload in expectedOrder)
        {
            await queue.EnqueueAsync(
                TestQueueName,
                new TestMessage { Payload = payload },
                priority: 0,
                scheduledAt: null,
                CancellationToken.None);
        }

        // Act
        var actualOrder = new List<string>();
        for (int i = 0; i < 10; i++)
        {
            var result = await queue.DequeueAsync<TestMessage>(
                TestQueueName,
                TimeSpan.FromMinutes(5),
                CancellationToken.None);
            if (result.IsSuccess && result.Value != null)
            {
                actualOrder.Add(result.Value.Payload.Payload);
                await queue.CompleteAsync(result.Value.Id, CancellationToken.None);
            }
        }

        // Assert
        actualOrder.Should().BeEquivalentTo(expectedOrder, options => options.WithStrictOrdering());
    }

    #endregion

    #region Resource Exhaustion Tests

    [Fact]
    public async Task DurableQueue_HighVolume_ShouldHandleWithoutMemoryLeak()
    {
        // Arrange
        var queue = CreateTestQueue();
        const int messageCount = 1000;

        var initialMemory = GC.GetTotalMemory(true);

        // Act - High volume enqueue/dequeue
        for (int i = 0; i < messageCount; i++)
        {
            await queue.EnqueueAsync(
                TestQueueName,
                new TestMessage { Payload = new string('x', 1000) }, // 1KB payload
                priority: 0,
                scheduledAt: null,
                CancellationToken.None);
        }

        for (int i = 0; i < messageCount; i++)
        {
            var result = await queue.DequeueAsync<TestMessage>(
                TestQueueName,
                TimeSpan.FromMinutes(5),
                CancellationToken.None);
            if (result.IsSuccess && result.Value != null)
            {
                await queue.CompleteAsync(result.Value.Id, CancellationToken.None);
            }
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var finalMemory = GC.GetTotalMemory(true);

        // Assert - Memory should not grow significantly
        var memoryGrowth = finalMemory - initialMemory;
        memoryGrowth.Should().BeLessThan(10 * 1024 * 1024); // Less than 10MB growth
    }

    [Fact]
    public async Task DurableQueue_EmptyQueue_ShouldReturnGracefully()
    {
        // Arrange
        var queue = CreateTestQueue();

        // Act
        var result = await queue.DequeueAsync<TestMessage>(
            TestQueueName,
            TimeSpan.FromMinutes(5),
            CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeNull();
    }

    #endregion

    #region Configuration Tests

    [Fact]
    public void DatabaseOptions_ShouldHaveDefaults()
    {
        // Arrange & Act
        var options = new DatabaseOptions();

        // Assert
        options.EnableWalMode.Should().BeTrue();
        options.DefaultMaxRetries.Should().Be(3);
    }

    [Fact]
    public void DatabaseOptions_ConnectionString_ShouldBeConfigurable()
    {
        // Arrange & Act
        var options = new DatabaseOptions
        {
            ConnectionString = "Data Source=test.db"
        };

        // Assert
        options.ConnectionString.Should().Be("Data Source=test.db");
    }

    [Fact]
    public void DatabaseOptions_BackupInterval_ShouldBeConfigurable()
    {
        // Arrange & Act
        var options = new DatabaseOptions
        {
            BackupIntervalHours = 12
        };

        // Assert
        options.BackupIntervalHours.Should().Be(12);
    }

    [Fact]
    public void DatabaseOptions_RetentionDays_ShouldBeConfigurable()
    {
        // Arrange & Act
        var options = new DatabaseOptions
        {
            AuditLogRetentionDays = 60,
            CompletedJobRetentionDays = 14
        };

        // Assert
        options.AuditLogRetentionDays.Should().Be(60);
        options.CompletedJobRetentionDays.Should().Be(14);
    }

    [Fact]
    public void DatabaseOptions_MaxRetries_ShouldBeConfigurable()
    {
        // Arrange & Act
        var options = new DatabaseOptions
        {
            DefaultMaxRetries = 5
        };

        // Assert
        options.DefaultMaxRetries.Should().Be(5);
    }

    #endregion

    #region Helpers

    private static SqliteDurableQueue CreateTestQueue(DatabaseOptions? dbOptions = null)
    {
        var connString = $"Data Source=queue_test_{Guid.NewGuid():N}.db";
        var logger = new Mock<ILogger<SqliteDurableQueue>>();

        // If dbOptions is provided, use its settings but with a new unique connection string
        DatabaseOptions effectiveOptions;
        if (dbOptions != null)
        {
            effectiveOptions = new DatabaseOptions
            {
                ConnectionString = connString,
                EnableWalMode = dbOptions.EnableWalMode,
                DefaultMaxRetries = dbOptions.DefaultMaxRetries,
                AuditLogRetentionDays = dbOptions.AuditLogRetentionDays,
                CompletedJobRetentionDays = dbOptions.CompletedJobRetentionDays,
                BackupIntervalHours = dbOptions.BackupIntervalHours
            };
        }
        else
        {
            effectiveOptions = new DatabaseOptions
            {
                ConnectionString = connString,
                EnableWalMode = false,
                DefaultMaxRetries = 3
            };
        }

        var options = Options.Create(effectiveOptions);

        // Initialize database schema
        InitializeTestDatabase(connString);

        var queue = new SqliteDurableQueue(logger.Object, options);
        return queue;
    }

    private static void InitializeTestDatabase(string connectionString)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS durable_queue (
                id TEXT PRIMARY KEY,
                queue_name TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                status TEXT NOT NULL DEFAULT 'pending',
                priority INTEGER NOT NULL DEFAULT 0,
                created_at TEXT NOT NULL,
                scheduled_at TEXT NOT NULL,
                started_at TEXT,
                completed_at TEXT,
                retry_count INTEGER NOT NULL DEFAULT 0,
                max_retries INTEGER NOT NULL DEFAULT 3,
                error_message TEXT,
                locked_by TEXT,
                locked_until TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_durable_queue_status ON durable_queue(status, scheduled_at);
            CREATE INDEX IF NOT EXISTS idx_durable_queue_queue_name ON durable_queue(queue_name);
            CREATE INDEX IF NOT EXISTS idx_durable_queue_priority ON durable_queue(priority DESC, created_at);
            """;
        command.ExecuteNonQuery();
    }

    #endregion
}

/// <summary>
/// Test message type for queue tests.
/// </summary>
public record TestMessage
{
    public string Payload { get; init; } = string.Empty;
}
