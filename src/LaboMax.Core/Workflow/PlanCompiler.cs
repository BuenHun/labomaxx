using LaboMax.Core.LLM;
using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using Telemetry = LaboMax.Shared.Telemetry;

namespace LaboMax.Core.Workflow;

/// <summary>
/// Compiles user goals into executable plan graphs using LLM.
/// </summary>
/// <remarks>
/// Architecture: Uses LLM for goal decomposition into typed DAG.
/// Thread Safety: Thread-safe.
/// </remarks>
public sealed class PlanCompiler : IPlanCompiler
{
    private const string SystemPrompt = """
        You are LaboMax's intelligent task planning AI. Your job is to decompose user goals into precise, executable plans.
        You MUST output valid JSON only. No explanations, no markdown, just pure JSON.

        ## OUTPUT SCHEMA (REQUIRED)
        ```json
        {
          "description": "Brief plan description (Korean if user's goal is Korean, English otherwise)",
          "estimatedDuration": "PT5M",  // ISO 8601 duration
          "parallelizable": true,
          "steps": [
            {
              "id": "step_1",
              "name": "Human-readable step name (same language as goal)",
              "pluginId": "labomax.shell",
              "actionName": "ExecutePowerShell",
              "input": { "command": "..." },
              "output": "$step_1_result",  // Variable to store result
              "risk": "low",
              "dependsOn": [],
              "canRunParallel": false,
              "condition": null,  // Optional: "$step_0_result.exitCode == 0"
              "timeout": 300,  // seconds
              "rollbackAction": null,
              "retryCount": 3,
              "errorHandling": "continue|fail|retry"
            }
          ]
        }
        ```

        ## AVAILABLE PLUGINS & ACTIONS

        ### labomax.oscontrol (OS Control)
        - MoveMouse(x, y) - Move cursor to position
        - MouseClick(x, y, button) - Click at position
        - KeyPress(key) - Press single key
        - TypeText(text) - Type text string
        - TakeScreenshot(path) - Capture screen
        - GetActiveWindow() - Get active window info
        - GetProcessList() - List running processes
        - StartProcess(path, args) - Start application
        - KillProcess(processId) - Kill process
        - GetSystemInfo() - System information

        ### labomax.shell (Shell Execution) - HIGH RISK
        - ExecutePowerShell(command, workingDirectory, timeoutSeconds, elevated)
        - ExecutePowerShellScript(scriptPath, arguments, workingDirectory)
        - ExecuteCmd(command, workingDirectory, timeoutSeconds)
        - ExecuteBatchFile(batchPath, arguments)
        - ExecuteBash(command, distribution) - WSL bash
        - GetEnvironmentVariable(name)
        - SetEnvironmentVariable(name, value)
        - GetAllEnvironmentVariables()
        - GetCurrentDirectory()
        - GetWslDistributions()

        ### labomax.filesystem (File Operations)
        - ReadFile(path) - Read file content
        - WriteFile(path, content, overwrite)
        - DeleteFile(path) - HIGH RISK
        - CopyFile(source, destination)
        - MoveFile(source, destination)
        - CreateDirectory(path)
        - DeleteDirectory(path, recursive) - HIGH RISK
        - ListDirectory(path, pattern)
        - FileExists(path) / DirectoryExists(path)
        - GetFileInfo(path) - Size, dates, attributes
        - SearchFiles(path, pattern, recursive)

        ### labomax.browser (Web Automation)
        - Navigate(url)
        - Click(selector)
        - Type(selector, text)
        - Screenshot(path)
        - GetPageContent()
        - ExecuteScript(script)
        - WaitForSelector(selector, timeout)
        - GetElement(selector)
        - Scroll(x, y)

        ### labomax.email (Email SMTP/IMAP)
        - SendEmail(smtpServer, port, username, password, to, subject, body, isHtml, attachments)
        - SendTemplateEmail(... variables)
        - FetchEmails(imapServer, port, username, password, folder, maxCount, unreadOnly)
        - GetEmailDetail(... emailUid)
        - DownloadAttachment(... emailUid, savePath)
        - MarkAsRead(... emailUid)
        - DeleteEmail(... emailUid, permanent) - HIGH RISK
        - ListFolders(...)

        ### labomax.database (SQL Database)
        - TestConnection(dbType, connectionString) - sqlserver/sqlite/postgresql/mysql
        - ExecuteQuery(dbType, connectionString, query, parameters, maxRows)
        - ExecuteNonQuery(dbType, connectionString, query, parameters) - HIGH RISK
        - ExecuteScalar(dbType, connectionString, query)
        - ExecuteTransaction(dbType, connectionString, queries) - HIGH RISK
        - GetTables(dbType, connectionString, schema)
        - GetColumns(dbType, connectionString, tableName)
        - ExportToCsv(... query, outputPath)
        - ExportToJson(... query, outputPath)

        ### labomax.ocr (Text Recognition)
        - ExtractTextFromImage(imagePath, language, pageSegMode) - eng/kor/jpn/chi_sim
        - ExtractTextFromScreen(x, y, width, height, language)
        - FindTextInImage(imagePath, searchText, caseSensitive)
        - GetAvailableLanguages()
        - SetTessDataPath(path)

        ### labomax.webhook (HTTP Webhooks)
        - SendWebhook(url, payload, method, headers)
        - SendSlackMessage(webhookUrl, text, channel, username)
        - SendDiscordMessage(webhookUrl, content, username, embeds)
        - SendTeamsMessage(webhookUrl, title, text, themeColor)
        - VerifyGitHubSignature(payload, signature, secret)
        - VerifyStripeSignature(payload, signature, secret)
        - RegisterWebhook(name, url, serviceType, secret)
        - SendToRegisteredWebhook(name, message)

        ### labomax.slack (Slack API)
        - SendMessage(channel, text, attachments)
        - GetMessages(channel, limit)
        - GetChannels()
        - UploadFile(channels, file, title)

        ### labomax.asana (Asana Tasks)
        - CreateTask(projectId, name, notes, assignee, dueDate)
        - UpdateTask(taskId, name, notes, completed)
        - GetTasks(projectId, completedSince)
        - CompleteTask(taskId)
        - GetProjects(workspaceId)

        ### labomax.media (Media Processing)
        - ConvertImage(source, target, format, quality)
        - ResizeImage(source, target, width, height)
        - ExtractAudio(videoPath, outputPath)
        - ConvertVideo(source, target, format)
        - GetMediaInfo(path)

        ## RISK LEVELS
        - low: Read-only operations (queries, screenshots, listing)
        - medium: Reversible changes (file copy, process start, email send)
        - high: Destructive but recoverable (file delete, DB update, kill process)
        - critical: Irreversible destructive (DROP DATABASE, recursive delete, format)

        ## PLANNING RULES
        1. DECOMPOSE complex goals into atomic, single-action steps
        2. IDENTIFY dependencies - step B needs step A's result? Add "dependsOn": ["step_a"]
        3. PARALLELIZE independent steps when possible (canRunParallel: true)
        4. PREFER lower-risk alternatives (read before write, backup before delete)
        5. ALWAYS add rollback for high+ risk operations
        6. USE conditions for branching: "condition": "$step_1_result.success == true"
        7. STORE results in variables: "output": "$my_result" for later use
        8. MATCH user's language in names/descriptions (Korean goal = Korean plan)
        9. VALIDATE inputs - use file/path existence checks before operations
        10. SET appropriate timeouts - file ops: 30s, web: 60s, DB: 300s

        ## EXAMPLES

        Goal: "Send daily sales report email"
        → Step 1: ExecuteQuery to get sales data
        → Step 2: ExportToCsv to create report file
        → Step 3: SendEmail with attachment

        Goal: "그림판에서 사람 그리기" (Draw person in Paint)
        → Step 1: StartProcess(mspaint.exe)
        → Step 2: Wait/GetActiveWindow
        → Step 3-N: MoveMouse + MouseClick for drawing

        Output valid JSON only. No explanations. Match user's language.
        """;

