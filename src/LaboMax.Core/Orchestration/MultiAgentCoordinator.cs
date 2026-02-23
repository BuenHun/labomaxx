using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Threading.Channels;

namespace LaboMax.Core.Orchestration;

/// <summary>
/// 멀티 에이전트 조율기.
/// 여러 에이전트가 협력하여 복잡한 작업을 수행하도록 조율.
/// </summary>
public sealed class MultiAgentCoordinator : IDisposable
{
    private readonly ILogger<MultiAgentCoordinator> _logger;
    private readonly ConcurrentDictionary<Guid, AgentInstance> _agents = new();
    private readonly ConcurrentDictionary<Guid, AgentSession> _sessions = new();
    private readonly Channel<AgentMessage> _messageChannel;
    private readonly CancellationTokenSource _cts = new();
    private Task? _messageProcessorTask;

    public MultiAgentCoordinator(ILogger<MultiAgentCoordinator> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _messageChannel = Channel.CreateUnbounded<AgentMessage>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
    }

    /// <summary>
    /// 조율기 시작
    /// </summary>
    public void Start()
    {
        _messageProcessorTask = ProcessMessagesAsync(_cts.Token);
        _logger.LogInformation("Multi-agent coordinator started");
    }

    #region Agent Management

    /// <summary>
    /// 에이전트 등록
    /// </summary>
    public Result<Guid> RegisterAgent(AgentDefinition definition)
    {
        var agentId = Guid.NewGuid();
        var agent = new AgentInstance(
            Id: agentId,
            Definition: definition,
            Status: AgentStatus.Idle,
            CreatedAt: DateTimeOffset.UtcNow,
            CurrentTask: null,
            MessageCount: 0
        );

        _agents[agentId] = agent;
        _logger.LogInformation("Registered agent '{Name}' ({Id})", definition.Name, agentId);

        return Result<Guid>.Success(agentId);
    }

    /// <summary>
    /// 에이전트 해제
    /// </summary>
    public Result<Unit> UnregisterAgent(Guid agentId)
    {
        if (_agents.TryRemove(agentId, out var agent))
        {
            _logger.LogInformation("Unregistered agent '{Name}' ({Id})", agent.Definition.Name, agentId);
            return Result<Unit>.Success(Unit.Value);
        }

        return Error.NotFound($"Agent not found: {agentId}");
    }

    /// <summary>
    /// 에이전트 목록 조회
    /// </summary>
    public Result<IReadOnlyList<AgentInstance>> GetAgents()
    {
        return Result<IReadOnlyList<AgentInstance>>.Success(_agents.Values.ToList());
    }

    #endregion

    #region Session Management

    /// <summary>
    /// 멀티 에이전트 세션 생성
    /// </summary>
    public Result<Guid> CreateSession(
        string name,
        List<Guid> agentIds,
        CoordinationStrategy strategy = CoordinationStrategy.Sequential)
    {
        // 에이전트 유효성 검사
        foreach (var agentId in agentIds)
        {
            if (!_agents.ContainsKey(agentId))
                return Error.NotFound($"Agent not found: {agentId}");
        }

        var sessionId = Guid.NewGuid();
        var session = new AgentSession(
            Id: sessionId,
            Name: name,
            AgentIds: agentIds,
            Strategy: strategy,
            Status: SessionStatus.Created,
            CreatedAt: DateTimeOffset.UtcNow,
            CurrentAgentIndex: 0,
            Results: new(),
            Messages: new()
        );

        _sessions[sessionId] = session;
        _logger.LogInformation("Created session '{Name}' ({Id}) with {Count} agents",
            name, sessionId, agentIds.Count);

        return Result<Guid>.Success(sessionId);
    }

