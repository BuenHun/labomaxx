using LaboMax.Shared;
using LaboMax.Shared.Interfaces;
using LaboMax.Shared.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace LaboMax.Core.Data;

/// <summary>
/// SQLite-backed audit log for compliance and debugging.
/// </summary>
/// <remarks>
/// Architecture: Append-only audit log with efficient querying.
/// Thread Safety: Thread-safe via database locking.
/// </remarks>
public sealed class SqliteAuditLog : IAuditLog
{
    private readonly ILogger<SqliteAuditLog> _logger;
    private readonly DatabaseOptions _options;

    public SqliteAuditLog(
        ILogger<SqliteAuditLog> logger,
        IOptions<DatabaseOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    }

    /// <inheritdoc />
    public async Task<Result<Unit>> LogAsync(AuditEvent auditEvent, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);

        try
        {
            await using var connection = new SqliteConnection(_options.ConnectionString);
            await connection.OpenAsync(ct).ConfigureAwait(false);

            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO audit_log (
                    id, event_type, severity, source, description,
                    job_id, step_id, plugin_id, action_name, trace_id,
                    duration_ms, is_success, error_code, error_message,
                    metadata_json, created_at
                ) VALUES (
                    @id, @event_type, @severity, @source, @description,
                    @job_id, @step_id, @plugin_id, @action_name, @trace_id,
                    @duration_ms, @is_success, @error_code, @error_message,
                    @metadata_json, @created_at
                )
                """;

            command.Parameters.AddWithValue("@id", auditEvent.Id.ToString());
            command.Parameters.AddWithValue("@event_type", auditEvent.EventType.ToString());
            command.Parameters.AddWithValue("@severity", auditEvent.Severity.ToString());
            command.Parameters.AddWithValue("@source", auditEvent.Source);
            command.Parameters.AddWithValue("@description", auditEvent.Description);
            command.Parameters.AddWithValue("@job_id", (object?)auditEvent.JobId?.ToString() ?? DBNull.Value);
            command.Parameters.AddWithValue("@step_id", (object?)auditEvent.StepId?.ToString() ?? DBNull.Value);
            command.Parameters.AddWithValue("@plugin_id", (object?)auditEvent.PluginId ?? DBNull.Value);
            command.Parameters.AddWithValue("@action_name", (object?)auditEvent.ActionName ?? DBNull.Value);
            command.Parameters.AddWithValue("@trace_id", (object?)auditEvent.TraceId ?? DBNull.Value);
            command.Parameters.AddWithValue("@duration_ms", (object?)auditEvent.DurationMs ?? DBNull.Value);
            command.Parameters.AddWithValue("@is_success", (object?)auditEvent.IsSuccess ?? DBNull.Value);
            command.Parameters.AddWithValue("@error_code", (object?)auditEvent.ErrorCode ?? DBNull.Value);
            command.Parameters.AddWithValue("@error_message", (object?)auditEvent.ErrorMessage ?? DBNull.Value);
            command.Parameters.AddWithValue("@metadata_json",
                auditEvent.Metadata is not null
                    ? JsonSerializer.Serialize(auditEvent.Metadata)
                    : DBNull.Value);
            command.Parameters.AddWithValue("@created_at", auditEvent.Timestamp.ToString("O"));

            await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return Result.Success();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to write audit log");
            return Error.Internal($"Failed to write audit log: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<AuditEvent>>> QueryAsync(
        AuditQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        try
        {
            await using var connection = new SqliteConnection(_options.ConnectionString);
            await connection.OpenAsync(ct).ConfigureAwait(false);

            var (sql, parameters) = BuildQuery(query);

            await using var command = connection.CreateCommand();
            command.CommandText = sql;

            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            var results = new List<AuditEvent>();
            await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);

            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                results.Add(ReadAuditEvent(reader));
            }

            return results;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to query audit log");
            return Error.Internal($"Failed to query audit log: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public async Task<Result<AuditStats>> GetStatsAsync(
        DateTimeOffset? since = null,
        CancellationToken ct = default)
    {
        try
        {
            await using var connection = new SqliteConnection(_options.ConnectionString);
            await connection.OpenAsync(ct).ConfigureAwait(false);

            var sinceDate = (since ?? DateTimeOffset.UtcNow.AddDays(-7)).ToString("O");

            // Get counts by event type
            var eventTypeCounts = new Dictionary<AuditEventType, int>();
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT event_type, COUNT(*) as count
                    FROM audit_log
                    WHERE created_at >= @since
                    GROUP BY event_type
                    """;
                command.Parameters.AddWithValue("@since", sinceDate);

                await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    var eventType = Enum.Parse<AuditEventType>(reader.GetString(0));
                    eventTypeCounts[eventType] = reader.GetInt32(1);
                }
            }

            // Get counts by severity
            var severityCounts = new Dictionary<AuditSeverity, int>();
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT severity, COUNT(*) as count
                    FROM audit_log
                    WHERE created_at >= @since
                    GROUP BY severity
                    """;
                command.Parameters.AddWithValue("@since", sinceDate);

                await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    var severity = Enum.Parse<AuditSeverity>(reader.GetString(0));
                    severityCounts[severity] = reader.GetInt32(1);
                }
            }

            // Get total count
            int totalCount;
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT COUNT(*) FROM audit_log WHERE created_at >= @since
                    """;
                command.Parameters.AddWithValue("@since", sinceDate);
                totalCount = Convert.ToInt32(await command.ExecuteScalarAsync(ct).ConfigureAwait(false));
            }

            return new AuditStats
            {
                Since = since ?? DateTimeOffset.UtcNow.AddDays(-7),
                TotalCount = totalCount,
                EventTypeCounts = eventTypeCounts,
                SeverityCounts = severityCounts
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get audit stats");
            return Error.Internal($"Failed to get audit stats: {ex.Message}");
        }
    }

    private static (string Sql, List<(string Name, object Value)> Parameters) BuildQuery(AuditQuery query)
    {
        var conditions = new List<string>();
        var parameters = new List<(string Name, object Value)>();

        if (query.Since.HasValue)
        {
            conditions.Add("created_at >= @since");
            parameters.Add(("@since", query.Since.Value.ToString("O")));
        }

        if (query.Until.HasValue)
        {
            conditions.Add("created_at <= @until");
            parameters.Add(("@until", query.Until.Value.ToString("O")));
        }

        if (query.JobId.HasValue)
        {
            conditions.Add("job_id = @job_id");
            parameters.Add(("@job_id", query.JobId.Value.ToString()));
        }

        if (query.EventTypes?.Count > 0)
        {
            var typeParams = query.EventTypes
                .Select((t, i) => $"@event_type_{i}")
                .ToList();
            conditions.Add($"event_type IN ({string.Join(", ", typeParams)})");

            for (var i = 0; i < query.EventTypes.Count; i++)
            {
                parameters.Add(($"@event_type_{i}", query.EventTypes[i].ToString()));
            }
        }

        if (query.MinSeverity.HasValue)
        {
            conditions.Add("severity IN (@sev_info, @sev_warning, @sev_error, @sev_critical)");
            var sevLevel = (int)query.MinSeverity.Value;

            if (sevLevel <= (int)AuditSeverity.Info)
                parameters.Add(("@sev_info", AuditSeverity.Info.ToString()));
            else
                parameters.Add(("@sev_info", "___NONE___"));

            if (sevLevel <= (int)AuditSeverity.Warning)
                parameters.Add(("@sev_warning", AuditSeverity.Warning.ToString()));
            else
                parameters.Add(("@sev_warning", "___NONE___"));

            if (sevLevel <= (int)AuditSeverity.Error)
                parameters.Add(("@sev_error", AuditSeverity.Error.ToString()));
            else
                parameters.Add(("@sev_error", "___NONE___"));

            parameters.Add(("@sev_critical", AuditSeverity.Critical.ToString()));
        }

        if (!string.IsNullOrWhiteSpace(query.PluginId))
        {
            conditions.Add("plugin_id = @plugin_id");
            parameters.Add(("@plugin_id", query.PluginId));
        }

        if (!string.IsNullOrWhiteSpace(query.TraceId))
        {
            conditions.Add("trace_id = @trace_id");
            parameters.Add(("@trace_id", query.TraceId));
        }

        var whereClause = conditions.Count > 0
            ? "WHERE " + string.Join(" AND ", conditions)
            : "";

        var sql = $"""
            SELECT id, event_type, severity, source, description,
                   job_id, step_id, plugin_id, action_name, trace_id,
                   duration_ms, is_success, error_code, error_message,
                   metadata_json, created_at
            FROM audit_log
            {whereClause}
            ORDER BY created_at DESC
            LIMIT @limit OFFSET @offset
            """;

        parameters.Add(("@limit", query.Limit));
        parameters.Add(("@offset", query.Offset));

        return (sql, parameters);
    }

    private static AuditEvent ReadAuditEvent(SqliteDataReader reader)
    {
        var metadataJson = reader.IsDBNull(14) ? null : reader.GetString(14);

        return new AuditEvent
        {
            Id = Guid.Parse(reader.GetString(0)),
            EventType = Enum.Parse<AuditEventType>(reader.GetString(1)),
            Severity = Enum.Parse<AuditSeverity>(reader.GetString(2)),
            Source = reader.GetString(3),
            Description = reader.GetString(4),
            JobId = reader.IsDBNull(5) ? null : new JobId(Guid.Parse(reader.GetString(5))),
            StepId = reader.IsDBNull(6) ? null : new StepId(Guid.Parse(reader.GetString(6))),
            PluginId = reader.IsDBNull(7) ? null : reader.GetString(7),
            ActionName = reader.IsDBNull(8) ? null : reader.GetString(8),
            TraceId = reader.IsDBNull(9) ? null : reader.GetString(9),
            DurationMs = reader.IsDBNull(10) ? null : reader.GetInt64(10),
            IsSuccess = reader.IsDBNull(11) ? true : reader.GetBoolean(11),
            ErrorCode = reader.IsDBNull(12) ? null : reader.GetString(12),
            ErrorMessage = reader.IsDBNull(13) ? null : reader.GetString(13),
            Metadata = string.IsNullOrEmpty(metadataJson)
                ? null
                : JsonSerializer.Deserialize<Dictionary<string, object>>(metadataJson),
            Timestamp = DateTimeOffset.Parse(reader.GetString(15))
        };
    }
}