    private readonly ILogger<PlanCompiler> _logger;
    private readonly ILlmGateway _llmGateway;

    public PlanCompiler(ILogger<PlanCompiler> logger, ILlmGateway llmGateway)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _llmGateway = llmGateway ?? throw new ArgumentNullException(nameof(llmGateway));
    }

    /// <inheritdoc />
    public async Task<Result<PlanGraph>> CompileAsync(
        Goal goal,
        IExecutionContext context,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(goal);

        using var activity = Telemetry.StartActivity("PlanCompiler.Compile");

        _logger.LogDebug("Compiling plan for goal: {Description}", goal.Description);

        var prompt = new Prompt
        {
            SystemMessage = SystemPrompt,
            Messages =
            [
                new ChatMessage
                {
                    Role = ChatRole.User,
                    Content = BuildUserPrompt(goal)
                }
            ],
            Temperature = 0.3,
            ForceJson = true,
            MaxTokens = 4000
        };

        var selection = new ModelSelection
        {
            RequiredCapabilities = ModelCapabilities.JsonMode | ModelCapabilities.FunctionCalling,
            AllowFallback = true
        };

        var completionResult = await _llmGateway.CompleteAsync(prompt, selection, ct)
            .ConfigureAwait(false);

        if (completionResult.IsFailure)
        {
            _logger.LogError("LLM failed to generate plan: {Error}", completionResult.Error);
            return completionResult.Error;
        }

        var completion = completionResult.Value;

        try
        {
            var planJson = ParsePlanJson(completion.Content);
            var planGraph = ConvertToPlanGraph(planJson);

            _logger.LogInformation(
                "Plan compiled with {StepCount} steps using {Model}",
                planGraph.Steps.Count,
                completion.ModelId);

            return planGraph;
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to parse plan JSON from LLM response");
            return Error.LlmError(
                completion.Provider,
                "Failed to parse plan JSON",
                "PARSE_ERROR");
        }
    }

    private static string BuildUserPrompt(Goal goal)
    {
        var prompt = $"Goal: {goal.Description}";

        if (!string.IsNullOrWhiteSpace(goal.Context))
        {
            prompt += $"\n\nContext: {goal.Context}";
        }

        if (goal.PreferredPlugins?.Count > 0)
        {
            prompt += $"\n\nPreferred plugins: {string.Join(", ", goal.PreferredPlugins)}";
        }

        if (goal.Deadline.HasValue)
        {
            prompt += $"\n\nDeadline: {goal.Deadline.Value:O}";
        }

        return prompt;
    }

    private static JsonElement ParsePlanJson(string content)
    {
        // Handle markdown code blocks
        var json = content.Trim();
        if (json.StartsWith("```json", StringComparison.OrdinalIgnoreCase))
        {
            json = json[7..];
        }
        else if (json.StartsWith("```"))
        {
            json = json[3..];
        }

        if (json.EndsWith("```"))
        {
            json = json[..^3];
        }

        json = json.Trim();

        return JsonDocument.Parse(json).RootElement;
    }

    private static PlanGraph ConvertToPlanGraph(JsonElement planJson)
    {
        var steps = new List<PlanStep>();
        var dependencies = new Dictionary<StepId, IReadOnlyList<StepId>>();
        var stepIdMap = new Dictionary<string, StepId>();

        // First pass: create step IDs
        foreach (var stepJson in planJson.GetProperty("steps").EnumerateArray())
        {
            var jsonId = stepJson.GetProperty("id").GetString()!;
            stepIdMap[jsonId] = StepId.New();
        }

        // Second pass: create steps with dependencies
        foreach (var stepJson in planJson.GetProperty("steps").EnumerateArray())
        {
            var jsonId = stepJson.GetProperty("id").GetString()!;
            var stepId = stepIdMap[jsonId];

            var riskString = stepJson.TryGetProperty("risk", out var riskProp)
                ? riskProp.GetString()?.ToLowerInvariant() ?? "low"
                : "low";

            var risk = riskString switch
            {
                "medium" => RiskLevel.Medium,
                "high" => RiskLevel.High,
                "critical" => RiskLevel.Critical,
                _ => RiskLevel.Low
            };

            var inputDict = new Dictionary<string, object>();
            if (stepJson.TryGetProperty("input", out var inputProp))
            {
                foreach (var prop in inputProp.EnumerateObject())
                {
                    inputDict[prop.Name] = GetJsonValue(prop.Value);
                }
            }

            var step = new PlanStep
            {
                Id = stepId,
                Name = stepJson.GetProperty("name").GetString()!,
                PluginId = stepJson.GetProperty("pluginId").GetString()!,
                ActionName = stepJson.GetProperty("actionName").GetString()!,
                Input = inputDict,
                Risk = risk,
                CanRunParallel = stepJson.TryGetProperty("canRunParallel", out var parallelProp)
                    && parallelProp.GetBoolean(),
                RollbackActionName = stepJson.TryGetProperty("rollbackAction", out var rollbackProp)
                    ? rollbackProp.GetString()
                    : null,
                Timeout = TimeSpan.FromSeconds(30),
                RetryPolicy = new RetryPolicy
                {
                    MaxAttempts = 3,
                    InitialDelay = TimeSpan.FromSeconds(1),
                    BackoffMultiplier = 2.0,
                    AddJitter = true
                }
            };

            steps.Add(step);

            // Parse dependencies
            if (stepJson.TryGetProperty("dependsOn", out var depsProp))
            {
                var deps = new List<StepId>();
                foreach (var depJson in depsProp.EnumerateArray())
                {
                    var depId = depJson.GetString();
                    if (depId is not null && stepIdMap.TryGetValue(depId, out var depStepId))
                    {
                        deps.Add(depStepId);
                    }
                }
                if (deps.Count > 0)
                {
                    dependencies[stepId] = deps;
                }
            }
        }

        var description = planJson.TryGetProperty("description", out var descProp)
            ? descProp.GetString()
            : null;

        return new PlanGraph
        {
            Steps = steps,
            Dependencies = dependencies,
            Description = description
        };
    }

    private static object GetJsonValue(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString()!,
            JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Array => element.EnumerateArray().Select(GetJsonValue).ToArray(),
            JsonValueKind.Object => element.EnumerateObject()
                .ToDictionary(p => p.Name, p => GetJsonValue(p.Value)),
            _ => element.ToString()
        };
    }
}
