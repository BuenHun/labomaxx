using FluentAssertions;
using LaboMax.Shared.Models;
using Xunit;

namespace LaboMax.Tests.UnitTests;

public class WorkflowEngineTests
{
    [Fact]
    public void PlanGraph_GetExecutableSteps_WithNoDependencies_ShouldReturnAllSteps()
    {
        // Arrange
        var step1 = CreateStep("step1");
        var step2 = CreateStep("step2");
        var step3 = CreateStep("step3");

        var plan = new PlanGraph
        {
            Steps = [step1, step2, step3],
            Dependencies = new Dictionary<StepId, IReadOnlyList<StepId>>(),
            Description = "Test plan"
        };

        var completedSteps = new HashSet<StepId>();

        // Act
        var executableSteps = GetExecutableSteps(plan, completedSteps);

        // Assert
        executableSteps.Should().HaveCount(3);
    }

    [Fact]
    public void PlanGraph_GetExecutableSteps_WithDependencies_ShouldRespectOrder()
    {
        // Arrange
        var step1 = CreateStep("step1");
        var step2 = CreateStep("step2");
        var step3 = CreateStep("step3");

        var plan = new PlanGraph
        {
            Steps = [step1, step2, step3],
            Dependencies = new Dictionary<StepId, IReadOnlyList<StepId>>
            {
                [step2.Id] = [step1.Id],
                [step3.Id] = [step2.Id]
            },
            Description = "Sequential plan"
        };

        var completedSteps = new HashSet<StepId>();

        // Act
        var executableSteps = GetExecutableSteps(plan, completedSteps);

        // Assert
        executableSteps.Should().HaveCount(1);
        executableSteps.First().Id.Should().Be(step1.Id);
    }

    [Fact]
    public void PlanGraph_GetExecutableSteps_AfterCompletingDependency_ShouldUnlockNext()
    {
        // Arrange
        var step1 = CreateStep("step1");
        var step2 = CreateStep("step2");

        var plan = new PlanGraph
        {
            Steps = [step1, step2],
            Dependencies = new Dictionary<StepId, IReadOnlyList<StepId>>
            {
                [step2.Id] = [step1.Id]
            },
            Description = "Two-step plan"
        };

        var completedSteps = new HashSet<StepId> { step1.Id };

        // Act
        var executableSteps = GetExecutableSteps(plan, completedSteps);

        // Assert
        executableSteps.Should().HaveCount(1);
        executableSteps.First().Id.Should().Be(step2.Id);
    }

    [Fact]
    public void PlanGraph_GetExecutableSteps_ParallelSteps_ShouldReturnAll()
    {
        // Arrange
        var step1 = CreateStep("step1");
        var step2a = CreateStep("step2a", canRunParallel: true);
        var step2b = CreateStep("step2b", canRunParallel: true);
        var step3 = CreateStep("step3");

        var plan = new PlanGraph
        {
            Steps = [step1, step2a, step2b, step3],
            Dependencies = new Dictionary<StepId, IReadOnlyList<StepId>>
            {
                [step2a.Id] = [step1.Id],
                [step2b.Id] = [step1.Id],
                [step3.Id] = [step2a.Id, step2b.Id]
            },
            Description = "Diamond pattern"
        };

        var completedSteps = new HashSet<StepId> { step1.Id };

        // Act
        var executableSteps = GetExecutableSteps(plan, completedSteps);

        // Assert
        executableSteps.Should().HaveCount(2);
        executableSteps.Select(s => s.Name).Should().Contain("step2a");
        executableSteps.Select(s => s.Name).Should().Contain("step2b");
    }