    /// <summary>
    /// 세션 실행
    /// </summary>
    public async Task<Result<SessionResult>> ExecuteSessionAsync(
        Guid sessionId,
        string goal,
        Dictionary<string, object>? context = null,
        CancellationToken ct = default)
    {
        if (!_sessions.TryGetValue(sessionId, out var session))
            return Error.NotFound($"Session not found: {sessionId}");

        _logger.LogInformation("Executing session '{Name}' with goal: {Goal}", session.Name, goal);

        // 세션 상태 업데이트
        session = session with { Status = SessionStatus.Running };
        _sessions[sessionId] = session;

        try
        {
            var result = session.Strategy switch
            {
                CoordinationStrategy.Sequential => await ExecuteSequentialAsync(session, goal, context, ct),
                CoordinationStrategy.Parallel => await ExecuteParallelAsync(session, goal, context, ct),
                CoordinationStrategy.Hierarchical => await ExecuteHierarchicalAsync(session, goal, context, ct),
                CoordinationStrategy.Debate => await ExecuteDebateAsync(session, goal, context, ct),
                _ => Error.Validation($"Unknown strategy: {session.Strategy}")
            };

            // 세션 완료
            session = session with
            {
                Status = result.IsSuccess ? SessionStatus.Completed : SessionStatus.Failed
            };
            _sessions[sessionId] = session;

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Session execution failed");
            session = session with { Status = SessionStatus.Failed };
            _sessions[sessionId] = session;
            return Error.External($"Session failed: {ex.Message}");
        }
    }

    #endregion

    #region Coordination Strategies

    /// <summary>
    /// 순차 실행 - 에이전트들이 순서대로 작업 수행
    /// </summary>
    private async Task<Result<SessionResult>> ExecuteSequentialAsync(
        AgentSession session,
        string goal,
        Dictionary<string, object>? context,
        CancellationToken ct)
    {
        var results = new List<AgentTaskResult>();
        var currentContext = context ?? new();
        var currentInput = goal;

        foreach (var agentId in session.AgentIds)
        {
            ct.ThrowIfCancellationRequested();

            if (!_agents.TryGetValue(agentId, out var agent))
                continue;

            _logger.LogInformation("Sequential: Running agent '{Name}'", agent.Definition.Name);

            // 에이전트 실행 (시뮬레이션)
            var agentResult = await SimulateAgentExecutionAsync(agent, currentInput, currentContext, ct);
            results.Add(agentResult);

            // 다음 에이전트의 입력으로 결과 전달
            currentInput = agentResult.Output;
            currentContext["previousResult"] = agentResult.Output;
        }

        return Result<SessionResult>.Success(new SessionResult(
            SessionId: session.Id,
            Strategy: session.Strategy,
            AgentResults: results,
            FinalOutput: results.LastOrDefault()?.Output ?? "",
            TotalDuration: results.Sum(r => r.Duration.TotalMilliseconds),
            Success: results.All(r => r.Success)
        ));
    }

    /// <summary>
    /// 병렬 실행 - 에이전트들이 동시에 작업 수행 후 결과 통합
    /// </summary>
    private async Task<Result<SessionResult>> ExecuteParallelAsync(
        AgentSession session,
        string goal,
        Dictionary<string, object>? context,
        CancellationToken ct)
    {
        var tasks = session.AgentIds.Select(async agentId =>
        {
            if (!_agents.TryGetValue(agentId, out var agent))
                return null;

            _logger.LogInformation("Parallel: Running agent '{Name}'", agent.Definition.Name);
            return await SimulateAgentExecutionAsync(agent, goal, context ?? new(), ct);
        });

        var results = (await Task.WhenAll(tasks))
            .Where(r => r != null)
            .Cast<AgentTaskResult>()
            .ToList();

        // 결과 통합 (모든 출력 합치기)
        var combinedOutput = string.Join("\n\n---\n\n", results.Select(r =>
            $"[{r.AgentName}]:\n{r.Output}"));

        return Result<SessionResult>.Success(new SessionResult(
            SessionId: session.Id,
            Strategy: session.Strategy,
            AgentResults: results,
            FinalOutput: combinedOutput,
            TotalDuration: results.Max(r => r.Duration.TotalMilliseconds),
            Success: results.All(r => r.Success)
        ));
    }

