using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LaboMax.Core.Mcp;

/// <summary>
/// MCP (Model Context Protocol) 서버 구현.
/// Claude Desktop, VS Code 등 MCP 클라이언트와 연동.
/// </summary>
public sealed class McpServer : IDisposable
{
    private readonly ILogger<McpServer> _logger;
    private readonly ConcurrentDictionary<string, McpTool> _tools = new();
    private readonly ConcurrentDictionary<string, McpResource> _resources = new();
    private readonly ConcurrentDictionary<string, McpPrompt> _prompts = new();
    private readonly McpServerInfo _serverInfo;
    private bool _initialized = false;

    /// <summary>
    /// 서버가 초기화되었는지 여부
    /// </summary>
    public bool IsInitialized => _initialized;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    public McpServer(ILogger<McpServer> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _serverInfo = new McpServerInfo(
            Name: "LaboMax",
            Version: "1.0.0",
            ProtocolVersion: "2024-11-05"
        );
    }

    /// <summary>
    /// MCP 서버 초기화
    /// </summary>
    public Task<Result<McpInitializeResult>> InitializeAsync(
        McpClientInfo clientInfo,
        CancellationToken ct = default)
    {
        _logger.LogInformation("MCP Initialize from client: {Name} {Version}",
            clientInfo.Name, clientInfo.Version);

        _initialized = true;

        return Task.FromResult(Result<McpInitializeResult>.Success(new McpInitializeResult(
            ProtocolVersion: _serverInfo.ProtocolVersion,
            ServerInfo: _serverInfo,
            Capabilities: new McpCapabilities(
                Tools: new McpToolsCapability(ListChanged: true),
                Resources: new McpResourcesCapability(Subscribe: true, ListChanged: true),
                Prompts: new McpPromptsCapability(ListChanged: true),
                Logging: new McpLoggingCapability()
            )
        )));
    }

    /// <summary>
    /// 도구 등록
    /// </summary>
    public void RegisterTool(McpTool tool)
    {
        _tools[tool.Name] = tool;
        _logger.LogDebug("Registered MCP tool: {Name}", tool.Name);
    }

    /// <summary>
    /// 리소스 등록
    /// </summary>
    public void RegisterResource(McpResource resource)
    {
        _resources[resource.Uri] = resource;
        _logger.LogDebug("Registered MCP resource: {Uri}", resource.Uri);
    }

    /// <summary>
    /// 프롬프트 등록
    /// </summary>
    public void RegisterPrompt(McpPrompt prompt)
    {
        _prompts[prompt.Name] = prompt;
        _logger.LogDebug("Registered MCP prompt: {Name}", prompt.Name);
    }

    /// <summary>
    /// 도구 목록 반환
    /// </summary>
    public Result<McpListToolsResult> ListTools()
    {
        return Result<McpListToolsResult>.Success(new McpListToolsResult(
            Tools: _tools.Values.ToList()
        ));
    }

