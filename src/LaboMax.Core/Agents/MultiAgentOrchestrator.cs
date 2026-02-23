using System.Threading.Channels;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;

namespace LaboMax.Core.Agents;

/// <summary>
/// Orchestrates multiple AI agents working together on complex tasks.
/// Supports sequential, parallel, hierarchical, and debate collaboration modes.
/// </summary>
public sealed class MultiAgentOrchestrator : IAsyncDisposable
{
    private readonly IAgentRegistry _registry;
    private readonly ILlmProvider _llmProvider;
    private readonly ILogger<MultiAgentOrchestrator> _logger;
    private readonly Dictionary<string, Collaboration> _activeCollaborations = new();
    private readonly object _lock = new();

    public MultiAgentOrchestrator(
        IAgentRegistry registry,
        ILlmProvider llmProvider,
        ILogger<MultiAgentOrchestrator> logger)
    {
        _registry = registry;
        _llmProvider = llmProvider;
        _logger = logger;
    }

    /// <summary>
    /// Start a new collaboration between agents.
    /// </summary>
    public async Task<Result<Collaboration>> StartCollaborationAsync(
        CollaborationRequest request,
        CancellationToken ct = default)
    {
        var agents = new List<Agent>();
        foreach (var agentId in request.AgentIds)
        {
            var agentResult = await _registry.GetAgentAsync(agentId, ct);
            if (agentResult.IsFailure)
            {
                return Result<Collaboration>.Failure(new Error(
                    "AGENT_NOT_FOUND",
                    $"Agent '{agentId}' not found"));
            }
            agents.Add(agentResult.Value);
        }

        var collaboration = new Collaboration
        {
            Id = CollaborationId.New(),
            Title = request.Title,
            Objective = request.Objective,
            Agents = agents,
            Mode = request.Mode,
            Context = request.Context,
            Status = CollaborationStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            Messages = []
        };

        lock (_lock)
        {
            _activeCollaborations[collaboration.Id.Value.ToString()] = collaboration;
        }

        _logger.LogInformation(
            "Started collaboration {CollaborationId} with {AgentCount} agents in {Mode} mode",
            collaboration.Id, agents.Count, request.Mode);

        return Result<Collaboration>.Success(collaboration);
    }

