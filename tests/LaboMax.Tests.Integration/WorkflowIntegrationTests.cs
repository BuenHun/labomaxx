using FluentAssertions;
using LaboMax.Shared.Models;
using Xunit;

namespace LaboMax.Tests.Integration;

public class WorkflowIntegrationTests
{
    [Fact]
    public void PlanGraph_ShouldBuildCorrectDAG()
    {
        // Arrange
        var step1 = new PlanStep
        {
            Id = StepId.New(),
            Name = "Step 1",
            PluginId = "test-plugin",
            ActionName = "action1",
            Input = new Dictionary<string, object>(),
            Risk = RiskLevel.Low,
            CanRunParallel = true
        };

        var step2 = new PlanStep
        {
            Id = StepId.New(),
            Name = "Step 2",
            PluginId = "test-plugin",
            ActionName = "action2",
            Input = new Dictionary<string, object>(),
            Risk = RiskLevel.Low,
            CanRunParallel = true
        };

        var step3 = new PlanStep
        {
            Id = StepId.New(),
            Name = "Step 3",
            PluginId = "test-plugin",
            ActionName = "action3",
            Input = new Dictionary<string, object>(),
            Risk = RiskLevel.Low,
            CanRunParallel = false
        };

        var plan = new PlanGraph
        {
            Steps = [step1, step2, step3],
            Dependencies = new Dictionary<StepId, IReadOnlyList<StepId>>
            {
                [step3.Id] = [step1.Id, step2.Id]
            },
            Description = "Test plan"
        };

        // Assert
        plan.Steps.Should().HaveCount(3);
        plan.Dependencies.Should().ContainKey(step3.Id);
        plan.Dependencies[step3.Id].Should().Contain(step1.Id);
        plan.Dependencies[step3.Id].Should().Contain(step2.Id);
    }

    [Fact]
    public void StepResult_ShouldTrackDuration()
    {
        // Arrange
        var startTime = DateTimeOffset.UtcNow.AddSeconds(-5);
        var endTime = DateTimeOffset.UtcNow;

        var result = new StepResult
        {
            StepId = StepId.New(),
            Status = StepStatus.Completed,
            Output = new Dictionary<string, object> { ["result"] = "success" },
            StartedAt = startTime,
            CompletedAt = endTime,
            AttemptNumber = 1
        };

        // Assert
        result.Duration.Should().BeCloseTo(TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public void Job_StatusTransitions_ShouldBeValid()
    {
        // Arrange
        var job = new Job
        {
            Id = JobId.New(),
            Goal = new Goal { Description = "Test goal" },
            Status = JobStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow
        };

        // Assert - valid initial state
        job.Status.Should().Be(JobStatus.Pending);

        // Transition to planning
        job = job with { Status = JobStatus.Planning };
        job.Status.Should().Be(JobStatus.Planning);

        // Transition to running
        job = job with { Status = JobStatus.Running, StartedAt = DateTimeOffset.UtcNow };
        job.Status.Should().Be(JobStatus.Running);
        job.StartedAt.Should().NotBeNull();

        // Transition to completed
        job = job with { Status = JobStatus.Completed, CompletedAt = DateTimeOffset.UtcNow };
        job.Status.Should().Be(JobStatus.Completed);
        job.CompletedAt.Should().NotBeNull();
    }
}
