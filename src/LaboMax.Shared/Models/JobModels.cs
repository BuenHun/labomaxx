using System.Text.Json.Serialization;

namespace LaboMax.Shared.Models;

/// <summary>
/// Unique identifier for a job.
/// </summary>
[JsonConverter(typeof(JobIdJsonConverter))]
public readonly record struct JobId(Guid Value)
{
    public static JobId New() => new(Guid.NewGuid());
    public static JobId Parse(string value) => new(Guid.Parse(value));
    public override string ToString() => Value.ToString();
}

/// <summary>
/// JSON converter for JobId to support serialization as dictionary keys.
/// Handles both string format (new) and object format {"Value": "guid"} (legacy DB).
/// </summary>
public sealed class JobIdJsonConverter : JsonConverter<JobId>
{
    public override JobId Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        // Handle string format (new)
        if (reader.TokenType == System.Text.Json.JsonTokenType.String)
        {
            var value = reader.GetString();
            return value is not null ? JobId.Parse(value) : default;
        }

        // Handle object format {"Value": "guid"} (legacy DB)
        if (reader.TokenType == System.Text.Json.JsonTokenType.StartObject)
        {
            string? guidValue = null;
            while (reader.Read())
            {
                if (reader.TokenType == System.Text.Json.JsonTokenType.EndObject)
                    break;

                if (reader.TokenType == System.Text.Json.JsonTokenType.PropertyName)
                {
                    var propName = reader.GetString();
                    reader.Read();
                    if (propName == "Value" && reader.TokenType == System.Text.Json.JsonTokenType.String)
                    {
                        guidValue = reader.GetString();
                    }
                }
            }
            return guidValue is not null ? JobId.Parse(guidValue) : default;
        }

        return default;
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, JobId value, System.Text.Json.JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString());
    }

    public override JobId ReadAsPropertyName(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        var value = reader.GetString();
        return value is not null ? JobId.Parse(value) : default;
    }

    public override void WriteAsPropertyName(System.Text.Json.Utf8JsonWriter writer, JobId value, System.Text.Json.JsonSerializerOptions options)
    {
        writer.WritePropertyName(value.ToString());
    }
}

/// <summary>
/// Unique identifier for a workflow step.
/// </summary>
[JsonConverter(typeof(StepIdJsonConverter))]
public readonly record struct StepId(Guid Value)
{
    public static StepId New() => new(Guid.NewGuid());
    public static StepId Parse(string value) => new(Guid.Parse(value));
    public override string ToString() => Value.ToString();
}

/// <summary>
/// JSON converter for StepId to support serialization as dictionary keys.
/// Handles both string format (new) and object format {"Value": "guid"} (legacy DB).
/// </summary>
public sealed class StepIdJsonConverter : JsonConverter<StepId>
{
    public override StepId Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        // Handle string format (new)
        if (reader.TokenType == System.Text.Json.JsonTokenType.String)
        {
            var value = reader.GetString();
            return value is not null ? StepId.Parse(value) : default;
        }

        // Handle object format {"Value": "guid"} (legacy DB)
        if (reader.TokenType == System.Text.Json.JsonTokenType.StartObject)
        {
            string? guidValue = null;
            while (reader.Read())
            {
                if (reader.TokenType == System.Text.Json.JsonTokenType.EndObject)
                    break;

                if (reader.TokenType == System.Text.Json.JsonTokenType.PropertyName)
                {
                    var propName = reader.GetString();
                    reader.Read();
                    if (propName == "Value" && reader.TokenType == System.Text.Json.JsonTokenType.String)
                    {
                        guidValue = reader.GetString();
                    }
                }
            }
            return guidValue is not null ? StepId.Parse(guidValue) : default;
        }

        return default;
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, StepId value, System.Text.Json.JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString());
    }

    public override StepId ReadAsPropertyName(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        var value = reader.GetString();
        return value is not null ? StepId.Parse(value) : default;
    }

    public override void WriteAsPropertyName(System.Text.Json.Utf8JsonWriter writer, StepId value, System.Text.Json.JsonSerializerOptions options)
    {
        writer.WritePropertyName(value.ToString());
    }
}

/// <summary>
/// Represents a user's goal/request to be processed.
/// </summary>
public sealed record Goal
{
    public required string Description { get; init; }
    public string? Context { get; init; }
    public GoalPriority Priority { get; init; } = GoalPriority.Normal;
    public IReadOnlyList<string>? PreferredPlugins { get; init; }
    public IReadOnlyDictionary<string, object>? Metadata { get; init; }
    public DateTimeOffset? Deadline { get; init; }
}

