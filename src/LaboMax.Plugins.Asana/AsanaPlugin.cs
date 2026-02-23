using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LaboMax.Plugins.Asana;

/// <summary>
/// Asana 프로젝트 및 작업 관리 플러그인.
/// Asana API를 통해 프로젝트, 태스크, 섹션 등을 관리합니다.
/// </summary>
[Plugin(
    Id = "labomax.asana",
    Name = "Asana",
    Description = "Asana 프로젝트 및 작업 관리 통합",
    Version = "1.0.0",
    Author = "LaboMax Team")]
public sealed class AsanaPlugin : PluginBase
{
    private readonly ILogger<AsanaPlugin> _logger;
    private readonly HttpClient _httpClient;
    private string? _accessToken;
    private string? _defaultWorkspaceGid;

    private const string AsanaApiBase = "https://app.asana.com/api/1.0";

    public AsanaPlugin(
        ILogger<AsanaPlugin> logger,
        IHttpClientFactory httpClientFactory)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _httpClient = httpClientFactory?.CreateClient("Asana")
            ?? throw new ArgumentNullException(nameof(httpClientFactory));
    }

    public override Task<Result<Unit>> InitializeAsync(
        IPluginContext context,
        CancellationToken ct = default)
    {
        _accessToken = context.Configuration.GetValueOrDefault("AccessToken");
        _defaultWorkspaceGid = context.Configuration.GetValueOrDefault("WorkspaceGid");

        if (string.IsNullOrEmpty(_accessToken))
        {
            return Task.FromResult<Result<Unit>>(Error.Configuration("Asana AccessToken is required"));
        }

        _httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _accessToken);
        _httpClient.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));

        _logger.LogInformation("Asana plugin initialized");
        return Task.FromResult<Result<Unit>>(Unit.Value);
    }

    #region Actions

    /// <summary>
    /// 워크스페이스 목록을 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetWorkspaces",
        Description = "사용 가능한 Asana 워크스페이스 목록을 가져옵니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<AsanaWorkspace[]>> GetWorkspacesAsync(CancellationToken ct)
    {
        try
        {
            var response = await _httpClient.GetAsync($"{AsanaApiBase}/workspaces", ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                return Error.External($"Asana API error: {error}");
            }

            var result = await response.Content.ReadFromJsonAsync<AsanaResponse<AsanaWorkspace[]>>(
                JsonOptions, ct);

            return result?.Data ?? Array.Empty<AsanaWorkspace>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get workspaces");
            return Error.External($"Failed to get workspaces: {ex.Message}");
        }
    }

    /// <summary>
    /// 프로젝트 목록을 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetProjects",
        Description = "워크스페이스의 프로젝트 목록을 가져옵니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<AsanaProject[]>> GetProjectsAsync(
        [ActionParam(Description = "워크스페이스 GID (선택, 기본값 사용)")] string? workspaceGid,
        CancellationToken ct)
    {
        try
        {
            var wsGid = workspaceGid ?? _defaultWorkspaceGid;
            if (string.IsNullOrEmpty(wsGid))
            {
                return Error.Validation("WorkspaceGid is required");
            }

            var response = await _httpClient.GetAsync(
                $"{AsanaApiBase}/workspaces/{wsGid}/projects?opt_fields=name,notes,color,archived,created_at,modified_at,owner,team",
                ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                return Error.External($"Asana API error: {error}");
            }

            var result = await response.Content.ReadFromJsonAsync<AsanaResponse<AsanaProject[]>>(
                JsonOptions, ct);

            return result?.Data ?? Array.Empty<AsanaProject>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get projects");
            return Error.External($"Failed to get projects: {ex.Message}");
        }
    }

    /// <summary>
    /// 프로젝트의 태스크 목록을 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetTasks",
        Description = "프로젝트의 태스크 목록을 가져옵니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<AsanaTask[]>> GetTasksAsync(
        [ActionParam(Description = "프로젝트 GID", Required = true)] string projectGid,
        [ActionParam(Description = "완료된 태스크 포함 여부")] bool includeCompleted = false,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrEmpty(projectGid))
            {
                return Error.Validation("ProjectGid is required");
            }

            var completedFilter = includeCompleted ? "" : "&completed_since=now";
            var response = await _httpClient.GetAsync(
                $"{AsanaApiBase}/projects/{projectGid}/tasks?opt_fields=name,notes,completed,due_on,assignee,tags,created_at,modified_at{completedFilter}",
                ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                return Error.External($"Asana API error: {error}");
            }

            var result = await response.Content.ReadFromJsonAsync<AsanaResponse<AsanaTask[]>>(
                JsonOptions, ct);

            return result?.Data ?? Array.Empty<AsanaTask>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get tasks for project {ProjectGid}", projectGid);
            return Error.External($"Failed to get tasks: {ex.Message}");
        }
    }

    /// <summary>
    /// 새 태스크를 생성합니다.
    /// </summary>
    [Action(
        Name = "CreateTask",
        Description = "새 태스크를 생성합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<AsanaTask>> CreateTaskAsync(
        [ActionParam(Description = "프로젝트 GID", Required = true)] string projectGid,
        [ActionParam(Description = "태스크 이름", Required = true)] string name,
        [ActionParam(Description = "태스크 설명")] string? notes = null,
        [ActionParam(Description = "마감일 (YYYY-MM-DD 형식)")] string? dueOn = null,
        [ActionParam(Description = "담당자 GID")] string? assigneeGid = null,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrEmpty(projectGid) || string.IsNullOrEmpty(name))
            {
                return Error.Validation("ProjectGid and name are required");
            }

            var taskData = new Dictionary<string, object>
            {
                ["name"] = name,
                ["projects"] = new[] { projectGid }
            };

            if (!string.IsNullOrEmpty(notes))
                taskData["notes"] = notes;
            if (!string.IsNullOrEmpty(dueOn))
                taskData["due_on"] = dueOn;
            if (!string.IsNullOrEmpty(assigneeGid))
                taskData["assignee"] = assigneeGid;

            var content = JsonContent.Create(new { data = taskData }, options: JsonOptions);
            var response = await _httpClient.PostAsync($"{AsanaApiBase}/tasks", content, ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                return Error.External($"Asana API error: {error}");
            }

            var result = await response.Content.ReadFromJsonAsync<AsanaResponse<AsanaTask>>(
                JsonOptions, ct);

            _logger.LogInformation("Created task: {TaskName} in project {ProjectGid}", name, projectGid);

            return result?.Data ?? throw new InvalidOperationException("Failed to parse task response");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create task");
            return Error.External($"Failed to create task: {ex.Message}");
        }
    }

    /// <summary>
    /// 태스크를 업데이트합니다.
    /// </summary>
    [Action(
        Name = "UpdateTask",
        Description = "기존 태스크를 업데이트합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<AsanaTask>> UpdateTaskAsync(
        [ActionParam(Description = "태스크 GID", Required = true)] string taskGid,
        [ActionParam(Description = "태스크 이름")] string? name = null,
        [ActionParam(Description = "태스크 설명")] string? notes = null,
        [ActionParam(Description = "완료 여부")] bool? completed = null,
        [ActionParam(Description = "마감일 (YYYY-MM-DD 형식)")] string? dueOn = null,
        [ActionParam(Description = "담당자 GID")] string? assigneeGid = null,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrEmpty(taskGid))
            {
                return Error.Validation("TaskGid is required");
            }

            var taskData = new Dictionary<string, object>();

            if (!string.IsNullOrEmpty(name))
                taskData["name"] = name;
            if (!string.IsNullOrEmpty(notes))
                taskData["notes"] = notes;
            if (completed.HasValue)
                taskData["completed"] = completed.Value;
            if (!string.IsNullOrEmpty(dueOn))
                taskData["due_on"] = dueOn;
            if (!string.IsNullOrEmpty(assigneeGid))
                taskData["assignee"] = assigneeGid;

            if (taskData.Count == 0)
            {
                return Error.Validation("At least one field to update is required");
            }

            var content = JsonContent.Create(new { data = taskData }, options: JsonOptions);
            var response = await _httpClient.PutAsync($"{AsanaApiBase}/tasks/{taskGid}", content, ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                return Error.External($"Asana API error: {error}");
            }

            var result = await response.Content.ReadFromJsonAsync<AsanaResponse<AsanaTask>>(
                JsonOptions, ct);

            _logger.LogInformation("Updated task: {TaskGid}", taskGid);

            return result?.Data ?? throw new InvalidOperationException("Failed to parse task response");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update task {TaskGid}", taskGid);
            return Error.External($"Failed to update task: {ex.Message}");
        }
    }

    /// <summary>
    /// 태스크를 완료로 표시합니다.
    /// </summary>
    [Action(
        Name = "CompleteTask",
        Description = "태스크를 완료로 표시합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<AsanaTask>> CompleteTaskAsync(
        [ActionParam(Description = "태스크 GID", Required = true)] string taskGid,
        CancellationToken ct = default)
    {
        return await UpdateTaskAsync(taskGid, completed: true, ct: ct);
    }

    /// <summary>
    /// 태스크를 삭제합니다.
    /// </summary>
    [Action(
        Name = "DeleteTask",
        Description = "태스크를 삭제합니다",
        Risk = RiskLevel.High)]
    public async Task<Result<Unit>> DeleteTaskAsync(
        [ActionParam(Description = "태스크 GID", Required = true)] string taskGid,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrEmpty(taskGid))
            {
                return Error.Validation("TaskGid is required");
            }

            var response = await _httpClient.DeleteAsync($"{AsanaApiBase}/tasks/{taskGid}", ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                return Error.External($"Asana API error: {error}");
            }

            _logger.LogInformation("Deleted task: {TaskGid}", taskGid);

            return Unit.Value;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete task {TaskGid}", taskGid);
            return Error.External($"Failed to delete task: {ex.Message}");
        }
    }

    /// <summary>
    /// 태스크에 코멘트를 추가합니다.
    /// </summary>
    [Action(
        Name = "AddComment",
        Description = "태스크에 코멘트를 추가합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<AsanaStory>> AddCommentAsync(
        [ActionParam(Description = "태스크 GID", Required = true)] string taskGid,
        [ActionParam(Description = "코멘트 내용", Required = true)] string text,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrEmpty(taskGid) || string.IsNullOrEmpty(text))
            {
                return Error.Validation("TaskGid and text are required");
            }

            var storyData = new Dictionary<string, object>
            {
                ["text"] = text
            };

            var content = JsonContent.Create(new { data = storyData }, options: JsonOptions);
            var response = await _httpClient.PostAsync(
                $"{AsanaApiBase}/tasks/{taskGid}/stories", content, ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                return Error.External($"Asana API error: {error}");
            }

            var result = await response.Content.ReadFromJsonAsync<AsanaResponse<AsanaStory>>(
                JsonOptions, ct);

            _logger.LogInformation("Added comment to task: {TaskGid}", taskGid);

            return result?.Data ?? throw new InvalidOperationException("Failed to parse story response");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add comment to task {TaskGid}", taskGid);
            return Error.External($"Failed to add comment: {ex.Message}");
        }
    }

    /// <summary>
    /// 프로젝트를 생성합니다.
    /// </summary>
    [Action(
        Name = "CreateProject",
        Description = "새 프로젝트를 생성합니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<AsanaProject>> CreateProjectAsync(
        [ActionParam(Description = "프로젝트 이름", Required = true)] string name,
        [ActionParam(Description = "프로젝트 설명")] string? notes = null,
        [ActionParam(Description = "워크스페이스 GID")] string? workspaceGid = null,
        [ActionParam(Description = "팀 GID")] string? teamGid = null,
        [ActionParam(Description = "프로젝트 색상")] string? color = null,
        CancellationToken ct = default)
    {
        try
        {
            var wsGid = workspaceGid ?? _defaultWorkspaceGid;
            if (string.IsNullOrEmpty(wsGid))
            {
                return Error.Validation("WorkspaceGid is required");
            }

            if (string.IsNullOrEmpty(name))
            {
                return Error.Validation("Project name is required");
            }

            var projectData = new Dictionary<string, object>
            {
                ["name"] = name,
                ["workspace"] = wsGid
            };

            if (!string.IsNullOrEmpty(notes))
                projectData["notes"] = notes;
            if (!string.IsNullOrEmpty(teamGid))
                projectData["team"] = teamGid;
            if (!string.IsNullOrEmpty(color))
                projectData["color"] = color;

            var content = JsonContent.Create(new { data = projectData }, options: JsonOptions);
            var response = await _httpClient.PostAsync($"{AsanaApiBase}/projects", content, ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                return Error.External($"Asana API error: {error}");
            }

            var result = await response.Content.ReadFromJsonAsync<AsanaResponse<AsanaProject>>(
                JsonOptions, ct);

            _logger.LogInformation("Created project: {ProjectName}", name);

            return result?.Data ?? throw new InvalidOperationException("Failed to parse project response");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create project");
            return Error.External($"Failed to create project: {ex.Message}");
        }
    }

    /// <summary>
    /// 사용자를 검색합니다.
    /// </summary>
    [Action(
        Name = "SearchUsers",
        Description = "워크스페이스의 사용자를 검색합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<AsanaUser[]>> SearchUsersAsync(
        [ActionParam(Description = "워크스페이스 GID")] string? workspaceGid = null,
        CancellationToken ct = default)
    {
        try
        {
            var wsGid = workspaceGid ?? _defaultWorkspaceGid;
            if (string.IsNullOrEmpty(wsGid))
            {
                return Error.Validation("WorkspaceGid is required");
            }

            var response = await _httpClient.GetAsync(
                $"{AsanaApiBase}/workspaces/{wsGid}/users?opt_fields=name,email,photo", ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                return Error.External($"Asana API error: {error}");
            }

            var result = await response.Content.ReadFromJsonAsync<AsanaResponse<AsanaUser[]>>(
                JsonOptions, ct);

            return result?.Data ?? Array.Empty<AsanaUser>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to search users");
            return Error.External($"Failed to search users: {ex.Message}");
        }
    }

    #endregion

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public override Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Asana plugin shutting down");
        return Task.FromResult(Result.Success());
    }
}

