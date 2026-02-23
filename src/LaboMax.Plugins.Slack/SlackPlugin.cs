using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace LaboMax.Plugins.Slack;

/// <summary>
/// Slack integration plugin for LaboMax.
/// Provides messaging, channel management, and user operations.
/// </summary>
[Plugin("slack", "Slack Integration", "1.0.0")]
public sealed class SlackPlugin : PluginBase
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly HttpClient _httpClient;
    private readonly ILogger<SlackPlugin> _logger;
    private string? _botToken;
    private const string SlackApiBase = "https://slack.com/api";

    public SlackPlugin(
        IHttpClientFactory httpClientFactory,
        ILogger<SlackPlugin> logger)
    {
        _httpClient = httpClientFactory.CreateClient("Slack");
        _logger = logger;
    }

    public override async Task<Result<Unit>> InitializeAsync(
        IReadOnlyDictionary<string, string> config,
        CancellationToken ct = default)
    {
        if (!config.TryGetValue("bot_token", out var token) || string.IsNullOrEmpty(token))
        {
            return Error.Configuration("Slack bot_token is required");
        }

        _botToken = token;
        _httpClient.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _botToken);

        // Verify token
        var authResult = await AuthTestAsync(ct);
        if (authResult.IsFailure)
        {
            return authResult.Error;
        }

        _logger.LogInformation("Slack plugin initialized successfully");
        return Result.Success();
    }

    /// <summary>
    /// Send a message to a Slack channel.
    /// </summary>
    [PluginAction("send_message", "Send a message to a channel", RiskLevel.Low)]
    public async Task<Result<SlackMessageResponse>> SendMessageAsync(
        SendMessageInput input,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Channel))
            return Error.Validation("Channel is required");

        if (string.IsNullOrWhiteSpace(input.Text) && input.Blocks is null)
            return Error.Validation("Text or blocks are required");

        var payload = new Dictionary<string, object>
        {
            ["channel"] = input.Channel,
            ["text"] = input.Text ?? ""
        };

        if (input.Blocks is not null)
            payload["blocks"] = input.Blocks;

        if (input.ThreadTs is not null)
            payload["thread_ts"] = input.ThreadTs;

        if (input.Mrkdwn)
            payload["mrkdwn"] = true;

        var response = await PostSlackApiAsync<SlackMessageResponse>(
            "chat.postMessage", payload, ct);

        if (response.IsSuccess)
        {
            _logger.LogInformation("Message sent to {Channel}", input.Channel);
        }

        return response;
    }

    /// <summary>
    /// Update an existing message.
    /// </summary>
    [PluginAction("update_message", "Update an existing message", RiskLevel.Low)]
    public async Task<Result<SlackMessageResponse>> UpdateMessageAsync(
        UpdateMessageInput input,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Channel))
            return Error.Validation("Channel is required");

        if (string.IsNullOrWhiteSpace(input.Ts))
            return Error.Validation("Message timestamp (ts) is required");

        var payload = new Dictionary<string, object>
        {
            ["channel"] = input.Channel,
            ["ts"] = input.Ts,
            ["text"] = input.Text ?? ""
        };

        if (input.Blocks is not null)
            payload["blocks"] = input.Blocks;

        return await PostSlackApiAsync<SlackMessageResponse>("chat.update", payload, ct);
    }

    /// <summary>
    /// Delete a message.
    /// </summary>
    [PluginAction("delete_message", "Delete a message", RiskLevel.Medium)]
    public async Task<Result<SlackBasicResponse>> DeleteMessageAsync(
        DeleteMessageInput input,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Channel))
            return Error.Validation("Channel is required");

        if (string.IsNullOrWhiteSpace(input.Ts))
            return Error.Validation("Message timestamp (ts) is required");

        var payload = new Dictionary<string, object>
        {
            ["channel"] = input.Channel,
            ["ts"] = input.Ts
        };

        return await PostSlackApiAsync<SlackBasicResponse>("chat.delete", payload, ct);
    }

    /// <summary>
    /// List channels in the workspace.
    /// </summary>
    [PluginAction("list_channels", "List channels in the workspace", RiskLevel.Low)]
    public async Task<Result<ChannelListResponse>> ListChannelsAsync(
        ListChannelsInput input,
        CancellationToken ct = default)
    {
        var queryParams = new List<string>
        {
            $"limit={input.Limit}",
            $"exclude_archived={input.ExcludeArchived.ToString(CultureInfo.InvariantCulture).ToLower(CultureInfo.InvariantCulture)}"
        };

        if (!string.IsNullOrEmpty(input.Cursor))
            queryParams.Add($"cursor={input.Cursor}");

        if (input.Types is not null)
            queryParams.Add($"types={string.Join(",", input.Types)}");

        var url = $"conversations.list?{string.Join("&", queryParams)}";
        return await GetSlackApiAsync<ChannelListResponse>(url, ct);
    }

    /// <summary>
    /// Get channel information.
    /// </summary>
    [PluginAction("get_channel_info", "Get channel information", RiskLevel.Low)]
    public async Task<Result<ChannelInfoResponse>> GetChannelInfoAsync(
        GetChannelInput input,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Channel))
            return Error.Validation("Channel is required");

        var url = $"conversations.info?channel={input.Channel}";
        return await GetSlackApiAsync<ChannelInfoResponse>(url, ct);
    }

    /// <summary>
    /// Get conversation history.
    /// </summary>
    [PluginAction("get_history", "Get conversation history", RiskLevel.Low)]
    public async Task<Result<ConversationHistoryResponse>> GetHistoryAsync(
        GetHistoryInput input,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Channel))
            return Error.Validation("Channel is required");

        var queryParams = new List<string>
        {
            $"channel={input.Channel}",
            $"limit={input.Limit}"
        };

        if (!string.IsNullOrEmpty(input.Cursor))
            queryParams.Add($"cursor={input.Cursor}");

        if (!string.IsNullOrEmpty(input.Oldest))
            queryParams.Add($"oldest={input.Oldest}");

        if (!string.IsNullOrEmpty(input.Latest))
            queryParams.Add($"latest={input.Latest}");

        var url = $"conversations.history?{string.Join("&", queryParams)}";
        return await GetSlackApiAsync<ConversationHistoryResponse>(url, ct);
    }

    /// <summary>
    /// Add a reaction to a message.
    /// </summary>
    [PluginAction("add_reaction", "Add a reaction to a message", RiskLevel.Low)]
    public async Task<Result<SlackBasicResponse>> AddReactionAsync(
        ReactionInput input,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Channel))
            return Error.Validation("Channel is required");

        if (string.IsNullOrWhiteSpace(input.Timestamp))
            return Error.Validation("Timestamp is required");

        if (string.IsNullOrWhiteSpace(input.Name))
            return Error.Validation("Reaction name is required");

        var payload = new Dictionary<string, object>
        {
            ["channel"] = input.Channel,
            ["timestamp"] = input.Timestamp,
            ["name"] = input.Name
        };

        return await PostSlackApiAsync<SlackBasicResponse>("reactions.add", payload, ct);
    }

    /// <summary>
    /// Search messages.
    /// </summary>
    [PluginAction("search_messages", "Search messages in the workspace", RiskLevel.Low)]
    public async Task<Result<SearchResponse>> SearchMessagesAsync(
        SearchInput input,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Query))
            return Error.Validation("Query is required");

        var queryParams = new List<string>
        {
            $"query={Uri.EscapeDataString(input.Query)}",
            $"count={input.Count}"
        };

        if (!string.IsNullOrEmpty(input.Sort))
            queryParams.Add($"sort={input.Sort}");

        if (!string.IsNullOrEmpty(input.SortDir))
            queryParams.Add($"sort_dir={input.SortDir}");

        var url = $"search.messages?{string.Join("&", queryParams)}";
        return await GetSlackApiAsync<SearchResponse>(url, ct);
    }

    /// <summary>
    /// Get user information.
    /// </summary>
    [PluginAction("get_user_info", "Get user information", RiskLevel.Low)]
    public async Task<Result<UserInfoResponse>> GetUserInfoAsync(
        GetUserInput input,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.User))
            return Error.Validation("User ID is required");

        var url = $"users.info?user={input.User}";
        return await GetSlackApiAsync<UserInfoResponse>(url, ct);
    }

    /// <summary>
    /// List users in the workspace.
    /// </summary>
    [PluginAction("list_users", "List users in the workspace", RiskLevel.Low)]
    public async Task<Result<UserListResponse>> ListUsersAsync(
        ListUsersInput input,
        CancellationToken ct = default)
    {
        var queryParams = new List<string> { $"limit={input.Limit}" };

        if (!string.IsNullOrEmpty(input.Cursor))
            queryParams.Add($"cursor={input.Cursor}");

        var url = $"users.list?{string.Join("&", queryParams)}";
        return await GetSlackApiAsync<UserListResponse>(url, ct);
    }

    /// <summary>
    /// Upload a file.
    /// </summary>
    [PluginAction("upload_file", "Upload a file to a channel", RiskLevel.Medium)]
    public async Task<Result<FileUploadResponse>> UploadFileAsync(
        UploadFileInput input,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Channels))
            return Error.Validation("Channels are required");

        if (input.Content is null && string.IsNullOrWhiteSpace(input.FilePath))
            return Error.Validation("Content or file path is required");

        using var content = new MultipartFormDataContent();
        content.Add(new StringContent(input.Channels), "channels");

        if (!string.IsNullOrWhiteSpace(input.Title))
            content.Add(new StringContent(input.Title), "title");

        if (!string.IsNullOrWhiteSpace(input.Filename))
            content.Add(new StringContent(input.Filename), "filename");

        if (!string.IsNullOrWhiteSpace(input.InitialComment))
            content.Add(new StringContent(input.InitialComment), "initial_comment");

        if (input.Content is not null)
        {
            content.Add(new StringContent(input.Content), "content");
        }
        else if (!string.IsNullOrWhiteSpace(input.FilePath))
        {
            var fileContent = await File.ReadAllBytesAsync(input.FilePath, ct);
            content.Add(new ByteArrayContent(fileContent), "file",
                Path.GetFileName(input.FilePath));
        }

        try
        {
            var response = await _httpClient.PostAsync(
                $"{SlackApiBase}/files.upload", content, ct);

            var json = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<FileUploadResponse>(json, JsonOptions);

            if (result is null)
                return Error.Internal("Failed to parse Slack response");

            if (!result.Ok)
                return Error.External($"Slack API error: {result.Error}");

            return result;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Failed to upload file to Slack");
            return Error.External($"Failed to upload file: {ex.Message}");
        }
    }

    private async Task<Result<Unit>> AuthTestAsync(CancellationToken ct)
    {
        var response = await GetSlackApiAsync<AuthTestResponse>("auth.test", ct);
        if (response.IsFailure)
            return response.Error;

        _logger.LogInformation("Authenticated as {User} in {Team}",
            response.Value.User, response.Value.Team);

        return Result.Success();
    }

    private async Task<Result<T>> GetSlackApiAsync<T>(string endpoint, CancellationToken ct)
        where T : SlackResponse
    {
        try
        {
            var response = await _httpClient.GetAsync($"{SlackApiBase}/{endpoint}", ct);
            var json = await response.Content.ReadAsStringAsync(ct);

            var result = JsonSerializer.Deserialize<T>(json, JsonOptions);

            if (result is null)
                return Error.Internal("Failed to parse Slack response");

            if (!result.Ok)
                return Error.External($"Slack API error: {result.Error}");

            return result;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Slack API request failed: {Endpoint}", endpoint);
            return Error.External($"Slack API request failed: {ex.Message}");
        }
    }

    private async Task<Result<T>> PostSlackApiAsync<T>(
        string endpoint,
        object payload,
        CancellationToken ct) where T : SlackResponse
    {
        try
        {
            var response = await _httpClient.PostAsJsonAsync(
                $"{SlackApiBase}/{endpoint}", payload, ct);

            var json = await response.Content.ReadAsStringAsync(ct);

            var result = JsonSerializer.Deserialize<T>(json, JsonOptions);

            if (result is null)
                return Error.Internal("Failed to parse Slack response");

            if (!result.Ok)
                return Error.External($"Slack API error: {result.Error}");

            return result;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Slack API request failed: {Endpoint}", endpoint);
            return Error.External($"Slack API request failed: {ex.Message}");
        }
    }

    public override Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Slack plugin shutting down");
        return Task.FromResult(Result.Success());
    }
}

