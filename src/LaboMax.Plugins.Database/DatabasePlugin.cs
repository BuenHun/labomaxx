using LaboMax.SDK;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using MySqlConnector;
using Npgsql;
using System.Data;
using System.Data.Common;
using System.Runtime.Versioning;
using System.Text.Json;

namespace LaboMax.Plugins.Database;

/// <summary>
/// Database 플러그인 - SQL Server, SQLite, PostgreSQL, MySQL 지원.
/// 다양한 DB에 쿼리 실행 및 데이터 관리 기능 제공.
/// </summary>
[SupportedOSPlatform("windows")]
[Plugin(
    Id = "labomax.database",
    Name = "Database Plugin",
    Description = "SQL Server, SQLite, PostgreSQL, MySQL 데이터베이스 쿼리 실행",
    Version = "1.0.0",
    Author = "LaboMax Team")]
public sealed class DatabasePlugin : PluginBase
{
    private readonly ILogger<DatabasePlugin> _logger;
    private readonly Dictionary<string, DbConnection> _connectionPool = new();
    private readonly object _poolLock = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public DatabasePlugin(ILogger<DatabasePlugin> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public override Task<Result<Unit>> InitializeAsync(IPluginContext context, CancellationToken ct)
    {
        _logger.LogInformation("Database plugin initialized - SQL Server, SQLite, PostgreSQL, MySQL supported");
        return Task.FromResult(Result<Unit>.Success(Unit.Value));
    }

    #region Connection Actions

    /// <summary>
    /// 데이터베이스 연결을 테스트합니다.
    /// </summary>
    [Action(
        Name = "TestConnection",
        Description = "데이터베이스 연결을 테스트합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<ConnectionTestResult>> TestConnectionAsync(
        [ActionParam(Description = "DB 타입 (sqlserver, sqlite, postgresql, mysql)", Required = true)] string dbType,
        [ActionParam(Description = "연결 문자열", Required = true)] string connectionString,
        CancellationToken ct = default)
    {
        try
        {
            _logger.LogInformation("Testing {DbType} connection", dbType);

            using var connection = CreateConnection(dbType, connectionString);
            if (connection == null)
                return Error.Validation($"Unsupported database type: {dbType}");

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            await connection.OpenAsync(ct);
            stopwatch.Stop();

            var serverVersion = connection.ServerVersion;
            await connection.CloseAsync();

            return Result<ConnectionTestResult>.Success(new ConnectionTestResult(
                Success: true,
                DatabaseType: dbType,
                ServerVersion: serverVersion,
                ConnectionTimeMs: stopwatch.ElapsedMilliseconds
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Connection test failed for {DbType}", dbType);
            return Error.External($"Connection failed: {ex.Message}");
        }
    }

    #endregion

    #region Query Actions

    /// <summary>
    /// SELECT 쿼리를 실행합니다.
    /// </summary>
    [Action(
        Name = "ExecuteQuery",
        Description = "SELECT 쿼리를 실행하고 결과를 반환합니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<QueryResult>> ExecuteQueryAsync(
        [ActionParam(Description = "DB 타입", Required = true)] string dbType,
        [ActionParam(Description = "연결 문자열", Required = true)] string connectionString,
        [ActionParam(Description = "SQL 쿼리", Required = true)] string query,
        [ActionParam(Description = "파라미터 (JSON 형식: {\"@name\":\"value\"})")] string? parameters = null,
        [ActionParam(Description = "최대 행 수")] int maxRows = 1000,
        CancellationToken ct = default)
    {
        try
        {
            // SELECT 쿼리인지 검증
            var trimmedQuery = query.Trim().ToUpperInvariant();
            if (!trimmedQuery.StartsWith("SELECT") && !trimmedQuery.StartsWith("WITH"))
            {
                return Error.Validation("ExecuteQuery only supports SELECT queries. Use ExecuteNonQuery for modifications.");
            }

            _logger.LogInformation("Executing query on {DbType}", dbType);

            using var connection = CreateConnection(dbType, connectionString);
            if (connection == null)
                return Error.Validation($"Unsupported database type: {dbType}");

            await connection.OpenAsync(ct);

            using var command = connection.CreateCommand();
            command.CommandText = query;
            command.CommandTimeout = 300;

            // 파라미터 추가
            if (!string.IsNullOrEmpty(parameters))
            {
                var paramDict = JsonSerializer.Deserialize<Dictionary<string, object>>(parameters);
                if (paramDict != null)
                {
                    foreach (var (key, value) in paramDict)
                    {
                        var param = command.CreateParameter();
                        param.ParameterName = key;
                        param.Value = value ?? DBNull.Value;
                        command.Parameters.Add(param);
                    }
                }
            }

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            using var reader = await command.ExecuteReaderAsync(ct);

            var columns = new List<string>();
            for (int i = 0; i < reader.FieldCount; i++)
            {
                columns.Add(reader.GetName(i));
            }

            var rows = new List<Dictionary<string, object?>>();
            while (await reader.ReadAsync(ct) && rows.Count < maxRows)
            {
                var row = new Dictionary<string, object?>();
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    var value = reader.GetValue(i);
                    row[columns[i]] = value == DBNull.Value ? null : value;
                }
                rows.Add(row);
            }

            stopwatch.Stop();

            _logger.LogInformation("Query returned {RowCount} rows in {Ms}ms", rows.Count, stopwatch.ElapsedMilliseconds);

            return Result<QueryResult>.Success(new QueryResult(
                Columns: columns,
                Rows: rows,
                RowCount: rows.Count,
                ExecutionTimeMs: stopwatch.ElapsedMilliseconds
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Query execution failed");
            return Error.External($"Query failed: {ex.Message}");
        }
    }

    /// <summary>
    /// INSERT, UPDATE, DELETE 쿼리를 실행합니다.
    /// </summary>
    [Action(
        Name = "ExecuteNonQuery",
        Description = "INSERT, UPDATE, DELETE 등 데이터 수정 쿼리를 실행합니다",
        Risk = RiskLevel.High)]
    public async Task<Result<NonQueryResult>> ExecuteNonQueryAsync(
        [ActionParam(Description = "DB 타입", Required = true)] string dbType,
        [ActionParam(Description = "연결 문자열", Required = true)] string connectionString,
        [ActionParam(Description = "SQL 쿼리", Required = true)] string query,
        [ActionParam(Description = "파라미터 (JSON 형식)")] string? parameters = null,
        CancellationToken ct = default)
    {
        try
        {
            // 위험한 쿼리 검증
            var validation = ValidateModificationQuery(query);
            if (validation.IsFailure)
                return Result<NonQueryResult>.Failure(validation.Error);

            _logger.LogInformation("Executing non-query on {DbType}: {Query}", dbType, TruncateForLog(query));

            using var connection = CreateConnection(dbType, connectionString);
            if (connection == null)
                return Error.Validation($"Unsupported database type: {dbType}");

            await connection.OpenAsync(ct);

            using var command = connection.CreateCommand();
            command.CommandText = query;
            command.CommandTimeout = 300;

            if (!string.IsNullOrEmpty(parameters))
            {
                var paramDict = JsonSerializer.Deserialize<Dictionary<string, object>>(parameters);
                if (paramDict != null)
                {
                    foreach (var (key, value) in paramDict)
                    {
                        var param = command.CreateParameter();
                        param.ParameterName = key;
                        param.Value = value ?? DBNull.Value;
                        command.Parameters.Add(param);
                    }
                }
            }

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var affected = await command.ExecuteNonQueryAsync(ct);
            stopwatch.Stop();

            _logger.LogInformation("Non-query affected {Rows} rows in {Ms}ms", affected, stopwatch.ElapsedMilliseconds);

            return Result<NonQueryResult>.Success(new NonQueryResult(
                AffectedRows: affected,
                ExecutionTimeMs: stopwatch.ElapsedMilliseconds
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Non-query execution failed");
            return Error.External($"Non-query failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 스칼라 값을 반환하는 쿼리를 실행합니다.
    /// </summary>
    [Action(
        Name = "ExecuteScalar",
        Description = "단일 값을 반환하는 쿼리를 실행합니다 (예: COUNT, MAX)",
        Risk = RiskLevel.Low)]
    public async Task<Result<object?>> ExecuteScalarAsync(
        [ActionParam(Description = "DB 타입", Required = true)] string dbType,
        [ActionParam(Description = "연결 문자열", Required = true)] string connectionString,
        [ActionParam(Description = "SQL 쿼리", Required = true)] string query,
        [ActionParam(Description = "파라미터 (JSON 형식)")] string? parameters = null,
        CancellationToken ct = default)
    {
        try
        {
            using var connection = CreateConnection(dbType, connectionString);
            if (connection == null)
                return Error.Validation($"Unsupported database type: {dbType}");

            await connection.OpenAsync(ct);

            using var command = connection.CreateCommand();
            command.CommandText = query;

            if (!string.IsNullOrEmpty(parameters))
            {
                var paramDict = JsonSerializer.Deserialize<Dictionary<string, object>>(parameters);
                if (paramDict != null)
                {
                    foreach (var (key, value) in paramDict)
                    {
                        var param = command.CreateParameter();
                        param.ParameterName = key;
                        param.Value = value ?? DBNull.Value;
                        command.Parameters.Add(param);
                    }
                }
            }

            var result = await command.ExecuteScalarAsync(ct);
            return Result<object?>.Success(result == DBNull.Value ? null : result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Scalar execution failed");
            return Error.External($"Scalar query failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 트랜잭션 내에서 여러 쿼리를 실행합니다.
    /// </summary>
    [Action(
        Name = "ExecuteTransaction",
        Description = "트랜잭션 내에서 여러 쿼리를 실행합니다. 하나라도 실패하면 모두 롤백",
        Risk = RiskLevel.High)]
    public async Task<Result<TransactionResult>> ExecuteTransactionAsync(
        [ActionParam(Description = "DB 타입", Required = true)] string dbType,
        [ActionParam(Description = "연결 문자열", Required = true)] string connectionString,
        [ActionParam(Description = "쿼리 목록 (JSON 배열)", Required = true)] string queries,
        CancellationToken ct = default)
    {
        try
        {
            var queryList = JsonSerializer.Deserialize<string[]>(queries);
            if (queryList == null || queryList.Length == 0)
                return Error.Validation("Queries array is empty");

            _logger.LogInformation("Executing transaction with {Count} queries on {DbType}", queryList.Length, dbType);

            using var connection = CreateConnection(dbType, connectionString);
            if (connection == null)
                return Error.Validation($"Unsupported database type: {dbType}");

            await connection.OpenAsync(ct);
            using var transaction = await connection.BeginTransactionAsync(ct);

            var results = new List<int>();
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                foreach (var query in queryList)
                {
                    using var command = connection.CreateCommand();
                    command.CommandText = query;
                    command.Transaction = transaction as DbTransaction;

                    var affected = await command.ExecuteNonQueryAsync(ct);
                    results.Add(affected);
                }

                await transaction.CommitAsync(ct);
                stopwatch.Stop();

                _logger.LogInformation("Transaction committed successfully");

                return Result<TransactionResult>.Success(new TransactionResult(
                    Success: true,
                    QueriesExecuted: queryList.Length,
                    AffectedRowsPerQuery: results,
                    TotalAffectedRows: results.Sum(),
                    ExecutionTimeMs: stopwatch.ElapsedMilliseconds
                ));
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(ct);
                _logger.LogWarning(ex, "Transaction rolled back");
                return Error.External($"Transaction failed and rolled back: {ex.Message}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Transaction execution failed");
            return Error.External($"Transaction failed: {ex.Message}");
        }
    }

    #endregion

    #region Schema Actions

    /// <summary>
    /// 테이블 목록을 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetTables",
        Description = "데이터베이스의 테이블 목록을 가져옵니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<TableInfo[]>> GetTablesAsync(
        [ActionParam(Description = "DB 타입", Required = true)] string dbType,
        [ActionParam(Description = "연결 문자열", Required = true)] string connectionString,
        [ActionParam(Description = "스키마 이름 (선택)")] string? schema = null,
        CancellationToken ct = default)
    {
        try
        {
            using var connection = CreateConnection(dbType, connectionString);
            if (connection == null)
                return Error.Validation($"Unsupported database type: {dbType}");

            await connection.OpenAsync(ct);

            var query = dbType.ToLowerInvariant() switch
            {
                "sqlserver" => @"SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE
                                FROM INFORMATION_SCHEMA.TABLES
                                WHERE TABLE_TYPE = 'BASE TABLE'" +
                               (schema != null ? " AND TABLE_SCHEMA = @schema" : ""),
                "postgresql" => @"SELECT table_schema, table_name, table_type
                                 FROM information_schema.tables
                                 WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema')" +
                               (schema != null ? " AND table_schema = @schema" : ""),
                "mysql" => @"SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE
                            FROM INFORMATION_SCHEMA.TABLES
                            WHERE TABLE_TYPE = 'BASE TABLE'" +
                           (schema != null ? " AND TABLE_SCHEMA = @schema" : ""),
                "sqlite" => "SELECT 'main' as TABLE_SCHEMA, name as TABLE_NAME, 'BASE TABLE' as TABLE_TYPE FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'",
                _ => throw new NotSupportedException($"Unknown db type: {dbType}")
            };

            using var command = connection.CreateCommand();
            command.CommandText = query;

            if (schema != null && !dbType.Equals("sqlite", StringComparison.OrdinalIgnoreCase))
            {
                var param = command.CreateParameter();
                param.ParameterName = "@schema";
                param.Value = schema;
                command.Parameters.Add(param);
            }

            var tables = new List<TableInfo>();
            using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                tables.Add(new TableInfo(
                    Schema: reader.GetString(0),
                    Name: reader.GetString(1),
                    Type: reader.GetString(2)
                ));
            }

            return Result<TableInfo[]>.Success(tables.ToArray());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get tables");
            return Error.External($"Failed to get tables: {ex.Message}");
        }
    }

    /// <summary>
    /// 테이블의 컬럼 정보를 가져옵니다.
    /// </summary>
    [Action(
        Name = "GetColumns",
        Description = "테이블의 컬럼 정보를 가져옵니다",
        Risk = RiskLevel.Low)]
    public async Task<Result<ColumnInfo[]>> GetColumnsAsync(
        [ActionParam(Description = "DB 타입", Required = true)] string dbType,
        [ActionParam(Description = "연결 문자열", Required = true)] string connectionString,
        [ActionParam(Description = "테이블 이름", Required = true)] string tableName,
        [ActionParam(Description = "스키마 이름")] string? schema = null,
        CancellationToken ct = default)
    {
        try
        {
            using var connection = CreateConnection(dbType, connectionString);
            if (connection == null)
                return Error.Validation($"Unsupported database type: {dbType}");

            await connection.OpenAsync(ct);

            var query = dbType.ToLowerInvariant() switch
            {
                "sqlserver" or "postgresql" or "mysql" => @"
                    SELECT COLUMN_NAME, DATA_TYPE, IS_NULLABLE, COLUMN_DEFAULT, CHARACTER_MAXIMUM_LENGTH
                    FROM INFORMATION_SCHEMA.COLUMNS
                    WHERE TABLE_NAME = @table" + (schema != null ? " AND TABLE_SCHEMA = @schema" : ""),
                "sqlite" => $"PRAGMA table_info({tableName})",
                _ => throw new NotSupportedException($"Unknown db type: {dbType}")
            };

            using var command = connection.CreateCommand();
            command.CommandText = query;

            if (!dbType.Equals("sqlite", StringComparison.OrdinalIgnoreCase))
            {
                var tableParam = command.CreateParameter();
                tableParam.ParameterName = "@table";
                tableParam.Value = tableName;
                command.Parameters.Add(tableParam);

                if (schema != null)
                {
                    var schemaParam = command.CreateParameter();
                    schemaParam.ParameterName = "@schema";
                    schemaParam.Value = schema;
                    command.Parameters.Add(schemaParam);
                }
            }

            var columns = new List<ColumnInfo>();
            using var reader = await command.ExecuteReaderAsync(ct);

            if (dbType.Equals("sqlite", StringComparison.OrdinalIgnoreCase))
            {
                while (await reader.ReadAsync(ct))
                {
                    columns.Add(new ColumnInfo(
                        Name: reader.GetString(1),
                        DataType: reader.GetString(2),
                        IsNullable: reader.GetInt32(3) == 0,
                        DefaultValue: reader.IsDBNull(4) ? null : reader.GetValue(4)?.ToString(),
                        MaxLength: null
                    ));
                }
            }
            else
            {
                while (await reader.ReadAsync(ct))
                {
                    columns.Add(new ColumnInfo(
                        Name: reader.GetString(0),
                        DataType: reader.GetString(1),
                        IsNullable: reader.GetString(2) == "YES",
                        DefaultValue: reader.IsDBNull(3) ? null : reader.GetValue(3)?.ToString(),
                        MaxLength: reader.IsDBNull(4) ? null : Convert.ToInt64(reader.GetValue(4))
                    ));
                }
            }

            return Result<ColumnInfo[]>.Success(columns.ToArray());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get columns");
            return Error.External($"Failed to get columns: {ex.Message}");
        }
    }

    #endregion

    #region Backup/Export Actions

    /// <summary>
    /// 쿼리 결과를 CSV로 내보냅니다.
    /// </summary>
    [Action(
        Name = "ExportToCsv",
        Description = "쿼리 결과를 CSV 파일로 내보냅니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<string>> ExportToCsvAsync(
        [ActionParam(Description = "DB 타입", Required = true)] string dbType,
        [ActionParam(Description = "연결 문자열", Required = true)] string connectionString,
        [ActionParam(Description = "SQL 쿼리", Required = true)] string query,
        [ActionParam(Description = "출력 파일 경로", Required = true)] string outputPath,
        [ActionParam(Description = "구분자")] string delimiter = ",",
        [ActionParam(Description = "헤더 포함")] bool includeHeader = true,
        CancellationToken ct = default)
    {
        try
        {
            var result = await ExecuteQueryAsync(dbType, connectionString, query, maxRows: int.MaxValue, ct: ct);
            if (result.IsFailure)
                return Result<string>.Failure(result.Error);

            var queryResult = result.Value;

            using var writer = new StreamWriter(outputPath, false, System.Text.Encoding.UTF8);

            if (includeHeader && queryResult.Columns.Count > 0)
            {
                await writer.WriteLineAsync(string.Join(delimiter, queryResult.Columns.Select(EscapeCsvValue)));
            }

            foreach (var row in queryResult.Rows)
            {
                var values = queryResult.Columns.Select(col =>
                    EscapeCsvValue(row.TryGetValue(col, out var val) ? val?.ToString() ?? "" : ""));
                await writer.WriteLineAsync(string.Join(delimiter, values));
            }

            _logger.LogInformation("Exported {Rows} rows to {Path}", queryResult.RowCount, outputPath);

            return Result<string>.Success(outputPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to export to CSV");
            return Error.External($"Export failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 쿼리 결과를 JSON으로 내보냅니다.
    /// </summary>
    [Action(
        Name = "ExportToJson",
        Description = "쿼리 결과를 JSON 파일로 내보냅니다",
        Risk = RiskLevel.Medium)]
    public async Task<Result<string>> ExportToJsonAsync(
        [ActionParam(Description = "DB 타입", Required = true)] string dbType,
        [ActionParam(Description = "연결 문자열", Required = true)] string connectionString,
        [ActionParam(Description = "SQL 쿼리", Required = true)] string query,
        [ActionParam(Description = "출력 파일 경로", Required = true)] string outputPath,
        CancellationToken ct = default)
    {
        try
        {
            var result = await ExecuteQueryAsync(dbType, connectionString, query, maxRows: int.MaxValue, ct: ct);
            if (result.IsFailure)
                return Result<string>.Failure(result.Error);

            var json = JsonSerializer.Serialize(result.Value.Rows, JsonOptions);

            await File.WriteAllTextAsync(outputPath, json, ct);

            _logger.LogInformation("Exported {Rows} rows to JSON at {Path}", result.Value.RowCount, outputPath);

            return Result<string>.Success(outputPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to export to JSON");
            return Error.External($"Export failed: {ex.Message}");
        }
    }

    #endregion

    #region Helper Methods

    private static DbConnection? CreateConnection(string dbType, string connectionString)
    {
        return dbType.ToLowerInvariant() switch
        {
            "sqlserver" or "mssql" => new SqlConnection(connectionString),
            "sqlite" => new SqliteConnection(connectionString),
            "postgresql" or "postgres" => new NpgsqlConnection(connectionString),
            "mysql" or "mariadb" => new MySqlConnection(connectionString),
            _ => null
        };
    }

    private Result<Unit> ValidateModificationQuery(string query)
    {
        var trimmed = query.Trim().ToUpperInvariant();

        // DROP DATABASE, TRUNCATE 등 위험한 명령 차단
        string[] dangerous = ["DROP DATABASE", "DROP SCHEMA", "TRUNCATE"];
        foreach (var cmd in dangerous)
        {
            if (trimmed.Contains(cmd, StringComparison.Ordinal))
            {
                _logger.LogWarning("Blocked dangerous query: {Query}", TruncateForLog(query));
                return Error.Validation($"Query contains dangerous command: {cmd}");
            }
        }

        return Result.Success();
    }

    private static string EscapeCsvValue(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }
        return value;
    }

    private static string TruncateForLog(string text, int maxLength = 100)
    {
        return text.Length <= maxLength ? text : text[..maxLength] + "...";
    }

    #endregion

    public override async Task<Result<Unit>> ShutdownAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("Database plugin shutting down");

        lock (_poolLock)
        {
            foreach (var conn in _connectionPool.Values)
            {
                try { conn.Dispose(); } catch { }
            }
            _connectionPool.Clear();
        }

        return await Task.FromResult(Result.Success());
    }
}

#region DTOs

public record ConnectionTestResult(
    bool Success,
    string DatabaseType,
    string ServerVersion,
    long ConnectionTimeMs
);

public record QueryResult(
    List<string> Columns,
    List<Dictionary<string, object?>> Rows,
    int RowCount,
    long ExecutionTimeMs
);

public record NonQueryResult(int AffectedRows, long ExecutionTimeMs);

public record TransactionResult(
    bool Success,
    int QueriesExecuted,
    List<int> AffectedRowsPerQuery,
    int TotalAffectedRows,
    long ExecutionTimeMs
);

public record TableInfo(string Schema, string Name, string Type);

public record ColumnInfo(
    string Name,
    string DataType,
    bool IsNullable,
    string? DefaultValue,
    long? MaxLength
);

#endregion
