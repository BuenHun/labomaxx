using FluentAssertions;
using LaboMax.Core;
using LaboMax.Core.Data;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace LaboMax.Tests.UnitTests;

/// <summary>
/// Tests for SqliteAuditLog.
/// Note: These tests verify the options and basic contracts.
/// Full integration tests would require database setup.
/// </summary>
public class AuditLogTests
{
    [Fact]
    public void DatabaseOptions_ShouldHaveDefaults()
    {
        // Arrange & Act
        var options = new DatabaseOptions();

        // Assert
        options.AuditLogRetentionDays.Should().Be(90);
        options.EnableWalMode.Should().BeTrue();
    }

    [Fact]
    public void AuditEvent_ShouldInitializeCorrectly()
    {
        // Arrange & Act
        var entry = new AuditEvent
        {
            Id = Guid.NewGuid(),
            EventType = AuditEventType.PluginActionCompleted,
            Source = "worker-1",
            Description = "Action executed",
            ActionName = "execute",
            PluginId = "plugin:test",
            Metadata = new Dictionary<string, object> { ["key"] = "value" },
            IsSuccess = true
        };

        // Assert
        entry.Id.Should().NotBeEmpty();
        entry.EventType.Should().Be(AuditEventType.PluginActionCompleted);
        entry.Source.Should().Be("worker-1");
        entry.Description.Should().Be("Action executed");
        entry.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void AuditQuery_ShouldInitializeWithDefaults()
    {
        // Arrange & Act
        var query = new AuditQuery
        {
            Source = "worker-1"
        };

        // Assert
        query.Source.Should().Be("worker-1");
        query.Limit.Should().Be(100); // Default value
        query.EventTypes.Should().BeNull();
    }

    [Fact]
    public void AuditQuery_WithEventTypes_ShouldStoreCorrectly()
    {
        // Arrange & Act
        var query = new AuditQuery
        {
            EventTypes = [AuditEventType.JobStarted, AuditEventType.JobCompleted]
        };

        // Assert
        query.EventTypes.Should().HaveCount(2);
        query.EventTypes.Should().Contain(AuditEventType.JobStarted);
        query.EventTypes.Should().Contain(AuditEventType.JobCompleted);
    }

    [Fact]
    public void AuditQuery_WithTimeRange_ShouldStoreCorrectly()
    {
        // Arrange
        var since = DateTimeOffset.UtcNow.AddHours(-1);
        var until = DateTimeOffset.UtcNow;

        // Act
        var query = new AuditQuery
        {
            Since = since,
            Until = until
        };

        // Assert
        query.Since.Should().Be(since);
        query.Until.Should().Be(until);
    }
}