    /// <summary>
    /// 계층적 실행 - 첫 에이전트가 조율자 역할, 나머지에게 작업 분배
    /// </summary>
    private async Task<Result<SessionResult>> ExecuteHierarchicalAsync(
        AgentSession session,
        string goal,
        Dictionary<string, object>? context,
        CancellationToken ct)
    {
        if (session.AgentIds.Count < 2)
            return Error.Validation("Hierarchical strategy requires at least 2 agents");

        var coordinatorId = session.AgentIds[0];
        var workerIds = session.AgentIds.Skip(1).ToList();

        if (!_agents.TryGetValue(coordinatorId, out var coordinator))
            return Error.NotFound($"Coordinator agent not found: {coordinatorId}");

        _logger.LogInformation("Hierarchical: Coordinator '{Name}' planning work", coordinator.Definition.Name);

        // 1. 조율자가 작업 분할
        var planResult = await SimulateAgentExecutionAsync(
            coordinator,
            $"Plan subtasks for: {goal}\nAvailable workers: {workerIds.Count}",
            context ?? new(),
            ct);

        // 2. 각 워커에게 작업 할당 (병렬)
        var workerTasks = workerIds.Select(async (workerId, index) =>
        {
            if (!_agents.TryGetValue(workerId, out var worker))
                return null;

            _logger.LogInformation("Hierarchical: Worker '{Name}' executing subtask", worker.Definition.Name);
            return await SimulateAgentExecutionAsync(
                worker,
                $"Execute subtask {index + 1} for: {goal}",
                context ?? new(),
                ct);
        });

        var workerResults = (await Task.WhenAll(workerTasks))
            .Where(r => r != null)
            .Cast<AgentTaskResult>()
            .ToList();

        // 3. 조율자가 결과 통합
        var aggregationInput = $"Aggregate results:\n{string.Join("\n", workerResults.Select(r => r.Output))}";
        var finalResult = await SimulateAgentExecutionAsync(coordinator, aggregationInput, context ?? new(), ct);

        var allResults = new List<AgentTaskResult> { planResult };
        allResults.AddRange(workerResults);
        allResults.Add(finalResult);

        return Result<SessionResult>.Success(new SessionResult(
            SessionId: session.Id,
            Strategy: session.Strategy,
            AgentResults: allResults,
            FinalOutput: finalResult.Output,
            TotalDuration: allResults.Sum(r => r.Duration.TotalMilliseconds),
            Success: allResults.All(r => r.Success)
        ));
    }

    /// <summary>
    /// 토론 실행 - 에이전트들이 서로 토론하며 합의 도출
    /// </summary>
    private async Task<Result<SessionResult>> ExecuteDebateAsync(
        AgentSession session,
        string goal,
        Dictionary<string, object>? context,
        CancellationToken ct)
    {
        const int maxRounds = 3;
        var results = new List<AgentTaskResult>();
        var debateHistory = new List<string>();

        for (int round = 0; round < maxRounds; round++)
        {
            _logger.LogInformation("Debate round {Round}", round + 1);

            foreach (var agentId in session.AgentIds)
            {
                ct.ThrowIfCancellationRequested();

                if (!_agents.TryGetValue(agentId, out var agent))
                    continue;

                var prompt = round == 0
                    ? $"Initial position on: {goal}"
                    : $"Respond to previous arguments:\n{string.Join("\n", debateHistory.TakeLast(3))}\n\nYour position on: {goal}";

                var result = await SimulateAgentExecutionAsync(agent, prompt, context ?? new(), ct);
                results.Add(result);
                debateHistory.Add($"[{agent.Definition.Name}]: {result.Output}");
            }
        }

        // 최종 합의 도출
        var consensus = $"After {maxRounds} rounds of debate:\n{string.Join("\n", debateHistory.TakeLast(session.AgentIds.Count))}";

        return Result<SessionResult>.Success(new SessionResult(
            SessionId: session.Id,
            Strategy: session.Strategy,
            AgentResults: results,
            FinalOutput: consensus,
            TotalDuration: results.Sum(r => r.Duration.TotalMilliseconds),
            Success: true
        ));
    }

    #endregion

    #region Messaging

    /// <summary>
    /// 에이전트 간 메시지 전송
    /// </summary>
    public async Task<Result<Unit>> SendMessageAsync(
        Guid fromAgentId,
        Guid toAgentId,
        string content,
        MessageType type = MessageType.Request,
        CancellationToken ct = default)
    {
        var message = new AgentMessage(
            Id: Guid.NewGuid(),
            FromAgentId: fromAgentId,
            ToAgentId: toAgentId,
            Content: content,
            Type: type,
            Timestamp: DateTimeOffset.UtcNow
        );

        await _messageChannel.Writer.WriteAsync(message, ct);
        _logger.LogDebug("Message sent from {From} to {To}", fromAgentId, toAgentId);

        return Result<Unit>.Success(Unit.Value);
    }

