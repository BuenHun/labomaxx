using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LaboMax.Core.Data;

/// <summary>
/// Initializes and migrates the SQLite database.
/// </summary>
/// <remarks>
/// Architecture: Creates schema and applies migrations on startup.
/// Uses WAL mode for better concurrency.
/// Thread Safety: Thread-safe for initialization.
/// </remarks>
public sealed class DatabaseInitializer
{
    private readonly ILogger<DatabaseInitializer> _logger;
    private readonly DatabaseOptions _options;
    private static bool _initialized;
    private static readonly object _lock = new();

    public DatabaseInitializer(
        ILogger<DatabaseInitializer> logger,
        IOptions<DatabaseOptions> options)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>
    /// Initializes the database with required schema.
    /// </summary>
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_initialized)
        {
            return;
        }

        lock (_lock)
        {
            if (_initialized)
            {
                return;
            }

            InitializeSync();
            _initialized = true;
        }

        await Task.CompletedTask;
    }

    private void InitializeSync()
    {
        var dbPath = Path.GetDirectoryName(_options.ConnectionString.Replace("Data Source=", ""));
        if (!string.IsNullOrEmpty(dbPath) && !Directory.Exists(dbPath))
        {
            Directory.CreateDirectory(dbPath);
            _logger.LogInformation("Created database directory: {Path}", dbPath);
        }

        using var connection = new SqliteConnection(_options.ConnectionString);
        connection.Open();

        // Enable WAL mode
        ExecuteCommand(connection, "PRAGMA journal_mode=WAL;");
        ExecuteCommand(connection, "PRAGMA synchronous=NORMAL;");
        ExecuteCommand(connection, "PRAGMA cache_size=-64000;"); // 64MB cache
        ExecuteCommand(connection, "PRAGMA temp_store=MEMORY;");
        ExecuteCommand(connection, "PRAGMA mmap_size=268435456;"); // 256MB mmap

        // Create schema version table
        ExecuteCommand(connection, """
            CREATE TABLE IF NOT EXISTS schema_version (
                version INTEGER PRIMARY KEY,
                applied_at TEXT NOT NULL,
                description TEXT
            )
            """);

        var currentVersion = GetSchemaVersion(connection);
        _logger.LogInformation("Current schema version: {Version}", currentVersion);

        // Apply migrations
        ApplyMigrations(connection, currentVersion);

        _logger.LogInformation("Database initialized successfully");
    }

    private void ApplyMigrations(SqliteConnection connection, int currentVersion)
    {
        var migrations = GetMigrations();

        foreach (var (version, description, sql) in migrations.Where(m => m.Version > currentVersion))
        {
            _logger.LogInformation("Applying migration {Version}: {Description}", version, description);

            using var transaction = connection.BeginTransaction();
            try
            {
                ExecuteCommand(connection, sql, transaction);
                ExecuteCommand(connection, """
                    INSERT INTO schema_version (version, applied_at, description)
                    VALUES (@version, @applied_at, @description)
                    """,
                    transaction,
                    ("@version", version),
                    ("@applied_at", DateTimeOffset.UtcNow.ToString("O")),
                    ("@description", description));

                transaction.Commit();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Migration {Version} failed", version);
                transaction.Rollback();
                throw;
            }
        }
    }

    private static List<(int Version, string Description, string Sql)> GetMigrations()
    {
        return
        [
            (1, "Initial schema", """
                -- Jobs table
                CREATE TABLE jobs (
                    id TEXT PRIMARY KEY,
                    goal_description TEXT NOT NULL,
                    goal_context TEXT,
                    priority INTEGER NOT NULL DEFAULT 0,
                    status TEXT NOT NULL,
                    created_at TEXT NOT NULL,
                    started_at TEXT,
                    completed_at TEXT,
                    plan_json TEXT,
                    result_json TEXT,
                    error_json TEXT,
                    retry_count INTEGER NOT NULL DEFAULT 0,
                    max_retries INTEGER NOT NULL DEFAULT 3,
                    metadata_json TEXT
                );

                CREATE INDEX idx_jobs_status ON jobs(status);
                CREATE INDEX idx_jobs_created_at ON jobs(created_at);
                CREATE INDEX idx_jobs_priority_status ON jobs(priority DESC, status);

                -- Step results table
                CREATE TABLE step_results (
                    id TEXT PRIMARY KEY,
                    job_id TEXT NOT NULL REFERENCES jobs(id) ON DELETE CASCADE,
                    step_id TEXT NOT NULL,
                    step_name TEXT NOT NULL,
                    plugin_id TEXT NOT NULL,
                    action_name TEXT NOT NULL,
                    status TEXT NOT NULL,
                    started_at TEXT NOT NULL,
                    completed_at TEXT,
                    duration_ms INTEGER,
                    input_json TEXT,
                    output_json TEXT,
                    error_json TEXT,
                    attempt_number INTEGER NOT NULL DEFAULT 1
                );

                CREATE INDEX idx_step_results_job_id ON step_results(job_id);

                -- Audit log table
                CREATE TABLE audit_log (
                    id TEXT PRIMARY KEY,
                    event_type TEXT NOT NULL,
                    severity TEXT NOT NULL,
                    source TEXT NOT NULL,
                    description TEXT NOT NULL,
                    job_id TEXT,
                    step_id TEXT,
                    plugin_id TEXT,
                    action_name TEXT,
                    trace_id TEXT,
                    duration_ms INTEGER,
                    is_success INTEGER,
                    error_code TEXT,
                    error_message TEXT,
                    metadata_json TEXT,
                    created_at TEXT NOT NULL
                );

                CREATE INDEX idx_audit_log_job_id ON audit_log(job_id);
                CREATE INDEX idx_audit_log_created_at ON audit_log(created_at);
                CREATE INDEX idx_audit_log_event_type ON audit_log(event_type);
                CREATE INDEX idx_audit_log_severity ON audit_log(severity);

                -- Durable queue table
                CREATE TABLE durable_queue (
                    id TEXT PRIMARY KEY,
                    queue_name TEXT NOT NULL,
                    payload_json TEXT NOT NULL,
                    status TEXT NOT NULL DEFAULT 'pending',
                    priority INTEGER NOT NULL DEFAULT 0,
                    created_at TEXT NOT NULL,
                    scheduled_at TEXT NOT NULL,
                    started_at TEXT,
                    completed_at TEXT,
                    retry_count INTEGER NOT NULL DEFAULT 0,
                    max_retries INTEGER NOT NULL DEFAULT 3,
                    error_message TEXT,
                    locked_by TEXT,
                    locked_until TEXT
                );

                CREATE INDEX idx_durable_queue_status ON durable_queue(status, scheduled_at);
                CREATE INDEX idx_durable_queue_queue_name ON durable_queue(queue_name);
                CREATE INDEX idx_durable_queue_priority ON durable_queue(priority DESC, created_at);
                """),

            (2, "Add plugin state table", """
                CREATE TABLE plugin_state (
                    plugin_id TEXT PRIMARY KEY,
                    status TEXT NOT NULL,
                    version TEXT,
                    loaded_at TEXT,
                    last_health_check TEXT,
                    health_status TEXT,
                    error_message TEXT,
                    settings_json TEXT,
                    metadata_json TEXT
                );
                """),

            (3, "Add safety budget tracking", """
                CREATE TABLE safety_budget_usage (
                    id TEXT PRIMARY KEY,
                    risk_level TEXT NOT NULL,
                    amount INTEGER NOT NULL,
                    reason TEXT NOT NULL,
                    job_id TEXT,
                    step_id TEXT,
                    created_at TEXT NOT NULL
                );

                CREATE INDEX idx_safety_budget_created_at ON safety_budget_usage(created_at);
                CREATE INDEX idx_safety_budget_risk_level ON safety_budget_usage(risk_level);
                """),

            (4, "Add metrics aggregation", """
                CREATE TABLE metrics_hourly (
                    id TEXT PRIMARY KEY,
                    metric_name TEXT NOT NULL,
                    hour_bucket TEXT NOT NULL,
                    count INTEGER NOT NULL DEFAULT 0,
                    sum_value REAL NOT NULL DEFAULT 0,
                    min_value REAL,
                    max_value REAL,
                    labels_json TEXT,
                    updated_at TEXT NOT NULL
                );

                CREATE UNIQUE INDEX idx_metrics_hourly_bucket ON metrics_hourly(metric_name, hour_bucket, labels_json);
                """)
        ];
    }

    private static int GetSchemaVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT MAX(version) FROM schema_version";

        var result = command.ExecuteScalar();
        return result is DBNull or null ? 0 : Convert.ToInt32(result);
    }

    private static void ExecuteCommand(
        SqliteConnection connection,
        string sql,
        SqliteTransaction? transaction = null,
        params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;

        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }
}