#region Asana API Models

public record AsanaResponse<T>(T Data);

public record AsanaWorkspace(
    [property: JsonPropertyName("gid")] string Gid,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("is_organization")] bool IsOrganization
);

public record AsanaProject(
    [property: JsonPropertyName("gid")] string Gid,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("notes")] string? Notes,
    [property: JsonPropertyName("color")] string? Color,
    [property: JsonPropertyName("archived")] bool Archived,
    [property: JsonPropertyName("created_at")] DateTimeOffset? CreatedAt,
    [property: JsonPropertyName("modified_at")] DateTimeOffset? ModifiedAt,
    [property: JsonPropertyName("owner")] AsanaUser? Owner,
    [property: JsonPropertyName("team")] AsanaTeam? Team
);

public record AsanaTask(
    [property: JsonPropertyName("gid")] string Gid,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("notes")] string? Notes,
    [property: JsonPropertyName("completed")] bool Completed,
    [property: JsonPropertyName("due_on")] string? DueOn,
    [property: JsonPropertyName("assignee")] AsanaUser? Assignee,
    [property: JsonPropertyName("tags")] AsanaTag[]? Tags,
    [property: JsonPropertyName("created_at")] DateTimeOffset? CreatedAt,
    [property: JsonPropertyName("modified_at")] DateTimeOffset? ModifiedAt
);

public record AsanaUser(
    [property: JsonPropertyName("gid")] string Gid,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("email")] string? Email,
    [property: JsonPropertyName("photo")] AsanaPhoto? Photo
);

public record AsanaPhoto(
    [property: JsonPropertyName("image_128x128")] string? Image128
);

public record AsanaTeam(
    [property: JsonPropertyName("gid")] string Gid,
    [property: JsonPropertyName("name")] string Name
);

public record AsanaTag(
    [property: JsonPropertyName("gid")] string Gid,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("color")] string? Color
);

public record AsanaStory(
    [property: JsonPropertyName("gid")] string Gid,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("created_by")] AsanaUser? CreatedBy
);

#endregion
