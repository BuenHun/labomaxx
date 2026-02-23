using FluentAssertions;
using LaboMax.Core;
using LaboMax.Core.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace LaboMax.Tests.UnitTests;

/// <summary>
/// Tests for SqliteDurableQueue and DatabaseOptions.
/// Tests the configuration contracts and defaults.
/// Integration tests for actual queue operations are in LaboMax.Tests.Integration.
/// </summary>
public class DurableQueueTests
{

    [Fact]
    public void DatabaseOptions_ShouldHaveDefaults()
    {
        // Arrange & Act
        var options = new DatabaseOptions();

        // Assert
        options.EnableWalMode.Should().BeTrue();
        options.DefaultMaxRetries.Should().Be(3);
        options.AuditLogRetentionDays.Should().Be(90);
        options.CompletedJobRetentionDays.Should().Be(30);
    }

    [Fact]
    public void DatabaseOptions_ConnectionString_ShouldNotBeEmpty()
    {
        // Arrange & Act
        var options = new DatabaseOptions();

        // Assert
        options.ConnectionString.Should().NotBeNullOrEmpty();
        options.ConnectionString.Should().Contain("Data Source=");
    }
}
