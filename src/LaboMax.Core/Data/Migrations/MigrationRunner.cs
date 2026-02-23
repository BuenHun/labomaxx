using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace LaboMax.Core.Data.Migrations;

/// <summary>
/// Database migration runner with version tracking and rollback support.
/// </summary>
public sealed class MigrationRunner : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ILogger<MigrationRunner> _logger;
    private readonly List<IMigration> _migrations;

    public MigrationRunner(
        SqliteConnection connection,
        ILogger<MigrationRunner> logger)
    {
        _connection = connection;
        _logger = logger;
        _migrations = DiscoverMigrations();
    }

    /// <summary>
    /// Run all pending migrations.
    /// </summary>
    public async Task<int> MigrateAsync(CancellationToken ct = default)
    {
        await EnsureMigrationTableAsync(ct);

        var applied = await GetAppliedMigrationsAsync(ct);
        var pending = _migrations
            .Where(m => !applied.Contains(m.Version))
            .OrderBy(m => m.Version)
            .ToList();

        if (pending.Count == 0)
        {
            _logger.LogInformation("Database is up to date");
            return 0;
        }

        _logger.LogInformation("Running {Count} pending migrations", pending.Count);

        var count = 0;
        foreach (var migration in pending)
        {
            ct.ThrowIfCancellationRequested();

            await using var transaction = _connection.BeginTransaction();
            try
            {
                _logger.LogInformation("Applying migration {Version}: {Name}",
                    migration.Version, migration.Name);

                await migration.UpAsync(_connection, ct);
                await RecordMigrationAsync(migration, ct);

                await transaction.CommitAsync(ct);
                count++;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(ct);
                _logger.LogError(ex, "Migration {Version} failed", migration.Version);
                throw;
            }
        }

        _logger.LogInformation("Applied {Count} migrations successfully", count);
        return count;
    }

    /// <summary>
    /// Rollback the last migration.
    /// </summary>
    public async Task<bool> RollbackAsync(CancellationToken ct = default)
    {
        var applied = await GetAppliedMigrationsAsync(ct);
        if (applied.Count == 0)
        {
            _logger.LogWarning("No migrations to rollback");
            return false;
        }

        var lastVersion = applied.Max();
        var migration = _migrations.FirstOrDefault(m => m.Version == lastVersion);

        if (migration is null)
        {
            _logger.LogError("Migration {Version} not found", lastVersion);
            return false;
        }

        await using var transaction = _connection.BeginTransaction();
        try
        {
            _logger.LogInformation("Rolling back migration {Version}: {Name}",
                migration.Version, migration.Name);

            await migration.DownAsync(_connection, ct);
            await RemoveMigrationAsync(migration.Version, ct);

            await transaction.CommitAsync(ct);
            return true;
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(ct);
            _logger.LogError(ex, "Rollback of migration {Version} failed", lastVersion);
            throw;
        }
    }

    /// <summary>
    /// Get the current database version.
    /// </summary>
    public async Task<long> GetCurrentVersionAsync(CancellationToken ct = default)
    {
        await EnsureMigrationTableAsync(ct);
        var applied = await GetAppliedMigrationsAsync(ct);
        return applied.Count > 0 ? applied.Max() : 0;
    }

    private List<IMigration> DiscoverMigrations()
    {
        return Assembly.GetExecutingAssembly()
            .GetTypes()
            .Where(t => typeof(IMigration).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract)
            .Select(t => (IMigration)Activator.CreateInstance(t)!)
            .OrderBy(m => m.Version)
            .ToList();
    }

    private async Task EnsureMigrationTableAsync(CancellationToken ct)
    {
        await using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS __migrations (
                version INTEGER PRIMARY KEY,
                name TEXT NOT NULL,
                applied_at TEXT NOT NULL
            );
            """;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<List<long>> GetAppliedMigrationsAsync(CancellationToken ct)
    {
        await using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT version FROM __migrations ORDER BY version";

        var versions = new List<long>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            versions.Add(reader.GetInt64(0));
        }
        return versions;
    }

    private async Task RecordMigrationAsync(IMigration migration, CancellationToken ct)
    {
        await using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO __migrations (version, name, applied_at)
            VALUES ($version, $name, $appliedAt)
            """;
        cmd.Parameters.AddWithValue("$version", migration.Version);
        cmd.Parameters.AddWithValue("$name", migration.Name);
        cmd.Parameters.AddWithValue("$appliedAt", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task RemoveMigrationAsync(long version, CancellationToken ct)
    {
        await using var cmd = _connection.CreateCommand();
        cmd.CommandText = "DELETE FROM __migrations WHERE version = $version";
        cmd.Parameters.AddWithValue("$version", version);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public void Dispose()
    {
        // Connection is managed externally
    }
}

/// <summary>
/// Migration interface.
/// </summary>
public interface IMigration
{
    long Version { get; }
    string Name { get; }
    Task UpAsync(SqliteConnection connection, CancellationToken ct = default);
    Task DownAsync(SqliteConnection connection, CancellationToken ct = default);
}

/// <summary>
/// Base class for migrations with common functionality.
/// </summary>
public abstract class MigrationBase : IMigration
{
    public abstract long Version { get; }
    public abstract string Name { get; }

    public abstract Task UpAsync(SqliteConnection connection, CancellationToken ct = default);
    public abstract Task DownAsync(SqliteConnection connection, CancellationToken ct = default);

    protected async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    protected async Task ExecuteAsync(SqliteConnection connection, IEnumerable<string> statements, CancellationToken ct)
    {
        foreach (var sql in statements)
        {
            await ExecuteAsync(connection, sql, ct);
        }
    }
}