#region Input/Output Models

public sealed record SendMessageInput
{
    public required string Channel { get; init; }
    public string? Text { get; init; }
    public object[]? Blocks { get; init; }
    public string? ThreadTs { get; init; }
    public bool Mrkdwn { get; init; } = true;
}

public sealed record UpdateMessageInput
{
    public required string Channel { get; init; }
    public required string Ts { get; init; }
    public string? Text { get; init; }
    public object[]? Blocks { get; init; }
}

public sealed record DeleteMessageInput
{
    public required string Channel { get; init; }
    public required string Ts { get; init; }
}

public sealed record ListChannelsInput
{
    public int Limit { get; init; } = 100;
    public string? Cursor { get; init; }
    public bool ExcludeArchived { get; init; } = true;
    public string[]? Types { get; init; }
}

public sealed record GetChannelInput
{
    public required string Channel { get; init; }
}

public sealed record GetHistoryInput
{
    public required string Channel { get; init; }
    public int Limit { get; init; } = 100;
    public string? Cursor { get; init; }
    public string? Oldest { get; init; }
    public string? Latest { get; init; }
}

public sealed record ReactionInput
{
    public required string Channel { get; init; }
    public required string Timestamp { get; init; }
    public required string Name { get; init; }
}

public sealed record SearchInput
{
    public required string Query { get; init; }
    public int Count { get; init; } = 20;
    public string? Sort { get; init; }
    public string? SortDir { get; init; }
}

