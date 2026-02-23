using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace LaboMax.Core.Services;

/// <summary>
/// Scheduler 서비스 - Cron 기반 스케줄링과 Heartbeat 지원.
/// OpenClaw 스타일의 자동 실행 스케줄러.
/// </summary>
public sealed class SchedulerService : BackgroundService, ISchedulerService
{
    private readonly ILogger<SchedulerService> _logger;
    private readonly IDurableQueue _queue;
    private readonly ConcurrentDictionary<Guid, ScheduledTask> _scheduledTasks = new();
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _heartbeats = new();
    private readonly TimeSpan _checkInterval = TimeSpan.FromSeconds(1);

    public SchedulerService(ILogger<SchedulerService> logger, IDurableQueue queue)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Scheduler service started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckScheduledTasksAsync(stoppingToken);
                await Task.Delay(_checkInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in scheduler loop");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }

        _logger.LogInformation("Scheduler service stopping");
    }

    #region Cron Scheduling

    /// <summary>
    /// Cron 스케줄로 작업을 등록합니다.
    /// </summary>
    public Result<Guid> ScheduleCron(string name, string cronExpression, Goal goal, Dictionary<string, object>? metadata = null)
    {
        try
        {
            if (!ValidateCronExpression(cronExpression))
                return Error.Validation($"Invalid cron expression: {cronExpression}");

            var taskId = Guid.NewGuid();
            var task = new ScheduledTask(
                Id: taskId,
                Name: name,
                Type: ScheduleType.Cron,
                CronExpression: cronExpression,
                IntervalMs: null,
                Goal: goal,
                Metadata: metadata ?? new(),
                CreatedAt: DateTimeOffset.UtcNow,
                LastRunAt: null,
                NextRunAt: GetNextCronTime(cronExpression),
                IsEnabled: true,
                RunCount: 0
            );

            _scheduledTasks[taskId] = task;
            _logger.LogInformation("Scheduled cron task '{Name}' ({Id}): {Cron}", name, taskId, cronExpression);

            return Result<Guid>.Success(taskId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to schedule cron task");
            return Error.External($"Failed to schedule: {ex.Message}");
        }
    }

    /// <summary>
    /// 지정된 간격으로 반복 실행 작업을 등록합니다.
    /// </summary>
    public Result<Guid> ScheduleInterval(string name, TimeSpan interval, Goal goal, Dictionary<string, object>? metadata = null)
    {
        try
        {
            if (interval <= TimeSpan.Zero)
                return Error.Validation("Interval must be positive");

            var taskId = Guid.NewGuid();
            var task = new ScheduledTask(
                Id: taskId,
                Name: name,
                Type: ScheduleType.Interval,
                CronExpression: null,
                IntervalMs: (long)interval.TotalMilliseconds,
                Goal: goal,
                Metadata: metadata ?? new(),
                CreatedAt: DateTimeOffset.UtcNow,
                LastRunAt: null,
                NextRunAt: DateTimeOffset.UtcNow.Add(interval),
                IsEnabled: true,
                RunCount: 0
            );

            _scheduledTasks[taskId] = task;
            _logger.LogInformation("Scheduled interval task '{Name}' ({Id}): every {Interval}", name, taskId, interval);

            return Result<Guid>.Success(taskId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to schedule interval task");
            return Error.External($"Failed to schedule: {ex.Message}");
        }
    }

    /// <summary>
    /// 특정 시간에 한 번 실행되는 작업을 등록합니다.
    /// </summary>
    public Result<Guid> ScheduleOnce(string name, DateTimeOffset runAt, Goal goal, Dictionary<string, object>? metadata = null)
    {
        try
        {
            if (runAt <= DateTimeOffset.UtcNow)
                return Error.Validation("Run time must be in the future");

            var taskId = Guid.NewGuid();
            var task = new ScheduledTask(
                Id: taskId,
                Name: name,
                Type: ScheduleType.Once,
                CronExpression: null,
                IntervalMs: null,
                Goal: goal,
                Metadata: metadata ?? new(),
                CreatedAt: DateTimeOffset.UtcNow,
                LastRunAt: null,
                NextRunAt: runAt,
                IsEnabled: true,
                RunCount: 0
            );

            _scheduledTasks[taskId] = task;
            _logger.LogInformation("Scheduled one-time task '{Name}' ({Id}): at {Time}", name, taskId, runAt);

            return Result<Guid>.Success(taskId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to schedule one-time task");
            return Error.External($"Failed to schedule: {ex.Message}");
        }
    }

    #endregion

    #region Heartbeat

    /// <summary>
    /// Heartbeat를 시작합니다 - 주기적으로 상태 체크 및 콜백 실행.
    /// </summary>
    public Result<Guid> StartHeartbeat(string name, TimeSpan interval, Func<CancellationToken, Task<bool>> healthCheck, Action<bool>? onStatusChange = null)
    {
        try
        {
            var heartbeatId = Guid.NewGuid();
            var cts = new CancellationTokenSource();
            _heartbeats[heartbeatId] = cts;

            _ = RunHeartbeatAsync(heartbeatId, name, interval, healthCheck, onStatusChange, cts.Token);

            _logger.LogInformation("Started heartbeat '{Name}' ({Id}): every {Interval}", name, heartbeatId, interval);

            return Result<Guid>.Success(heartbeatId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start heartbeat");
            return Error.External($"Failed to start heartbeat: {ex.Message}");
        }
    }

    /// <summary>
    /// Heartbeat를 중지합니다.
    /// </summary>
    public Result<Unit> StopHeartbeat(Guid heartbeatId)
    {
        if (_heartbeats.TryRemove(heartbeatId, out var cts))
        {
            cts.Cancel();
            cts.Dispose();
            _logger.LogInformation("Stopped heartbeat {Id}", heartbeatId);
            return Result<Unit>.Success(Unit.Value);
        }

        return Error.NotFound($"Heartbeat not found: {heartbeatId}");
    }

    private async Task RunHeartbeatAsync(
        Guid id,
        string name,
        TimeSpan interval,
        Func<CancellationToken, Task<bool>> healthCheck,
        Action<bool>? onStatusChange,
        CancellationToken ct)
    {
        bool? lastStatus = null;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var isHealthy = await healthCheck(ct);

                if (lastStatus != isHealthy)
                {
                    _logger.LogInformation("Heartbeat '{Name}' status changed: {Status}", name, isHealthy ? "Healthy" : "Unhealthy");
                    onStatusChange?.Invoke(isHealthy);
                    lastStatus = isHealthy;
                }

                await Task.Delay(interval, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Heartbeat '{Name}' check failed", name);
                if (lastStatus != false)
                {
                    onStatusChange?.Invoke(false);
                    lastStatus = false;
                }
                await Task.Delay(interval, ct);
            }
        }
    }

    #endregion

    #region Task Management

    /// <summary>
    /// 스케줄된 작업을 취소합니다.
    /// </summary>
    public Result<Unit> CancelScheduledTask(Guid taskId)
    {
        if (_scheduledTasks.TryRemove(taskId, out var task))
        {
            _logger.LogInformation("Cancelled scheduled task '{Name}' ({Id})", task.Name, taskId);
            return Result<Unit>.Success(Unit.Value);
        }

        return Error.NotFound($"Scheduled task not found: {taskId}");
    }

    /// <summary>
    /// 스케줄된 작업을 활성화/비활성화합니다.
    /// </summary>
    public Result<Unit> SetTaskEnabled(Guid taskId, bool enabled)
    {
        if (_scheduledTasks.TryGetValue(taskId, out var task))
        {
            _scheduledTasks[taskId] = task with { IsEnabled = enabled };
            _logger.LogInformation("{Action} scheduled task '{Name}' ({Id})",
                enabled ? "Enabled" : "Disabled", task.Name, taskId);
            return Result<Unit>.Success(Unit.Value);
        }

        return Error.NotFound($"Scheduled task not found: {taskId}");
    }

    /// <summary>
    /// 모든 스케줄된 작업 목록을 가져옵니다.
    /// </summary>
    public Result<IReadOnlyList<ScheduledTask>> GetScheduledTasks()
    {
        return Result<IReadOnlyList<ScheduledTask>>.Success(_scheduledTasks.Values.ToList());
    }

    /// <summary>
    /// 모든 활성 Heartbeat 목록을 가져옵니다.
    /// </summary>
    public Result<IReadOnlyList<Guid>> GetActiveHeartbeats()
    {
        return Result<IReadOnlyList<Guid>>.Success(_heartbeats.Keys.ToList());
    }

    #endregion

    #region Private Methods

    private async Task CheckScheduledTasksAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var kvp in _scheduledTasks)
        {
            var task = kvp.Value;

            if (!task.IsEnabled || task.NextRunAt == null || task.NextRunAt > now)
                continue;

            try
            {
                // 작업 실행
                await ExecuteScheduledTaskAsync(task, ct);

                // 다음 실행 시간 계산
                var updatedTask = task with
                {
                    LastRunAt = now,
                    RunCount = task.RunCount + 1,
                    NextRunAt = CalculateNextRunTime(task)
                };

                // 일회성 작업이면 제거, 아니면 업데이트
                if (task.Type == ScheduleType.Once)
                {
                    _scheduledTasks.TryRemove(task.Id, out _);
                    _logger.LogInformation("One-time task '{Name}' completed and removed", task.Name);
                }
                else
                {
                    _scheduledTasks[task.Id] = updatedTask;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to execute scheduled task '{Name}'", task.Name);
            }
        }
    }

    private async Task ExecuteScheduledTaskAsync(ScheduledTask task, CancellationToken ct)
    {
        _logger.LogInformation("Executing scheduled task '{Name}' ({Id})", task.Name, task.Id);

        var job = new Job
        {
            Id = new JobId(Guid.NewGuid()),
            Goal = task.Goal,
            Status = JobStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow
        };

        var result = await _queue.EnqueueAsync("jobs", job, ct: ct);

        if (result.IsSuccess)
        {
            _logger.LogInformation("Scheduled task '{Name}' queued job {JobId}", task.Name, job.Id);
        }
        else
        {
            _logger.LogWarning("Failed to queue job for scheduled task '{Name}': {Error}", task.Name, result.Error.Message);
        }
    }

    private DateTimeOffset? CalculateNextRunTime(ScheduledTask task)
    {
        return task.Type switch
        {
            ScheduleType.Cron => task.CronExpression != null ? GetNextCronTime(task.CronExpression) : null,
            ScheduleType.Interval => task.IntervalMs.HasValue
                ? DateTimeOffset.UtcNow.AddMilliseconds(task.IntervalMs.Value)
                : null,
            ScheduleType.Once => null,
            _ => null
        };
    }

    private bool ValidateCronExpression(string cron)
    {
        // 간단한 cron 검증 (5 또는 6 필드)
        var parts = cron.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length is 5 or 6;
    }

    private DateTimeOffset GetNextCronTime(string cronExpression)
    {
        // 간단한 cron 파서 - 실제 구현에서는 NCrontab 등 사용 권장
        var parts = cronExpression.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var now = DateTimeOffset.UtcNow;

        // 기본적으로 다음 분부터 체크
        var next = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, TimeSpan.Zero)
            .AddMinutes(1);

        // 간단한 구현: 최대 1년 내에서 다음 실행 시간 찾기
        for (int i = 0; i < 525600; i++) // 1년 = ~525600분
        {
            if (MatchesCron(next, parts))
                return next;
            next = next.AddMinutes(1);
        }

        return now.AddDays(1); // 폴백
    }

    private bool MatchesCron(DateTimeOffset dt, string[] parts)
    {
        // 분(0-59), 시(0-23), 일(1-31), 월(1-12), 요일(0-6)
        if (parts.Length < 5) return false;

        return MatchesCronField(parts[0], dt.Minute, 0, 59) &&
               MatchesCronField(parts[1], dt.Hour, 0, 23) &&
               MatchesCronField(parts[2], dt.Day, 1, 31) &&
               MatchesCronField(parts[3], dt.Month, 1, 12) &&
               MatchesCronField(parts[4], (int)dt.DayOfWeek, 0, 6);
    }

    private bool MatchesCronField(string field, int value, int min, int max)
    {
        if (field == "*") return true;

        // */n 형식
        if (field.StartsWith("*/"))
        {
            if (int.TryParse(field[2..], out var step))
                return value % step == 0;
        }

        // 범위 (n-m)
        if (field.Contains('-'))
        {
            var rangeParts = field.Split('-');
            if (rangeParts.Length == 2 &&
                int.TryParse(rangeParts[0], out var start) &&
                int.TryParse(rangeParts[1], out var end))
            {
                return value >= start && value <= end;
            }
        }

        // 리스트 (n,m,o)
        if (field.Contains(','))
        {
            var values = field.Split(',');
            foreach (var v in values)
            {
                if (int.TryParse(v.Trim(), out var listVal) && listVal == value)
                    return true;
            }
            return false;
        }

        // 단일 값
        if (int.TryParse(field, out var exactVal))
            return exactVal == value;

        return false;
    }

    #endregion

    public override void Dispose()
    {
        foreach (var cts in _heartbeats.Values)
        {
            cts.Cancel();
            cts.Dispose();
        }
        _heartbeats.Clear();
        base.Dispose();
    }
}

#region Interfaces & Types

public interface ISchedulerService
{
    Result<Guid> ScheduleCron(string name, string cronExpression, Goal goal, Dictionary<string, object>? metadata = null);
    Result<Guid> ScheduleInterval(string name, TimeSpan interval, Goal goal, Dictionary<string, object>? metadata = null);
    Result<Guid> ScheduleOnce(string name, DateTimeOffset runAt, Goal goal, Dictionary<string, object>? metadata = null);
    Result<Guid> StartHeartbeat(string name, TimeSpan interval, Func<CancellationToken, Task<bool>> healthCheck, Action<bool>? onStatusChange = null);
    Result<Unit> StopHeartbeat(Guid heartbeatId);
    Result<Unit> CancelScheduledTask(Guid taskId);
    Result<Unit> SetTaskEnabled(Guid taskId, bool enabled);
    Result<IReadOnlyList<ScheduledTask>> GetScheduledTasks();
    Result<IReadOnlyList<Guid>> GetActiveHeartbeats();
}

public enum ScheduleType
{
    Cron,
    Interval,
    Once
}

public record ScheduledTask(
    Guid Id,
    string Name,
    ScheduleType Type,
    string? CronExpression,
    long? IntervalMs,
    Goal Goal,
    Dictionary<string, object> Metadata,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastRunAt,
    DateTimeOffset? NextRunAt,
    bool IsEnabled,
    int RunCount
);

#endregion
