using System.Reflection;
using LaboMax.Core;
using LaboMax.Core.Api;
using LaboMax.Core.Configuration;
using LaboMax.Core.Data;
using LaboMax.Core.Health;
using LaboMax.Core.LLM;
using LaboMax.Core.Orchestration;
using LaboMax.Core.Policy;
using LaboMax.Core.Security;
using LaboMax.Core.Services;
using LaboMax.Core.Workflow;
using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Options;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Formatting.Compact;
using Telemetry = LaboMax.Shared.Telemetry;

// ============================================================================
// LaboMax Core Service - Entry Point
// Windows 24/7 Autonomous Work Automation Agent OS
// ============================================================================

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Debug()
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", Telemetry.ServiceName)
    .Enrich.WithProperty("Version", Telemetry.ServiceVersion)
    .WriteTo.Console()
    .WriteTo.File(
        new CompactJsonFormatter(),
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LaboMax", "logs", "core-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 30)
    .CreateLogger();

try
{
    Log.Information("Starting LaboMax Core Service v{Version}", Telemetry.ServiceVersion);

    var builder = WebApplication.CreateBuilder(args);

    // Configuration
    builder.Configuration
        .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
        .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: true)
        .AddEnvironmentVariables("LABOMAX_");

    // Serilog
    builder.Services.AddSerilog();

    // Windows Service support
    builder.Services.AddWindowsService(options =>
    {
        options.ServiceName = "LaboMax Core Service";
    });

    // Configuration options
    builder.Services.Configure<CoreOptions>(builder.Configuration.GetSection("Core"));
    builder.Services.Configure<LlmOptions>(builder.Configuration.GetSection("LLM"));
    builder.Services.Configure<SecurityOptions>(builder.Configuration.GetSection("Security"));
    builder.Services.Configure<HealthOptions>(builder.Configuration.GetSection("Health"));
    builder.Services.Configure<DatabaseOptions>(builder.Configuration.GetSection("Database"));
    builder.Services.Configure<LlmFirewallOptions>(builder.Configuration.GetSection("Security:LlmFirewall"));

    // Core services
    builder.Services.AddSingleton<ISecretsManager, DpapiSecretsManager>();
    builder.Services.AddSingleton<IDurableQueue, SqliteDurableQueue>();
    builder.Services.AddSingleton<IAuditLog, SqliteAuditLog>();
    builder.Services.AddSingleton<ISafetyBudgetManager, SafetyBudgetManager>();
    builder.Services.AddSingleton<IPolicyEngine, PolicyEngine>();
    builder.Services.AddSingleton<IHealthMonitor, HealthMonitor>();

    // LLM services
    builder.Services.AddSingleton<ILlmGateway, LlmGateway>();
    builder.Services.AddSingleton<ILlmRouter, LlmRouter>();
    builder.Services.AddSingleton<ILlmFirewall, LlmFirewall>();
    builder.Services.AddSingleton<IPromptCache, PromptCache>();

    // Workflow services
    builder.Services.AddSingleton<IWorkflowEngine, DagWorkflowEngine>();
    builder.Services.AddSingleton<IPlanCompiler, PlanCompiler>();
    builder.Services.AddSingleton<IPluginManager, PluginManager>();
    builder.Services.AddSingleton<IStepExecutor, StepExecutor>();

    // Orchestration
    builder.Services.AddSingleton<IOrchestrator, Orchestrator>();
    builder.Services.AddSingleton<IJobProcessor, JobProcessor>();

    // Job Service for REST API
    builder.Services.AddSingleton<IJobService, JobService>();

    // Background services
    builder.Services.AddHostedService<CoreWorkerService>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<IHealthMonitor>() as HealthMonitor ?? throw new InvalidOperationException());

    // HTTP clients
    builder.Services.AddHttpClient("default");

    // Memory cache
    builder.Services.AddMemoryCache();

    // REST API Controllers
    builder.Services.AddControllers();
    builder.Services.AddEndpointsApiExplorer();

    // Swagger / OpenAPI documentation
    builder.Services.AddSwaggerGen(options =>
    {
        options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
        {
            Title = "LaboMax API",
            Version = "v1",
            Description = """
                LaboMax REST API - Windows 자율 업무 자동화 에이전트 OS

                ## 기능
                - 작업(Job) 관리: 생성, 조회, 취소, 재시도
                - 플러그인 관리: 목록, 상세, 액션 실행
                - 스케줄링: Cron, Interval, One-time 작업 예약
                - 안전 예산: 리스크 레벨별 일일 작업 제한
                - 헬스 체크: 서비스 상태 모니터링

                ## 플러그인
                - OSControl: 마우스, 키보드, 프로세스 제어
                - Shell: PowerShell, CMD, WSL Bash 실행
                - FileSystem: 파일 읽기/쓰기/삭제
                - Browser: 웹 자동화 (Playwright)
                - Email: SMTP/IMAP 이메일 송수신
                - Database: SQL Server/SQLite/PostgreSQL/MySQL 쿼리
                - OCR: 이미지에서 텍스트 추출
                - Webhook: Slack, Discord, Teams 연동
                """,
            Contact = new Microsoft.OpenApi.Models.OpenApiContact
            {
                Name = "LaboMax Team",
                Url = new Uri("https://github.com/labomax")
            },
            License = new Microsoft.OpenApi.Models.OpenApiLicense
            {
                Name = "MIT License",
                Url = new Uri("https://opensource.org/licenses/MIT")
            }
        });

        // Add operation tags
        options.TagActionsBy(api => new[] { api.GroupName ?? api.ActionDescriptor.RouteValues["controller"] ?? "Default" });
        options.DocInclusionPredicate((_, _) => true);

        // Enable annotations
        options.EnableAnnotations();
    });

    // CORS for UI
    builder.Services.AddCors(options =>
    {
        options.AddDefaultPolicy(policy =>
        {
            policy.AllowAnyOrigin()
                  .AllowAnyMethod()
                  .AllowAnyHeader();
        });
    });

    // gRPC services
    builder.Services.AddGrpc();

    // Performance options
    builder.Services.Configure<PerformanceOptions>(builder.Configuration.GetSection("Performance"));

    // OpenTelemetry - distributed tracing and metrics
    builder.Services.AddOpenTelemetry()
        .ConfigureResource(resource => resource
            .AddService(
                serviceName: "LaboMax.Core",
                serviceVersion: Telemetry.ServiceVersion))
        .WithTracing(tracing => tracing
            .AddSource(Telemetry.ActivitySource.Name)
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddGrpcClientInstrumentation()
            .AddOtlpExporter(options =>
            {
                // Local OTLP collector (e.g., Jaeger, Zipkin)
                options.Endpoint = new Uri(
                    builder.Configuration["OpenTelemetry:OtlpEndpoint"] ?? "http://localhost:4317");
            }))
        .WithMetrics(metrics => metrics
            .AddMeter(Telemetry.Meter.Name)
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddRuntimeInstrumentation()
            .AddPrometheusExporter());

    // Register database initializer
    builder.Services.AddSingleton<DatabaseInitializer>();

    var app = builder.Build();

    // Initialize database on startup
    var dbInitializer = app.Services.GetRequiredService<DatabaseInitializer>();
    await dbInitializer.InitializeAsync();

    var dbOptions = app.Services.GetRequiredService<IOptions<DatabaseOptions>>();
    Log.Information("Database initialized at {Path}", dbOptions.Value.ConnectionString);

    // Register OSControlPlugin
    var pluginManager = app.Services.GetRequiredService<IPluginManager>() as PluginManager;
    if (pluginManager != null)
    {
        var osControlLogger = app.Services.GetRequiredService<ILoggerFactory>()
            .CreateLogger<LaboMax.Plugins.OSControl.OSControlPlugin>();
        var osControlPlugin = new LaboMax.Plugins.OSControl.OSControlPlugin(osControlLogger);
        pluginManager.RegisterPlugin(osControlPlugin);
        Log.Information("Registered OSControlPlugin");
    }

    // Configure HTTP pipeline
    app.UseCors();

    // Swagger UI - API 문서화
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "LaboMax API v1");
        options.RoutePrefix = "swagger";  // http://localhost:5001/swagger
        options.DocumentTitle = "LaboMax API Documentation";
        options.DisplayRequestDuration();
        options.EnableDeepLinking();
        options.EnableFilter();
        options.ShowExtensions();
    });

    app.UseRouting();

    // Map controllers
    app.MapControllers();

    // Health endpoint
    app.MapGet("/health", () => Results.Ok(new { status = "healthy", timestamp = DateTimeOffset.UtcNow }));

    // Dashboard stats endpoint (for UI)
    app.MapGet("/api/dashboard/stats", async (IJobService jobService, CancellationToken ct) =>
    {
        var query = new JobQuery { Limit = 100 };
        var result = await jobService.ListJobsAsync(query, ct);

        if (result.IsFailure)
        {
            return Results.Ok(new
            {
                ActiveJobs = 0,
                CompletedToday = 0,
                BudgetRemaining = 100,
                ActivePlugins = 0
            });
        }

        var jobs = result.Value.Items;
        var today = DateTimeOffset.UtcNow.Date;

        return Results.Ok(new
        {
            ActiveJobs = jobs.Count(j => j.Status == JobStatus.Running || j.Status == JobStatus.Planning),
            CompletedToday = jobs.Count(j => j.Status == JobStatus.Completed && j.CompletedAt?.Date == today),
            BudgetRemaining = 100, // TODO: Get from SafetyBudgetManager
            ActivePlugins = 0 // TODO: Get from PluginManager
        });
    });

    // Recent jobs endpoint (for UI)
    app.MapGet("/api/jobs/recent", async (int count, IJobService jobService, CancellationToken ct) =>
    {
        var query = new JobQuery { Limit = count };
        var result = await jobService.ListJobsAsync(query, ct);

        if (result.IsFailure)
        {
            return Results.Ok(Array.Empty<object>());
        }

        return Results.Ok(result.Value.Items.Select(j => new
        {
            Id = j.Id.ToString(),
            Title = j.Goal.Description,
            Status = j.Status.ToString(),
            Time = j.CreatedAt.ToString("HH:mm")
        }));
    });

    // Goals endpoint (for UI to submit new goals)
    app.MapPost("/api/goals", async (GoalSubmitRequest request, IJobService jobService, CancellationToken ct) =>
    {
        // Validate empty description
        if (string.IsNullOrWhiteSpace(request.Description))
        {
            return Results.BadRequest(new { error = "Goal description is required" });
        }

        var goal = new Goal { Description = request.Description };
        var result = await jobService.CreateJobAsync(goal, null, ct);

        if (result.IsFailure)
        {
            return Results.BadRequest(new { error = result.Error.Message });
        }

        return Results.Ok(new { JobId = result.Value.Id.ToString() });
    });

    // Settings endpoints
    app.MapGet("/api/settings/llm", async (ISecretsManager secrets) =>
    {
        var openAiResult = await secrets.GetSecretAsync("openai_api_key");
        var anthropicResult = await secrets.GetSecretAsync("anthropic_api_key");
        var hasOpenAiKey = openAiResult.IsSuccess;
        var hasAnthropicKey = anthropicResult.IsSuccess;

        return Results.Ok(new
        {
            HasOpenAiKey = hasOpenAiKey,
            HasAnthropicKey = hasAnthropicKey,
            DefaultProvider = hasOpenAiKey ? "openai" : (hasAnthropicKey ? "anthropic" : "none")
        });
    });

    app.MapPost("/api/settings/llm/openai", async (ApiKeyRequest request, ISecretsManager secrets) =>
    {
        var result = await secrets.SetSecretAsync("openai_api_key", request.ApiKey);
        return result.IsSuccess ? Results.Ok() : Results.BadRequest(new { error = result.Error.Message });
    });

    app.MapPost("/api/settings/llm/anthropic", async (ApiKeyRequest request, ISecretsManager secrets) =>
    {
        var result = await secrets.SetSecretAsync("anthropic_api_key", request.ApiKey);
        return result.IsSuccess ? Results.Ok() : Results.BadRequest(new { error = result.Error.Message });
    });

    // Jobs API - Full CRUD
    app.MapGet("/api/jobs", async (int? limit, string? status, IJobService jobService, CancellationToken ct) =>
    {
        JobStatus? parsedStatus = null;
        if (!string.IsNullOrEmpty(status) && Enum.TryParse<JobStatus>(status, true, out var jobStatus))
        {
            parsedStatus = jobStatus;
        }
        var query = new JobQuery { Limit = limit ?? 50, Status = parsedStatus };
        var result = await jobService.ListJobsAsync(query, ct);
        if (result.IsFailure) return Results.Ok(new { Items = Array.Empty<object>(), TotalCount = 0 });

        return Results.Ok(new
        {
            Items = result.Value.Items.Select(j => new
            {
                Id = j.Id.ToString(),
                Description = j.Goal.Description,
                Status = j.Status.ToString(),
                CreatedAt = j.CreatedAt,
                StartedAt = j.StartedAt,
                CompletedAt = j.CompletedAt,
                Progress = j.Status == JobStatus.Completed ? 100 : (j.Status == JobStatus.Running ? 50 : 0),
                StepCount = j.Plan?.Steps.Count ?? 0,
                Error = j.Error
            }),
            TotalCount = result.Value.TotalCount
        });
    });

    app.MapGet("/api/jobs/{id}", async (string id, IJobService jobService, CancellationToken ct) =>
    {
        if (!Guid.TryParse(id, out var jobGuid))
        {
            return Results.BadRequest(new { error = "Invalid job ID format" });
        }

        var result = await jobService.GetJobAsync(new JobId(jobGuid), ct);
        if (result.IsFailure) return Results.NotFound(new { error = result.Error.Message });

        var j = result.Value;
        return Results.Ok(new
        {
            Id = j.Id.ToString(),
            Description = j.Goal.Description,
            Status = j.Status.ToString(),
            CreatedAt = j.CreatedAt,
            StartedAt = j.StartedAt,
            CompletedAt = j.CompletedAt,
            Progress = j.Status == JobStatus.Completed ? 100 : (j.Status == JobStatus.Running ? 50 : 0),
            Steps = j.Plan?.Steps.Select(s => new { s.Id, s.Name, s.PluginId, s.ActionName }) ?? Enumerable.Empty<object>(),
            Error = j.Error
        });
    });

    app.MapPost("/api/jobs/{id}/cancel", async (string id, IJobService jobService, CancellationToken ct) =>
    {
        if (!Guid.TryParse(id, out var jobGuid))
        {
            return Results.BadRequest(new { error = "Invalid job ID format" });
        }

        var result = await jobService.CancelJobAsync(new JobId(jobGuid), ct);
        return result.IsSuccess ? Results.Ok() : Results.BadRequest(new { error = result.Error.Message });
    });

    app.MapPost("/api/jobs/{id}/retry", async (string id, IJobService jobService, CancellationToken ct) =>
    {
        if (!Guid.TryParse(id, out var jobGuid))
        {
            return Results.BadRequest(new { error = "Invalid job ID format" });
        }

        var result = await jobService.RetryJobAsync(new JobId(jobGuid), ct);
        return result.IsSuccess ? Results.Ok() : Results.BadRequest(new { error = result.Error.Message });
    });

    // Plugins API
    app.MapGet("/api/plugins", async (IPluginManager pluginManager, CancellationToken ct) =>
    {
        var plugins = await pluginManager.ListPluginsAsync(ct);
        return Results.Ok(new
        {
            Items = plugins.Select(p => new
            {
                Id = p.PluginId,
                Name = p.PluginId,
                State = p.State.ToString(),
                IsHealthy = p.IsHealthy,
                LastHealthCheck = p.LastHealthCheck,
                LastError = p.LastError
            }),
            TotalCount = plugins.Count
        });
    });

    app.MapGet("/api/plugins/{id}", async (string id, IPluginManager pluginManager, CancellationToken ct) =>
    {
        var result = await pluginManager.GetPluginAsync(id, ct);
        if (result.IsFailure) return Results.NotFound(new { error = result.Error.Message });

        var plugin = result.Value;
        var manifest = plugin.Manifest;
        return Results.Ok(new
        {
            Id = manifest.Id,
            Name = manifest.DisplayName,
            Version = manifest.Version,
            Description = manifest.Description,
            Author = manifest.Author,
            Actions = manifest.Actions.Select(a => new { a.Name, a.Description, Risk = a.Risk.ToString() })
        });
    });

    // Direct plugin action execution endpoint
    app.MapPost("/api/plugins/{pluginId}/actions/{actionName}", async (
        string pluginId,
        string actionName,
        ActionExecuteRequest request,
        IPluginManager pluginManager,
        CancellationToken ct) =>
    {
        var pluginResult = await pluginManager.GetPluginAsync(pluginId, ct);
        if (pluginResult.IsFailure)
            return Results.NotFound(new { error = pluginResult.Error.Message });

        var plugin = pluginResult.Value;

        // Use reflection to invoke the action method
        var pluginType = plugin.GetType();
        var method = pluginType.GetMethods()
            .FirstOrDefault(m =>
            {
                var attr = m.GetCustomAttribute<LaboMax.SDK.ActionAttribute>();
                return attr != null && attr.Name.Equals(actionName, StringComparison.OrdinalIgnoreCase);
            });

        if (method == null)
            return Results.NotFound(new { error = $"Action '{actionName}' not found in plugin '{pluginId}'" });

        try
        {
            // Build method parameters from request
            var parameters = method.GetParameters();
            var args = new List<object?>();

            foreach (var param in parameters)
            {
                if (param.ParameterType == typeof(CancellationToken))
                {
                    args.Add(ct);
                }
                else if (request.Parameters != null && request.Parameters.TryGetValue(param.Name ?? "", out var value))
                {
                    // Convert JsonElement to appropriate type
                    args.Add(ConvertParameter(value, param.ParameterType));
                }
                else if (param.HasDefaultValue)
                {
                    args.Add(param.DefaultValue);
                }
                else
                {
                    args.Add(null);
                }
            }

            var resultTask = method.Invoke(plugin, args.ToArray());
            if (resultTask is Task task)
            {
                await task.ConfigureAwait(false);

                // Get result from Task<T>
                var taskType = resultTask.GetType();
                if (taskType.IsGenericType)
                {
                    var resultProp = taskType.GetProperty("Result");
                    var resultValue = resultProp?.GetValue(resultTask);
                    return Results.Ok(new { success = true, result = resultValue?.ToString() });
                }
            }

            return Results.Ok(new { success = true });
        }
        catch (Exception ex)
        {
            return Results.BadRequest(new { error = ex.InnerException?.Message ?? ex.Message });
        }
    });

    // Logs API
    app.MapGet("/api/logs", async (int? limit, string? level, IAuditLog auditLog, CancellationToken ct) =>
    {
        AuditSeverity? parsedSeverity = null;
        if (!string.IsNullOrEmpty(level) && Enum.TryParse<AuditSeverity>(level, true, out var severity))
        {
            parsedSeverity = severity;
        }
        var query = new AuditQuery { Limit = limit ?? 100, MinSeverity = parsedSeverity };
        var result = await auditLog.QueryAsync(query, ct);
        if (result.IsFailure) return Results.Ok(new { Items = Array.Empty<object>(), TotalCount = 0 });

        return Results.Ok(new
        {
            Items = result.Value.Select(e => new
            {
                Id = e.Id.ToString(),
                Timestamp = e.Timestamp,
                EventType = e.EventType.ToString(),
                Severity = e.Severity.ToString(),
                Source = e.Source,
                Description = e.Description,
                JobId = e.JobId?.ToString()
            }),
            TotalCount = result.Value.Count
        });
    });

    // Safety Budget API
    app.MapGet("/api/safety/budget", async (ISafetyBudgetManager budgetManager, CancellationToken ct) =>
    {
        var result = await budgetManager.GetBudgetStatusAsync(ct);
        if (result.IsFailure) return Results.Problem(result.Error.Message);

        var status = result.Value;
        return Results.Ok(new
        {
            AsOf = status.AsOf,
            Budgets = status.Budgets.Select(b => new
            {
                RiskLevel = b.Key.ToString(),
                DailyLimit = b.Value.DailyLimit,
                Used = b.Value.Used,
                Remaining = b.Value.Remaining
            })
        });
    });

    app.MapPost("/api/safety/budget/reset", () =>
    {
        // Budget reset is automatic at midnight, manual reset not supported
        return Results.Ok(new { message = "Budget resets automatically at midnight" });
    });

    // Health API (detailed)
    app.MapGet("/api/health/detailed", async (IHealthMonitor healthMonitor, CancellationToken ct) =>
    {
        var status = await healthMonitor.GetHealthAsync(ct);
        var circuitBreakers = await healthMonitor.GetAllCircuitBreakersAsync(ct);
        return Results.Ok(new
        {
            Status = status.Status.ToString(),
            Timestamp = status.Timestamp,
            Version = status.Version,
            UptimeSeconds = status.UptimeSeconds,
            Checks = status.Checks.Select(c => new
            {
                Name = c.Key,
                Status = c.Value.Status.ToString(),
                Message = c.Value.Message,
                Error = c.Value.Error
            }),
            CircuitBreakers = circuitBreakers.Select(cb => new
            {
                ServiceName = cb.ServiceName,
                State = cb.State.ToString(),
                FailureCount = cb.FailureCount,
                LastFailure = cb.LastFailure
            })
        });
    });

    Log.Information("LaboMax Core Service listening on http://localhost:5001");

    await app.RunAsync();
}
catch (Exception ex)
{
    Log.Fatal(ex, "LaboMax Core Service terminated unexpectedly");
    return 1;
}
finally
{
    Log.CloseAndFlush();
}

// Helper to convert JsonElement to target type
static object? ConvertParameter(System.Text.Json.JsonElement element, Type targetType)
{
    var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;

    return element.ValueKind switch
    {
        System.Text.Json.JsonValueKind.String => underlying == typeof(string)
            ? element.GetString()
            : Convert.ChangeType(element.GetString(), underlying),
        System.Text.Json.JsonValueKind.Number when underlying == typeof(int) => element.GetInt32(),
        System.Text.Json.JsonValueKind.Number when underlying == typeof(long) => element.GetInt64(),
        System.Text.Json.JsonValueKind.Number when underlying == typeof(double) => element.GetDouble(),
        System.Text.Json.JsonValueKind.Number when underlying == typeof(float) => element.GetSingle(),
        System.Text.Json.JsonValueKind.True => true,
        System.Text.Json.JsonValueKind.False => false,
        System.Text.Json.JsonValueKind.Null => null,
        _ => element.GetRawText()
    };
}

return 0;

// Request models
record GoalSubmitRequest(string Description);
record ApiKeyRequest(string ApiKey);
record ActionExecuteRequest(Dictionary<string, System.Text.Json.JsonElement>? Parameters);