public sealed record GetUserInput
{
    public required string User { get; init; }
}

public sealed record ListUsersInput
{
    public int Limit { get; init; } = 100;
    public string? Cursor { get; init; }
}

public sealed record UploadFileInput
{
    public required string Channels { get; init; }
    public string? Content { get; init; }
    public string? FilePath { get; init; }
    public string? Title { get; init; }
    public string? Filename { get; init; }
    public string? InitialComment { get; init; }
}

#endregion

#region Slack Response Models

public abstract record SlackResponse
{
    public bool Ok { get; init; }
    public string? Error { get; init; }
}

public sealed record SlackBasicResponse : SlackResponse;

public sealed record AuthTestResponse : SlackResponse
{
    public string? Url { get; init; }
    public string? Team { get; init; }
    public string? User { get; init; }
    public string? TeamId { get; init; }
    public string? UserId { get; init; }
}

public sealed record SlackMessageResponse : SlackResponse
{
    public string? Channel { get; init; }
    public string? Ts { get; init; }
    public SlackMessage? Message { get; init; }
}

public sealed record SlackMessage
{
    public string? Type { get; init; }
    public string? Subtype { get; init; }
    public string? Text { get; init; }
    public string? Ts { get; init; }
    public string? User { get; init; }
    public string? BotId { get; init; }
}

