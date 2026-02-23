using FluentAssertions;
using LaboMax.Core.Policy;
using LaboMax.Core.Security;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace LaboMax.Tests.UnitTests;

public class PolicyEngineTests
{
    private readonly PolicyEngine _sut;
    private readonly Mock<ISafetyBudgetManager> _safetyBudgetMock;

    public PolicyEngineTests()
    {
        _safetyBudgetMock = new Mock<ISafetyBudgetManager>();
        _safetyBudgetMock
            .Setup(x => x.RequestBudgetAsync(
                It.IsAny<RiskLevel>(),
                It.IsAny<int>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(LaboMax.Shared.Result.Success());

        var options = Options.Create(new PolicyOptions
        {
            BlockedActions = ["dangerous_action"],
            MaxAutoApproveRisk = RiskLevel.Medium
        });

        _sut = new PolicyEngine(
            NullLogger<PolicyEngine>.Instance,
            options,
            _safetyBudgetMock.Object);
    }

    [Fact]
    public async Task EvaluateAsync_WithBlockedAction_ShouldDeny()
    {
        // Arrange
        var action = new ActionInput
        {
            ActionName = "dangerous_action",
            Parameters = new Dictionary<string, object>(),
            IdempotencyKey = Guid.NewGuid(),
            JobId = new JobId(Guid.NewGuid()),
            StepId = StepId.New(),
            Timeout = TimeSpan.FromMinutes(5)
        };

        // Act
        var result = await _sut.EvaluateAsync(action, null!);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.IsAllowed.Should().BeFalse();
        result.Value.PolicyName.Should().Be("BlockList");
    }

    [Fact]
    public async Task EvaluateAsync_WithAllowedAction_ShouldAllow()
    {
        // Arrange
        var action = new ActionInput
        {
            ActionName = "get_messages",
            Parameters = new Dictionary<string, object>(),
            IdempotencyKey = Guid.NewGuid(),
            JobId = new JobId(Guid.NewGuid()),
            StepId = StepId.New(),
            Timeout = TimeSpan.FromMinutes(5)
        };

        // Act
        var result = await _sut.EvaluateAsync(action, null!);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.IsAllowed.Should().BeTrue();
    }

    [Fact]
    public async Task EvaluateAsync_WithDeleteAction_ShouldAssessHighRisk()
    {
        // Arrange
        var action = new ActionInput
        {
            ActionName = "delete_all_files",
            Parameters = new Dictionary<string, object>(),
            IdempotencyKey = Guid.NewGuid(),
            JobId = new JobId(Guid.NewGuid()),
            StepId = StepId.New(),
            Timeout = TimeSpan.FromMinutes(5)
        };

        // Act
        var result = await _sut.EvaluateAsync(action, null!);

        // Assert
        result.IsSuccess.Should().BeTrue();
        ((int)result.Value.RiskLevel).Should().BeGreaterOrEqualTo((int)RiskLevel.High);
    }

    [Fact]
    public async Task EvaluateAsync_WithReadAction_ShouldAssessLowRisk()
    {
        // Arrange
        var action = new ActionInput
        {
            ActionName = "get_users",
            Parameters = new Dictionary<string, object>(),
            IdempotencyKey = Guid.NewGuid(),
            JobId = new JobId(Guid.NewGuid()),
            StepId = StepId.New(),
            Timeout = TimeSpan.FromMinutes(5)
        };

        // Act
        var result = await _sut.EvaluateAsync(action, null!);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.RiskLevel.Should().Be(RiskLevel.Low);
    }

    [Fact]
    public async Task EvaluateAsync_ShouldRequestBudget()
    {
        // Arrange
        var action = new ActionInput
        {
            ActionName = "send_message",
            Parameters = new Dictionary<string, object>(),
            IdempotencyKey = Guid.NewGuid(),
            JobId = new JobId(Guid.NewGuid()),
            StepId = StepId.New(),
            Timeout = TimeSpan.FromMinutes(5)
        };

        // Act
        await _sut.EvaluateAsync(action, null!);

        // Assert
        _safetyBudgetMock.Verify(
            x => x.RequestBudgetAsync(
                It.IsAny<RiskLevel>(),
                It.IsAny<int>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