/// <summary>
/// Priority levels for goals.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GoalPriority
{
    Low,
    Normal,
    High,
    Urgent
}

/// <summary>
/// Represents the status of a job.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum JobStatus
{
    Pending,
    Planning,
    Running,
    Paused,
    Completed,
    Failed,
    Cancelled,
    RollingBack
}

/// <summary>
/// Represents a job in the system.
/// </summary>
public sealed record Job
{
    public required JobId Id { get; init; }
    public required Goal Goal { get; init; }
    public JobStatus Status { get; init; } = JobStatus.Pending;
    public PlanGraph? Plan { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public Error? Error { get; init; }
    public IReadOnlyDictionary<string, object>? Output { get; init; }
    public string? TraceId { get; init; }
    public int RetryCount { get; init; }
}

/// <summary>
/// Represents a DAG plan graph.
/// </summary>
public sealed record PlanGraph
{
    public required IReadOnlyList<PlanStep> Steps { get; init; }
    public required IReadOnlyDictionary<StepId, IReadOnlyList<StepId>> Dependencies { get; init; }
    public string? Description { get; init; }
    public TimeSpan? EstimatedDuration { get; init; }
}

/// <summary>
/// Represents a single step in the plan graph.
/// </summary>
public sealed record PlanStep
{
    public required StepId Id { get; init; }
    public required string Name { get; init; }
    public required string PluginId { get; init; }
    public required string ActionName { get; init; }
    public required IReadOnlyDictionary<string, object> Input { get; init; }
    public RiskLevel Risk { get; init; } = RiskLevel.Low;
    public RetryPolicy? RetryPolicy { get; init; }
    public string? RollbackActionName { get; init; }
    public IReadOnlyDictionary<string, object>? RollbackInput { get; init; }
    public VerificationConfig? Verification { get; init; }
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);
    public bool CanRunParallel { get; init; } = true;
}

/// <summary>
/// Risk level for actions.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RiskLevel
{
    Low,       // Read-only operations
    Medium,    // Reversible mutations
    High,      // Irreversible mutations
    HighRisk,  // Alias for High (backward compatibility)
    Critical   // Destructive operations
}

/// <summary>
/// Retry policy configuration.
/// </summary>
public sealed record RetryPolicy
{
    public int MaxAttempts { get; init; } = 3;
    public TimeSpan InitialDelay { get; init; } = TimeSpan.FromSeconds(1);
    public double BackoffMultiplier { get; init; } = 2.0;
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(30);
    public bool AddJitter { get; init; } = true;
    public IReadOnlyList<string>? RetryOnErrorCodes { get; init; }
}

/// <summary>
/// Verification configuration for a step.
/// </summary>
public sealed record VerificationConfig
{
    public string? JsonSchemaRef { get; init; }
    public string? VerificationPluginId { get; init; }
    public string? VerificationActionName { get; init; }
    public IReadOnlyDictionary<string, object>? VerificationInput { get; init; }
    public double? MinConfidenceScore { get; init; }
}

/// <summary>
/// Represents the result of a step execution.
/// </summary>
public sealed record StepResult
{
    public required StepId StepId { get; init; }
    public StepStatus Status { get; init; }
    public IReadOnlyDictionary<string, object>? Output { get; init; }
    public Error? Error { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public TimeSpan Duration => (CompletedAt ?? DateTimeOffset.UtcNow) - StartedAt;
    public int AttemptNumber { get; init; }
}

/// <summary>
/// Status of a workflow step.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StepStatus
{
    Pending,
    Running,
    Completed,
    Failed,
    Skipped,
    RolledBack
}

/// <summary>
/// Represents a workflow run (execution instance of a plan).
/// </summary>
public sealed record WorkflowRun
{
    public required Guid RunId { get; init; }
    public required JobId JobId { get; init; }
    public required PlanGraph Plan { get; init; }
    public WorkflowRunStatus Status { get; init; }
    public IReadOnlyList<StepResult> StepResults { get; init; } = [];
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public IReadOnlyDictionary<string, object>? FinalOutput { get; init; }
    public Error? Error { get; init; }
}

/// <summary>
/// Status of a workflow run.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WorkflowRunStatus
{
    Pending,
    Running,
    Completed,
    Failed,
    Cancelled,
    RollingBack,
    PartiallyCompleted
}
