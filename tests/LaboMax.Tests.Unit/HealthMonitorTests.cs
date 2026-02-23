using FluentAssertions;
using LaboMax.Core;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace LaboMax.Tests.UnitTests;

/// <summary>
/// Tests for health monitoring options and contracts.
/// </summary>
public class HealthMonitorTests
{
    [Fact]
    public void HealthOptions_ShouldHaveDefaults()
    {
        // Arrange & Act
        var options = new HealthOptions();

        // Assert
        options.CheckIntervalSeconds.Should().Be(30);
        options.CheckInterval.Should().Be(TimeSpan.FromSeconds(30));
        options.CircuitBreakerFailureThreshold.Should().Be(5);
        options.CircuitBreakerOpenDurationSeconds.Should().Be(30);
        options.MemoryPressureThresholdPercent.Should().Be(80);
        options.DeadlockTimeoutMinutes.Should().Be(5);
        options.EnableSelfHealing.Should().BeTrue();
        options.EnableAutoRestart.Should().BeTrue();
        options.MaxRestartsPerMinute.Should().Be(3);
    }

    [Fact]
    public void CircuitBreakerOptions_ShouldHaveDefaults()
    {
        // Arrange & Act
        var options = new CircuitBreakerOptions();

        // Assert
        options.FailureThreshold.Should().Be(5);
        options.OpenDuration.Should().Be(TimeSpan.FromSeconds(30));
        options.HalfOpenTimeout.Should().Be(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void HealthOptions_CircuitBreaker_ShouldBeNested()
    {
        // Arrange & Act
        var options = new HealthOptions();

        // Assert
        options.CircuitBreaker.Should().NotBeNull();
        options.CircuitBreaker.FailureThreshold.Should().Be(5);
    }

    [Fact]
    public void ComponentHealth_ShouldInitializeCorrectly()
    {
        // Arrange & Act
        var health = new ComponentHealth
        {
            Status = HealthState.Healthy,
            Description = "All systems operational",
            LastChecked = DateTimeOffset.UtcNow
        };

        // Assert
        health.Status.Should().Be(HealthState.Healthy);
        health.Description.Should().Be("All systems operational");
        health.LastChecked.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void ComponentHealth_UnhealthyState_ShouldHaveDescription()
    {
        // Arrange & Act
        var health = new ComponentHealth
        {
            Status = HealthState.Unhealthy,
            Description = "Database connection failed",
            LastChecked = DateTimeOffset.UtcNow
        };

        // Assert
        health.Status.Should().Be(HealthState.Unhealthy);
        health.Description.Should().Contain("failed");
    }
}