    /// <summary>
    /// 도구 실행
    /// </summary>
    public async Task<Result<McpCallToolResult>> CallToolAsync(
        string name,
        Dictionary<string, JsonElement>? arguments,
        CancellationToken ct = default)
    {
        if (!_tools.TryGetValue(name, out var tool))
            return Error.NotFound($"Tool not found: {name}");

        _logger.LogInformation("Calling MCP tool: {Name}", name);

        try
        {
            // 실제 도구 실행 (플러그인 시스템과 연동)
            var result = await tool.Handler(arguments ?? new(), ct);

            return Result<McpCallToolResult>.Success(new McpCallToolResult(
                Content: new List<McpContent>
                {
                    new McpTextContent(Type: "text", Text: result)
                },
                IsError: false
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Tool execution failed: {Name}", name);
            return Result<McpCallToolResult>.Success(new McpCallToolResult(
                Content: new List<McpContent>
                {
                    new McpTextContent(Type: "text", Text: $"Error: {ex.Message}")
                },
                IsError: true
            ));
        }
    }

    /// <summary>
    /// 리소스 목록 반환
    /// </summary>
    public Result<McpListResourcesResult> ListResources()
    {
        return Result<McpListResourcesResult>.Success(new McpListResourcesResult(
            Resources: _resources.Values.ToList()
        ));
    }

    /// <summary>
    /// 리소스 읽기
    /// </summary>
    public async Task<Result<McpReadResourceResult>> ReadResourceAsync(
        string uri,
        CancellationToken ct = default)
    {
        if (!_resources.TryGetValue(uri, out var resource))
            return Error.NotFound($"Resource not found: {uri}");

        _logger.LogDebug("Reading MCP resource: {Uri}", uri);

        try
        {
            var content = await resource.Reader(ct);

            return Result<McpReadResourceResult>.Success(new McpReadResourceResult(
                Contents: new List<McpResourceContent>
                {
                    new McpResourceContent(
                        Uri: uri,
                        MimeType: resource.MimeType,
                        Text: content
                    )
                }
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Resource read failed: {Uri}", uri);
            return Error.External($"Failed to read resource: {ex.Message}");
        }
    }

    /// <summary>
    /// 프롬프트 목록 반환
    /// </summary>
    public Result<McpListPromptsResult> ListPrompts()
    {
        return Result<McpListPromptsResult>.Success(new McpListPromptsResult(
            Prompts: _prompts.Values.ToList()
        ));
    }

    /// <summary>
    /// 프롬프트 가져오기
    /// </summary>
    public async Task<Result<McpGetPromptResult>> GetPromptAsync(
        string name,
        Dictionary<string, string>? arguments,
        CancellationToken ct = default)
    {
        if (!_prompts.TryGetValue(name, out var prompt))
            return Error.NotFound($"Prompt not found: {name}");

        _logger.LogDebug("Getting MCP prompt: {Name}", name);

        try
        {
            var messages = await prompt.Generator(arguments ?? new(), ct);

            return Result<McpGetPromptResult>.Success(new McpGetPromptResult(
                Description: prompt.Description,
                Messages: messages
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Prompt generation failed: {Name}", name);
            return Error.External($"Failed to get prompt: {ex.Message}");
        }
    }

    /// <summary>
    /// JSON-RPC 요청 처리
    /// </summary>
    public async Task<string> HandleJsonRpcAsync(string request, CancellationToken ct = default)
    {
        try
        {
            var rpcRequest = JsonSerializer.Deserialize<JsonRpcRequest>(request, JsonOptions);
            if (rpcRequest == null)
                return CreateErrorResponse(null, -32700, "Parse error");

            var result = rpcRequest.Method switch
            {
                "initialize" => await HandleInitializeAsync(rpcRequest, ct),
                "tools/list" => HandleToolsList(rpcRequest),
                "tools/call" => await HandleToolsCallAsync(rpcRequest, ct),
                "resources/list" => HandleResourcesList(rpcRequest),
                "resources/read" => await HandleResourcesReadAsync(rpcRequest, ct),
                "prompts/list" => HandlePromptsList(rpcRequest),
                "prompts/get" => await HandlePromptsGetAsync(rpcRequest, ct),
                "ping" => CreateSuccessResponse(rpcRequest.Id, new { }),
                _ => CreateErrorResponse(rpcRequest.Id, -32601, $"Method not found: {rpcRequest.Method}")
            };

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "JSON-RPC handling failed");
            return CreateErrorResponse(null, -32603, ex.Message);
        }
    }

    #region JSON-RPC Handlers

    private async Task<string> HandleInitializeAsync(JsonRpcRequest request, CancellationToken ct)
    {
        var clientInfo = request.Params?.GetProperty("clientInfo").Deserialize<McpClientInfo>(JsonOptions);
        if (clientInfo == null)
            return CreateErrorResponse(request.Id, -32602, "Invalid params");

        var result = await InitializeAsync(clientInfo, ct);
        return result.IsSuccess
            ? CreateSuccessResponse(request.Id, result.Value)
            : CreateErrorResponse(request.Id, -32603, result.Error.Message);
    }

    private string HandleToolsList(JsonRpcRequest request)
    {
        var result = ListTools();
        return result.IsSuccess
            ? CreateSuccessResponse(request.Id, result.Value)
            : CreateErrorResponse(request.Id, -32603, result.Error.Message);
    }

    private async Task<string> HandleToolsCallAsync(JsonRpcRequest request, CancellationToken ct)
    {
        var name = request.Params?.GetProperty("name").GetString();
        if (string.IsNullOrEmpty(name))
            return CreateErrorResponse(request.Id, -32602, "Invalid params: name required");

        var arguments = request.Params?.TryGetProperty("arguments", out var args) == true
            ? args.Deserialize<Dictionary<string, JsonElement>>(JsonOptions)
            : null;

        var result = await CallToolAsync(name, arguments, ct);
        return result.IsSuccess
            ? CreateSuccessResponse(request.Id, result.Value)
            : CreateErrorResponse(request.Id, -32603, result.Error.Message);
    }

    private string HandleResourcesList(JsonRpcRequest request)
    {
        var result = ListResources();
        return result.IsSuccess
            ? CreateSuccessResponse(request.Id, result.Value)
            : CreateErrorResponse(request.Id, -32603, result.Error.Message);
    }

    private async Task<string> HandleResourcesReadAsync(JsonRpcRequest request, CancellationToken ct)
    {
        var uri = request.Params?.GetProperty("uri").GetString();
        if (string.IsNullOrEmpty(uri))
            return CreateErrorResponse(request.Id, -32602, "Invalid params: uri required");

        var result = await ReadResourceAsync(uri, ct);
        return result.IsSuccess
            ? CreateSuccessResponse(request.Id, result.Value)
            : CreateErrorResponse(request.Id, -32603, result.Error.Message);
    }

    private string HandlePromptsList(JsonRpcRequest request)
    {
        var result = ListPrompts();
        return result.IsSuccess
            ? CreateSuccessResponse(request.Id, result.Value)
            : CreateErrorResponse(request.Id, -32603, result.Error.Message);
    }

    private async Task<string> HandlePromptsGetAsync(JsonRpcRequest request, CancellationToken ct)
    {
        var name = request.Params?.GetProperty("name").GetString();
        if (string.IsNullOrEmpty(name))
            return CreateErrorResponse(request.Id, -32602, "Invalid params: name required");

        var arguments = request.Params?.TryGetProperty("arguments", out var args) == true
            ? args.Deserialize<Dictionary<string, string>>(JsonOptions)
            : null;

        var result = await GetPromptAsync(name, arguments, ct);
        return result.IsSuccess
            ? CreateSuccessResponse(request.Id, result.Value)
            : CreateErrorResponse(request.Id, -32603, result.Error.Message);
    }

    private static string CreateSuccessResponse(object? id, object result)
    {
        return JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id,
            result
        }, JsonOptions);
    }

    private static string CreateErrorResponse(object? id, int code, string message)
    {
        return JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id,
            error = new { code, message }
        }, JsonOptions);
    }

    #endregion

    public void Dispose()
    {
        _tools.Clear();
        _resources.Clear();
        _prompts.Clear();
    }
}

#region MCP Types

public record JsonRpcRequest(
    [property: JsonPropertyName("jsonrpc")] string JsonRpc,
    [property: JsonPropertyName("id")] object? Id,
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("params")] JsonElement? Params
);