    /// <summary>
    /// Run a collaboration to completion.
    /// </summary>
    public async Task<Result<CollaborationResult>> RunCollaborationAsync(
        CollaborationId collaborationId,
        int maxRounds = 10,
        CancellationToken ct = default)
    {
        Collaboration? collaboration;
        lock (_lock)
        {
            _activeCollaborations.TryGetValue(collaborationId.Value.ToString(), out collaboration);
        }

        if (collaboration is null)
        {
            return Result<CollaborationResult>.Failure(new Error(
                "NOT_FOUND",
                "Collaboration not found"));
        }

        try
        {
            return collaboration.Mode switch
            {
                CollaborationMode.Sequential => await RunSequentialAsync(collaboration, maxRounds, ct),
                CollaborationMode.Parallel => await RunParallelAsync(collaboration, maxRounds, ct),
                CollaborationMode.Hierarchical => await RunHierarchicalAsync(collaboration, maxRounds, ct),
                CollaborationMode.Debate => await RunDebateAsync(collaboration, maxRounds, ct),
                _ => Result<CollaborationResult>.Failure(new Error(
                    "INVALID_MODE",
                    $"Unknown collaboration mode: {collaboration.Mode}"))
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Collaboration {CollaborationId} failed", collaborationId);
            collaboration.Status = CollaborationStatus.Failed;
            return Result<CollaborationResult>.Failure(new Error("COLLABORATION_FAILED", ex.Message));
        }
    }

    /// <summary>
    /// Stream collaboration messages in real-time.
    /// </summary>
    public async IAsyncEnumerable<AgentMessage> StreamCollaborationAsync(
        CollaborationId collaborationId,
        int maxRounds = 10,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var channel = Channel.CreateUnbounded<AgentMessage>();

        // Run collaboration in background
        var runTask = Task.Run(async () =>
        {
            try
            {
                await RunCollaborationWithCallbackAsync(
                    collaborationId,
                    maxRounds,
                    msg => channel.Writer.TryWrite(msg),
                    ct);
            }
            finally
            {
                channel.Writer.Complete();
            }
        }, ct);

        await foreach (var message in channel.Reader.ReadAllAsync(ct))
        {
            yield return message;
        }

        await runTask;
    }

    private async Task<Result<CollaborationResult>> RunSequentialAsync(
        Collaboration collab,
        int maxRounds,
        CancellationToken ct)
    {
        _logger.LogDebug("Running sequential collaboration {Id}", collab.Id);

        var systemMessage = BuildSystemMessage(collab);
        var conversationHistory = new List<AgentMessage>
        {
            new()
            {
                Id = Guid.NewGuid().ToString(),
                Role = "system",
                Content = systemMessage,
                Timestamp = DateTimeOffset.UtcNow
            }
        };

        // Initial prompt
        conversationHistory.Add(new AgentMessage
        {
            Id = Guid.NewGuid().ToString(),
            Role = "user",
            Content = $"Objective: {collab.Objective}\n\nContext: {FormatContext(collab.Context)}",
            Timestamp = DateTimeOffset.UtcNow
        });

        for (int round = 0; round < maxRounds; round++)
        {
            foreach (var agent in collab.Agents)
            {
                ct.ThrowIfCancellationRequested();

                var response = await InvokeAgentAsync(agent, conversationHistory, ct);
                if (response.IsFailure)
                {
                    return Result<CollaborationResult>.Failure(response.Error);
                }

                var message = response.Value;
                message.AgentId = agent.Id.Value.ToString();
                message.AgentName = agent.Name;
                conversationHistory.Add(message);
                collab.Messages.Add(message);

                // Check for completion signal
                if (message.Content?.Contains("[COLLABORATION_COMPLETE]", StringComparison.OrdinalIgnoreCase) == true)
                {
                    return CompleteCollaboration(collab, conversationHistory);
                }
            }
        }

        return CompleteCollaboration(collab, conversationHistory);
    }

    private async Task<Result<CollaborationResult>> RunParallelAsync(
        Collaboration collab,
        int maxRounds,
        CancellationToken ct)
    {
        _logger.LogDebug("Running parallel collaboration {Id}", collab.Id);

        var systemMessage = BuildSystemMessage(collab);
        var initialPrompt = $"Objective: {collab.Objective}\n\nContext: {FormatContext(collab.Context)}";

        for (int round = 0; round < maxRounds; round++)
        {
            // All agents respond in parallel
            var tasks = collab.Agents.Select(agent =>
            {
                var history = new List<AgentMessage>
                {
                    new() { Role = "system", Content = systemMessage },
                    new() { Role = "user", Content = initialPrompt }
                };

                // Add previous responses
                foreach (var msg in collab.Messages)
                {
                    history.Add(msg);
                }

                return InvokeAgentAsync(agent, history, ct);
            }).ToList();

            var responses = await Task.WhenAll(tasks);

            foreach (var (response, agent) in responses.Zip(collab.Agents))
            {
                if (response.IsSuccess)
                {
                    var message = response.Value;
                    message.AgentId = agent.Id.Value.ToString();
                    message.AgentName = agent.Name;
                    collab.Messages.Add(message);
                }
            }

            // Synthesize responses
            var synthesisPrompt = BuildSynthesisPrompt(collab.Messages.TakeLast(collab.Agents.Count).ToList());
            if (synthesisPrompt.Contains("[COLLABORATION_COMPLETE]", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }

        return CompleteCollaboration(collab, collab.Messages);
    }

    private async Task<Result<CollaborationResult>> RunHierarchicalAsync(
        Collaboration collab,
        int maxRounds,
        CancellationToken ct)
    {
        _logger.LogDebug("Running hierarchical collaboration {Id}", collab.Id);

        var leader = collab.Agents.First();
        var workers = collab.Agents.Skip(1).ToList();

        var leaderHistory = new List<AgentMessage>
        {
            new() { Role = "system", Content = BuildLeaderSystemMessage(collab, workers) },
            new() { Role = "user", Content = $"Objective: {collab.Objective}" }
        };

        for (int round = 0; round < maxRounds; round++)
        {
            ct.ThrowIfCancellationRequested();

            // Leader decides next action
            var leaderResponse = await InvokeAgentAsync(leader, leaderHistory, ct);
            if (leaderResponse.IsFailure)
            {
                return Result<CollaborationResult>.Failure(leaderResponse.Error);
            }

            var leaderMessage = leaderResponse.Value;
            leaderMessage.AgentId = leader.Id.Value.ToString();
            leaderMessage.AgentName = leader.Name;
            leaderHistory.Add(leaderMessage);
            collab.Messages.Add(leaderMessage);

            // Parse delegation commands
            var delegations = ParseDelegations(leaderMessage.Content ?? "");

            if (delegations.Count == 0 || leaderMessage.Content?.Contains("[COLLABORATION_COMPLETE]") == true)
            {
                break;
            }

            // Execute delegations in parallel
            var delegationTasks = delegations.Select(async delegation =>
            {
                var worker = workers.FirstOrDefault(w => w.Name == delegation.AgentName);
                if (worker is null) return (AgentMessage?)null;

                var workerHistory = new List<AgentMessage>
                {
                    new() { Role = "system", Content = worker.SystemPrompt ?? "" },
                    new() { Role = "user", Content = delegation.Task }
                };

                var result = await InvokeAgentAsync(worker, workerHistory, ct);
                if (result.IsSuccess)
                {
                    var msg = result.Value;
                    msg.AgentId = worker.Id.Value.ToString();
                    msg.AgentName = worker.Name;
                    return msg;
                }
                return null;
            });

            var workerResponses = await Task.WhenAll(delegationTasks);

            foreach (var response in workerResponses.Where(r => r is not null))
            {
                collab.Messages.Add(response!);
                leaderHistory.Add(new AgentMessage
                {
                    Role = "user",
                    Content = $"[Response from {response!.AgentName}]: {response.Content}"
                });
            }
        }

        return CompleteCollaboration(collab, collab.Messages);
    }

    private async Task<Result<CollaborationResult>> RunDebateAsync(
        Collaboration collab,
        int maxRounds,
        CancellationToken ct)
    {
        _logger.LogDebug("Running debate collaboration {Id}", collab.Id);

        var systemMessage = BuildDebateSystemMessage(collab);
        var conversationHistory = new List<AgentMessage>();

        // Initial thesis
        var initialMessage = new AgentMessage
        {
            Role = "user",
            Content = $"Topic for debate: {collab.Objective}\n\nEach agent should argue their perspective and critique others."
        };
        conversationHistory.Add(initialMessage);

        for (int round = 0; round < maxRounds; round++)
        {
            foreach (var agent in collab.Agents)
            {
                ct.ThrowIfCancellationRequested();

                var agentHistory = new List<AgentMessage>
                {
                    new() { Role = "system", Content = $"{systemMessage}\n\nYour role: {agent.Persona}" }
                };
                agentHistory.AddRange(conversationHistory);

                var response = await InvokeAgentAsync(agent, agentHistory, ct);
                if (response.IsFailure) continue;

                var message = response.Value;
                message.AgentId = agent.Id.Value.ToString();
                message.AgentName = agent.Name;
                conversationHistory.Add(message);
                collab.Messages.Add(message);
            }

            // Check for consensus
            if (CheckConsensus(conversationHistory.TakeLast(collab.Agents.Count).ToList()))
            {
                break;
            }
        }

        return CompleteCollaboration(collab, collab.Messages);
    }

    private async Task<Result<AgentMessage>> InvokeAgentAsync(
        Agent agent,
        List<AgentMessage> history,
        CancellationToken ct)
    {
        var request = new LlmRequest
        {
            Model = agent.Config?.Model ?? "gpt-4",
            Messages = history.Select(m => new LlmMessage
            {
                Role = m.Role,
                Content = m.Content ?? ""
            }).ToList(),
            Temperature = agent.Config?.Temperature ?? 0.7,
            MaxTokens = agent.Config?.MaxTokens ?? 4096
        };

        var result = await _llmProvider.CompleteAsync(request, ct);

        if (result.IsFailure)
        {
            return Result<AgentMessage>.Failure(result.Error);
        }

        return Result<AgentMessage>.Success(new AgentMessage
        {
            Id = Guid.NewGuid().ToString(),
            Role = "assistant",
            Content = result.Value.Content,
            Timestamp = DateTimeOffset.UtcNow
        });
    }

    private async Task RunCollaborationWithCallbackAsync(
        CollaborationId collaborationId,
        int maxRounds,
        Action<AgentMessage> onMessage,
        CancellationToken ct)
    {
        Collaboration? collab;
        lock (_lock)
        {
            _activeCollaborations.TryGetValue(collaborationId.Value.ToString(), out collab);
        }

        if (collab is null) return;

        // Implementation mirrors RunSequentialAsync but calls onMessage for each message
        var systemMessage = BuildSystemMessage(collab);
        var conversationHistory = new List<AgentMessage>();

        var initialMsg = new AgentMessage
        {
            Id = Guid.NewGuid().ToString(),
            Role = "user",
            Content = $"Objective: {collab.Objective}",
            Timestamp = DateTimeOffset.UtcNow
        };
        conversationHistory.Add(initialMsg);
        onMessage(initialMsg);

        for (int round = 0; round < maxRounds; round++)
        {
            foreach (var agent in collab.Agents)
            {
                ct.ThrowIfCancellationRequested();

                var response = await InvokeAgentAsync(agent, conversationHistory, ct);
                if (response.IsFailure) continue;

                var message = response.Value;
                message.AgentId = agent.Id.Value.ToString();
                message.AgentName = agent.Name;
                conversationHistory.Add(message);
                collab.Messages.Add(message);
                onMessage(message);

                if (message.Content?.Contains("[COLLABORATION_COMPLETE]") == true)
                {
                    return;
                }
            }
        }
    }

    private static string BuildSystemMessage(Collaboration collab)
    {
        return $"""
            You are participating in a multi-agent collaboration.

            Collaboration Title: {collab.Title}
            Mode: {collab.Mode}
            Participating Agents: {string.Join(", ", collab.Agents.Select(a => a.Name))}

            Guidelines:
            - Build upon previous agents' contributions
            - Be concise and focused
            - If the objective is complete, include [COLLABORATION_COMPLETE] in your response
            """;
    }

    private static string BuildLeaderSystemMessage(Collaboration collab, List<Agent> workers)
    {
        return $"""
            You are the lead agent in a hierarchical collaboration.

            Your Workers:
            {string.Join("\n", workers.Select(w => $"- {w.Name}: {w.Persona}"))}

            You can delegate tasks using this format:
            [DELEGATE to AgentName]: Task description

            When the objective is complete, respond with [COLLABORATION_COMPLETE] and a summary.
            """;
    }

    private static string BuildDebateSystemMessage(Collaboration collab)
    {
        return $"""
            You are participating in a structured debate.

            Rules:
            - Present your arguments clearly
            - Critique other agents' positions respectfully
            - Acknowledge valid points from others
            - If consensus is reached, note [CONSENSUS_REACHED]
            """;
    }

    private static string FormatContext(Dictionary<string, object>? context)
    {
        if (context is null || context.Count == 0) return "No additional context.";
        return string.Join("\n", context.Select(kvp => $"{kvp.Key}: {kvp.Value}"));
    }

    private static string BuildSynthesisPrompt(List<AgentMessage> recentMessages)
    {
        return string.Join("\n\n", recentMessages.Select(m => $"[{m.AgentName}]: {m.Content}"));
    }

    private static List<(string AgentName, string Task)> ParseDelegations(string content)
    {
        var delegations = new List<(string, string)>();
        var lines = content.Split('\n');

        foreach (var line in lines)
        {
            if (line.StartsWith("[DELEGATE to ", StringComparison.OrdinalIgnoreCase))
            {
                var endBracket = line.IndexOf(']');
                if (endBracket > 13)
                {
                    var agentName = line[13..endBracket];
                    var task = line[(endBracket + 2)..].Trim();
                    delegations.Add((agentName, task));
                }
            }
        }

        return delegations;
    }

    private static bool CheckConsensus(List<AgentMessage> recentMessages)
    {
        return recentMessages.Any(m =>
            m.Content?.Contains("[CONSENSUS_REACHED]", StringComparison.OrdinalIgnoreCase) == true);
    }

    private Result<CollaborationResult> CompleteCollaboration(
        Collaboration collab,
        List<AgentMessage> messages)
    {
        collab.Status = CollaborationStatus.Completed;
        collab.CompletedAt = DateTimeOffset.UtcNow;

        var result = new CollaborationResult
        {
            CollaborationId = collab.Id,
            Status = CollaborationStatus.Completed,
            Messages = messages,
            Summary = SummarizeCollaboration(messages),
            Duration = collab.CompletedAt.Value - collab.CreatedAt
        };

        _logger.LogInformation(
            "Completed collaboration {Id} with {MessageCount} messages",
            collab.Id, messages.Count);

        return Result<CollaborationResult>.Success(result);
    }

    private static string SummarizeCollaboration(List<AgentMessage> messages)
    {
        var lastAssistantMessage = messages.LastOrDefault(m => m.Role == "assistant");
        return lastAssistantMessage?.Content ?? "No summary available.";
    }

    public async ValueTask DisposeAsync()
    {
        lock (_lock)
        {
            _activeCollaborations.Clear();
        }
        await Task.CompletedTask;
    }
}

#region Models

public record CollaborationRequest
{
    public required string Title { get; init; }
    public required string Objective { get; init; }
    public required List<string> AgentIds { get; init; }
    public CollaborationMode Mode { get; init; } = CollaborationMode.Sequential;
    public Dictionary<string, object>? Context { get; init; }
}

public record Collaboration
{
    public required CollaborationId Id { get; init; }
    public required string Title { get; init; }
    public required string Objective { get; init; }
    public required List<Agent> Agents { get; init; }
    public CollaborationMode Mode { get; init; }
    public Dictionary<string, object>? Context { get; init; }
    public CollaborationStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; set; }
    public List<AgentMessage> Messages { get; init; } = [];
}

public record CollaborationResult
{
    public required CollaborationId CollaborationId { get; init; }
    public CollaborationStatus Status { get; init; }
    public List<AgentMessage> Messages { get; init; } = [];
    public string? Summary { get; init; }
    public TimeSpan Duration { get; init; }
}

public record CollaborationId(Guid Value)
{
    public static CollaborationId New() => new(Guid.NewGuid());
}

public record Agent
{
    public required AgentId Id { get; init; }
    public required string Name { get; init; }
    public string? Persona { get; init; }
    public string? SystemPrompt { get; init; }
    public List<string> Capabilities { get; init; } = [];
    public List<string> AllowedTools { get; init; } = [];
    public AgentConfig? Config { get; init; }
}

public record AgentId(Guid Value)
{
    public static AgentId New() => new(Guid.NewGuid());
}

public record AgentConfig
{
    public string? Model { get; init; }
    public string? Provider { get; init; }
    public double? Temperature { get; init; }
    public int? MaxTokens { get; init; }
}

public record AgentMessage
{
    public string Id { get; init; } = "";
    public string? AgentId { get; set; }
    public string? AgentName { get; set; }
    public string Role { get; init; } = "";
    public string? Content { get; init; }
    public DateTimeOffset Timestamp { get; init; }
}

public enum CollaborationMode
{
    Sequential,
    Parallel,
    Hierarchical,
    Debate
}

public enum CollaborationStatus
{
    Active,
    Paused,
    Completed,
    Failed
}

#endregion

#region Interfaces

public interface IAgentRegistry
{
    Task<Result<Agent>> GetAgentAsync(string agentId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<Agent>>> GetAllAgentsAsync(CancellationToken ct = default);
    Task<Result<Agent>> CreateAgentAsync(Agent agent, CancellationToken ct = default);
    Task<Result<Agent>> UpdateAgentAsync(Agent agent, CancellationToken ct = default);
    Task<Result<Unit>> DeleteAgentAsync(string agentId, CancellationToken ct = default);
}

public interface ILlmProvider
{
    Task<Result<LlmResponse>> CompleteAsync(LlmRequest request, CancellationToken ct = default);
}

public record LlmRequest
{
    public required string Model { get; init; }
    public required List<LlmMessage> Messages { get; init; }
    public double? Temperature { get; init; }
    public int? MaxTokens { get; init; }
}

public record LlmMessage
{
    public required string Role { get; init; }
    public required string Content { get; init; }
}

public record LlmResponse
{
    public string? Content { get; init; }
}

#endregion