public sealed record ChannelListResponse : SlackResponse
{
    public SlackChannel[]? Channels { get; init; }
    public ResponseMetadata? ResponseMetadata { get; init; }
}

public sealed record SlackChannel
{
    public string? Id { get; init; }
    public string? Name { get; init; }
    public bool IsChannel { get; init; }
    public bool IsGroup { get; init; }
    public bool IsIm { get; init; }
    public bool IsMpim { get; init; }
    public bool IsPrivate { get; init; }
    public bool IsArchived { get; init; }
    public bool IsMember { get; init; }
    public int NumMembers { get; init; }
}

public sealed record ChannelInfoResponse : SlackResponse
{
    public SlackChannel? Channel { get; init; }
}

public sealed record ConversationHistoryResponse : SlackResponse
{
    public SlackMessage[]? Messages { get; init; }
    public bool HasMore { get; init; }
    public ResponseMetadata? ResponseMetadata { get; init; }
}

public sealed record ResponseMetadata
{
    public string? NextCursor { get; init; }
}

public sealed record SearchResponse : SlackResponse
{
    public SearchMessages? Messages { get; init; }
}

public sealed record SearchMessages
{
    public int Total { get; init; }
    public SearchMatch[]? Matches { get; init; }
}

public sealed record SearchMatch
{
    public string? Type { get; init; }
    public string? Channel { get; init; }
    public string? User { get; init; }
    public string? Username { get; init; }
    public string? Ts { get; init; }
    public string? Text { get; init; }
    public string? Permalink { get; init; }
}

public sealed record UserInfoResponse : SlackResponse
{
    public SlackUser? User { get; init; }
}

public sealed record UserListResponse : SlackResponse
{
    public SlackUser[]? Members { get; init; }
    public ResponseMetadata? ResponseMetadata { get; init; }
}

public sealed record SlackUser
{
    public string? Id { get; init; }
    public string? TeamId { get; init; }
    public string? Name { get; init; }
    public string? RealName { get; init; }
    public bool Deleted { get; init; }
    public bool IsAdmin { get; init; }
    public bool IsOwner { get; init; }
    public bool IsBot { get; init; }
    public SlackProfile? Profile { get; init; }
}

public sealed record SlackProfile
{
    public string? DisplayName { get; init; }
    public string? Email { get; init; }
    public string? Image24 { get; init; }
    public string? Image48 { get; init; }
    public string? Image72 { get; init; }
}

public sealed record FileUploadResponse : SlackResponse
{
    public SlackFile? File { get; init; }
}

public sealed record SlackFile
{
    public string? Id { get; init; }
    public string? Name { get; init; }
    public string? Title { get; init; }
    public string? Mimetype { get; init; }
    public string? Filetype { get; init; }
    public int Size { get; init; }
    public string? UrlPrivate { get; init; }
    public string? Permalink { get; init; }
}

#endregion