public record McpClientInfo(string Name, string Version);
public record McpServerInfo(string Name, string Version, string ProtocolVersion);

public record McpCapabilities(
    McpToolsCapability? Tools,
    McpResourcesCapability? Resources,
    McpPromptsCapability? Prompts,
    McpLoggingCapability? Logging
);

public record McpToolsCapability(bool ListChanged);
public record McpResourcesCapability(bool Subscribe, bool ListChanged);
public record McpPromptsCapability(bool ListChanged);
public record McpLoggingCapability();

public record McpInitializeResult(
    string ProtocolVersion,
    McpServerInfo ServerInfo,
    McpCapabilities Capabilities
);

public record McpTool(
    string Name,
    string Description,
    McpInputSchema InputSchema,
    Func<Dictionary<string, JsonElement>, CancellationToken, Task<string>> Handler
);

public record McpInputSchema(
    string Type,
    Dictionary<string, McpPropertySchema> Properties,
    List<string>? Required
);

public record McpPropertySchema(
    string Type,
    string? Description,
    List<string>? Enum
);

public record McpListToolsResult(List<McpTool> Tools);

public record McpCallToolResult(
    List<McpContent> Content,
    bool IsError
);

public abstract record McpContent(string Type);
public record McpTextContent(string Type, string Text) : McpContent(Type);
public record McpImageContent(string Type, string Data, string MimeType) : McpContent(Type);

public record McpResource(
    string Uri,
    string Name,
    string? Description,
    string? MimeType,
    Func<CancellationToken, Task<string>> Reader
);

public record McpListResourcesResult(List<McpResource> Resources);

public record McpResourceContent(
    string Uri,
    string? MimeType,
    string? Text,
    string? Blob = null
);

public record McpReadResourceResult(List<McpResourceContent> Contents);

public record McpPrompt(
    string Name,
    string? Description,
    List<McpPromptArgument>? Arguments,
    Func<Dictionary<string, string>, CancellationToken, Task<List<McpPromptMessage>>> Generator
);

public record McpPromptArgument(
    string Name,
    string? Description,
    bool Required
);

public record McpPromptMessage(
    string Role,
    McpContent Content
);

public record McpListPromptsResult(List<McpPrompt> Prompts);

public record McpGetPromptResult(
    string? Description,
    List<McpPromptMessage> Messages
);

#endregion