    /// <summary>
    /// 브로드캐스트 메시지
    /// </summary>
    public async Task<Result<Unit>> BroadcastMessageAsync(
        Guid fromAgentId,
        string content,
        CancellationToken ct = default)
    {
        foreach (var agent in _agents.Values.Where(a => a.Id != fromAgentId))
        {
            await SendMessageAsync(fromAgentId, agent.Id, content, MessageType.Broadcast, ct);
        }

        return Result<Unit>.Success(Unit.Value);
    }

    private async Task ProcessMessagesAsync(CancellationToken ct)
    {
        await foreach (var message in _messageChannel.Reader.ReadAllAsync(ct))
        {
            try
            {
                // 대상 에이전트에게 메시지 전달 (실제 구현에서는 에이전트의 메시지 핸들러 호출)
                if (_agents.TryGetValue(message.ToAgentId, out var agent))
                {
                    agent = agent with { MessageCount = agent.MessageCount + 1 };
                    _agents[message.ToAgentId] = agent;
                    _logger.LogDebug("Message delivered to agent '{Name}'", agent.Definition.Name);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process message {Id}", message.Id);
            }
        }
    }

    #endregion

    #region Helpers

    private async Task<AgentTaskResult> SimulateAgentExecutionAsync(
        AgentInstance agent,
        string input,
        Dictionary<string, object> context,
        CancellationToken ct)
    {
        var startTime = DateTimeOffset.UtcNow;

        // 에이전트 상태 업데이트
        agent = agent with { Status = AgentStatus.Working, CurrentTask = input };
        _agents[agent.Id] = agent;

        // 시뮬레이션 (실제 구현에서는 LLM 호출)
        await Task.Delay(Random.Shared.Next(100, 500), ct);

        var output = $"[{agent.Definition.Name}] Processed: {input[..Math.Min(50, input.Length)]}...";

        // 에이전트 상태 복구
        agent = agent with { Status = AgentStatus.Idle, CurrentTask = null };
        _agents[agent.Id] = agent;

        return new AgentTaskResult(
            AgentId: agent.Id,
            AgentName: agent.Definition.Name,
            Input: input,
            Output: output,
            Success: true,
            Duration: DateTimeOffset.UtcNow - startTime,
            TokensUsed: Random.Shared.Next(100, 500)
        );
    }

    #endregion

    public void Dispose()
    {
        _cts.Cancel();
        _messageChannel.Writer.Complete();
        _cts.Dispose();
    }
}

#region Types

public record AgentDefinition(
    string Name,
    string Role,
    string Description,
    string SystemPrompt,
    List<string> Capabilities
);

public record AgentInstance(
    Guid Id,
    AgentDefinition Definition,
    AgentStatus Status,
    DateTimeOffset CreatedAt,
    string? CurrentTask,
    int MessageCount
);

public enum AgentStatus
{
    Idle,
    Working,
    Waiting,
    Error
}

public record AgentSession(
    Guid Id,
    string Name,
    List<Guid> AgentIds,
    CoordinationStrategy Strategy,
    SessionStatus Status,
    DateTimeOffset CreatedAt,
    int CurrentAgentIndex,
    List<AgentTaskResult> Results,
    List<AgentMessage> Messages
);

public enum SessionStatus
{
    Created,
    Running,
    Paused,
    Completed,
    Failed
}

public enum CoordinationStrategy
{
    Sequential,  // 순차 실행
    Parallel,    // 병렬 실행
    Hierarchical, // 계층적 (조율자 + 워커)
    Debate       // 토론 (합의 도출)
}

public record AgentTaskResult(
    Guid AgentId,
    string AgentName,
    string Input,
    string Output,
    bool Success,
    TimeSpan Duration,
    int TokensUsed
);

public record SessionResult(
    Guid SessionId,
    CoordinationStrategy Strategy,
    List<AgentTaskResult> AgentResults,
    string FinalOutput,
    double TotalDuration,
    bool Success
);

public record AgentMessage(
    Guid Id,
    Guid FromAgentId,
    Guid ToAgentId,
    string Content,
    MessageType Type,
    DateTimeOffset Timestamp
);

public enum MessageType
{
    Request,
    Response,
    Broadcast,
    Notification
}

#endregion
