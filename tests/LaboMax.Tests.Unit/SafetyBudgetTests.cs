using FluentAssertions;
using LaboMax.Core;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace LaboMax.Tests.UnitTests;

/// <summary>
/// Tests for safety budget options and configuration.
/// </summary>
public class SafetyBudgetTests
{
    [Fact]
    public void SecurityOptions_ShouldHaveDefaults()
    {
        // Arrange & Act
        var options = new SecurityOptions();

        // Assert
        options.EnableZeroTrust.Should().BeTrue();
        options.RequirePluginSignatures.Should().BeTrue();
        options.EnableLlmFirewall.Should().BeTrue();
        options.UseMtls.Should().BeFalse();
    }

    [Fact]
    public void SafetyBudgetOptions_ShouldHaveDefaults()
    {
        // Arrange & Act
        var options = new SafetyBudgetOptions();

        // Assert
        options.MaxFileDeletionsPerDay.Should().Be(100);
        options.MaxEmailSendsPerHour.Should().Be(50);
        options.MaxApiMutationsPerMinute.Should().Be(100);
        options.MaxCostPerOperation.Should().Be(10m);
        options.RequireApprovalForHighRisk.Should().BeTrue();
        options.RequireApprovalForCriticalRisk.Should().BeTrue();
    }

    [Fact]
    public void DailyBudgetConfig_ShouldHaveDefaults()
    {
        // Arrange & Act
        var config = new DailyBudgetConfig();

        // Assert
        config.LowRisk.Should().Be(1000);
        config.MediumRisk.Should().Be(100);
        config.HighRisk.Should().Be(10);
        config.CriticalRisk.Should().Be(3);
    }

    [Fact]
    public void SecurityOptions_DailyBudget_ShouldBeNested()
    {
        // Arrange & Act
        var options = new SecurityOptions();

        // Assert
        options.DailyBudget.Should().NotBeNull();
        options.DailyBudget.LowRisk.Should().Be(1000);
    }

    [Fact]
    public void SecurityOptions_SafetyBudget_ShouldBeNested()
    {
        // Arrange & Act
        var options = new SecurityOptions();

        // Assert
        options.SafetyBudget.Should().NotBeNull();
        options.SafetyBudget.MaxFileDeletionsPerDay.Should().Be(100);
    }

    [Fact]
    public void RiskLevel_ShouldHaveCorrectOrdering()
    {
        // Assert - RiskLevel starts at Low (no None value in Shared model)
        ((int)RiskLevel.Low).Should().BeLessThan((int)RiskLevel.Medium);
        ((int)RiskLevel.Medium).Should().BeLessThan((int)RiskLevel.High);
        ((int)RiskLevel.High).Should().BeLessThan((int)RiskLevel.Critical);
    }
}