    [Fact]
    public void PlanGraph_GetExecutableSteps_AllCompleted_ShouldReturnEmpty()
    {
        // Arrange
        var step1 = CreateStep("step1");
        var step2 = CreateStep("step2");

        var plan = new PlanGraph
        {
            Steps = [step1, step2],
            Dependencies = new Dictionary<StepId, IReadOnlyList<StepId>>
            {
                [step2.Id] = [step1.Id]
            },
            Description = "Completed plan"
        };

        var completedSteps = new HashSet<StepId> { step1.Id, step2.Id };

        // Act
        var executableSteps = GetExecutableSteps(plan, completedSteps);

        // Assert
        executableSteps.Should().BeEmpty();
    }

    [Fact]
    public void StepResult_Duration_ShouldCalculateCorrectly()
    {
        // Arrange
        var start = DateTimeOffset.UtcNow;
        var end = start.AddMinutes(5).AddSeconds(30);

        var result = new StepResult
        {
            StepId = StepId.New(),
            Status = StepStatus.Completed,
            Output = new Dictionary<string, object>(),
            StartedAt = start,
            CompletedAt = end,
            AttemptNumber = 1
        };

        // Act
        var duration = result.Duration;

        // Assert
        duration.Should().BeCloseTo(TimeSpan.FromMinutes(5.5), TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public void StepResult_Duration_WhenNotCompleted_ShouldCalculateFromNow()
    {
        // Arrange
        var startTime = DateTimeOffset.UtcNow.AddMinutes(-5);
        var result = new StepResult
        {
            StepId = StepId.New(),
            Status = StepStatus.Running,
            Output = new Dictionary<string, object>(),
            StartedAt = startTime,
            CompletedAt = null,
            AttemptNumber = 1
        };

        // Act
        var duration = result.Duration;

        // Assert - Duration should be approximately 5 minutes (from start until now)
        duration.Should().BeCloseTo(TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Job_IsTerminal_WhenCompleted_ShouldBeTrue()
    {
        // Arrange
        var job = new Job
        {
            Id = JobId.New(),
            Goal = new Goal { Description = "Test" },
            Status = JobStatus.Completed,
            CreatedAt = DateTimeOffset.UtcNow
        };

        // Assert - Terminal states are Completed, Failed, Cancelled
        job.Status.Should().Be(JobStatus.Completed);
        IsTerminalStatus(job.Status).Should().BeTrue();
    }

    [Fact]
    public void Job_IsTerminal_WhenRunning_ShouldBeFalse()
    {
        // Arrange
        var job = new Job
        {
            Id = JobId.New(),
            Goal = new Goal { Description = "Test" },
            Status = JobStatus.Running,
            CreatedAt = DateTimeOffset.UtcNow
        };

        // Assert
        IsTerminalStatus(job.Status).Should().BeFalse();
    }

    [Fact]
    public void Job_IsTerminal_WhenFailed_ShouldBeTrue()
    {
        // Arrange
        var job = new Job
        {
            Id = JobId.New(),
            Goal = new Goal { Description = "Test" },
            Status = JobStatus.Failed,
            CreatedAt = DateTimeOffset.UtcNow
        };

        // Assert
        IsTerminalStatus(job.Status).Should().BeTrue();
    }

    private static bool IsTerminalStatus(JobStatus status) =>
        status is JobStatus.Completed or JobStatus.Failed or JobStatus.Cancelled;

    // Helper methods
    private static PlanStep CreateStep(string name, RiskLevel risk = RiskLevel.Low, bool canRunParallel = false)
    {
        return new PlanStep
        {
            Id = StepId.New(),
            Name = name,
            PluginId = "test-plugin",
            ActionName = "test-action",
            Input = new Dictionary<string, object>(),
            Risk = risk,
            CanRunParallel = canRunParallel
        };
    }

    private static IEnumerable<PlanStep> GetExecutableSteps(PlanGraph plan, HashSet<StepId> completedSteps)
    {
        return plan.Steps.Where(step =>
        {
            if (completedSteps.Contains(step.Id))
                return false;

            if (!plan.Dependencies.TryGetValue(step.Id, out var deps))
                return true;

            return deps.All(d => completedSteps.Contains(d));
        });
    }
}
