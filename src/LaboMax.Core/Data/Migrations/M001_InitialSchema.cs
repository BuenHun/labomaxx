using Microsoft.Data.Sqlite;

namespace LaboMax.Core.Data.Migrations;

/// <summary>
/// Initial database schema migration.
/// </summary>
public sealed class M001_InitialSchema : MigrationBase
{
    public override long Version => 1;
    public override string Name => "InitialSchema";

    public override Task UpAsync(SqliteConnection connection, CancellationToken ct = default)
    {
        var statements = new[]
        {
            // Jobs table
            """
            CREATE TABLE jobs (
                id TEXT PRIMARY KEY,
                goal_description TEXT NOT NULL,
                goal_context TEXT,
                status TEXT NOT NULL DEFAULT 'pending',
                priority TEXT NOT NULL DEFAULT 'normal',
                max_steps INTEGER NOT NULL DEFAULT 20,
                timeout_seconds INTEGER NOT NULL DEFAULT 300,
                created_at TEXT NOT NULL,
                started_at TEXT,
                completed_at TEXT,
                current_step TEXT,
                result_summary TEXT,
                result_data TEXT,
                error TEXT,
                metadata TEXT
            )
            """,

            // Jobs indexes
            "CREATE INDEX idx_jobs_status ON jobs(status)",
            "CREATE INDEX idx_jobs_created_at ON jobs(created_at DESC)",

            // Job steps table
            """
            CREATE TABLE job_steps (
                id TEXT PRIMARY KEY,
                job_id TEXT NOT NULL REFERENCES jobs(id) ON DELETE CASCADE,
                name TEXT NOT NULL,
                type TEXT NOT NULL,
                status TEXT NOT NULL DEFAULT 'pending',
                sequence_number INTEGER NOT NULL,
                started_at TEXT,
                completed_at TEXT,
                input TEXT,
                output TEXT,
                reasoning TEXT,
                error TEXT,
                attempt INTEGER NOT NULL DEFAULT 1
            )
            """,

            "CREATE INDEX idx_job_steps_job_id ON job_steps(job_id)",
            "CREATE INDEX idx_job_steps_sequence ON job_steps(job_id, sequence_number)",

            // Agents table
            """
            CREATE TABLE agents (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                persona TEXT,
                system_prompt TEXT,
                capabilities TEXT,
                allowed_tools TEXT,
                model TEXT,
                provider TEXT,
                config TEXT,
                status TEXT NOT NULL DEFAULT 'idle',
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            )
            """,

            "CREATE INDEX idx_agents_status ON agents(status)",

            // Collaborations table
            """
            CREATE TABLE collaborations (
                id TEXT PRIMARY KEY,
                title TEXT NOT NULL,
                objective TEXT,
                agent_ids TEXT NOT NULL,
                mode TEXT NOT NULL DEFAULT 'sequential',
                status TEXT NOT NULL DEFAULT 'active',
                created_at TEXT NOT NULL,
                completed_at TEXT,
                result TEXT
            )
            """,

            // Collaboration messages
            """
            CREATE TABLE collaboration_messages (
                id TEXT PRIMARY KEY,
                collaboration_id TEXT NOT NULL REFERENCES collaborations(id) ON DELETE CASCADE,
                agent_id TEXT REFERENCES agents(id),
                role TEXT NOT NULL,
                content TEXT,
                tool_calls TEXT,
                created_at TEXT NOT NULL
            )
            """,

            "CREATE INDEX idx_collab_messages_collab ON collaboration_messages(collaboration_id)",

            // Plugins table
            """
            CREATE TABLE plugins (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                version TEXT NOT NULL,
                description TEXT,
                author TEXT,
                is_enabled INTEGER NOT NULL DEFAULT 1,
                status TEXT NOT NULL DEFAULT 'stopped',
                capabilities TEXT,
                config TEXT,
                installed_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            )
            """,

            // Plugin actions
            """
            CREATE TABLE plugin_actions (
                id TEXT PRIMARY KEY,
                plugin_id TEXT NOT NULL REFERENCES plugins(id) ON DELETE CASCADE,
                name TEXT NOT NULL,
                description TEXT,
                risk_level TEXT NOT NULL DEFAULT 'low',
                requires_approval INTEGER NOT NULL DEFAULT 0,
                input_schema TEXT,
                output_schema TEXT,
                timeout_ms INTEGER
            )
            """,

            "CREATE INDEX idx_plugin_actions_plugin ON plugin_actions(plugin_id)",

            // Approvals table
            """
            CREATE TABLE approvals (
                id TEXT PRIMARY KEY,
                job_id TEXT NOT NULL REFERENCES jobs(id) ON DELETE CASCADE,
                step_id TEXT REFERENCES job_steps(id),
                plugin_id TEXT NOT NULL,
                action_id TEXT NOT NULL,
                description TEXT,
                risk_level TEXT NOT NULL,
                status TEXT NOT NULL DEFAULT 'pending',
                created_at TEXT NOT NULL,
                expires_at TEXT,
                decided_by TEXT,
                decided_at TEXT,
                decision_reason TEXT,
                token TEXT
            )
            """,

            "CREATE INDEX idx_approvals_job ON approvals(job_id)",
            "CREATE INDEX idx_approvals_status ON approvals(status)",

            // Safety budget table
            """
            CREATE TABLE safety_budgets (
                resource_id TEXT PRIMARY KEY,
                operations_used INTEGER NOT NULL DEFAULT 0,
                max_operations INTEGER NOT NULL DEFAULT 1000,
                cost_used REAL NOT NULL DEFAULT 0,
                max_cost REAL NOT NULL DEFAULT 100,
                risk_score REAL NOT NULL DEFAULT 0,
                max_risk_score REAL NOT NULL DEFAULT 10,
                reset_at TEXT NOT NULL
            )
            """,

            // Budget allocations
            """
            CREATE TABLE budget_allocations (
                id TEXT PRIMARY KEY,
                resource_id TEXT NOT NULL REFERENCES safety_budgets(resource_id),
                operation_type TEXT NOT NULL,
                allocated_amount REAL NOT NULL,
                actual_cost REAL,
                success INTEGER,
                created_at TEXT NOT NULL,
                expires_at TEXT NOT NULL,
                released_at TEXT
            )
            """,

            "CREATE INDEX idx_budget_allocs_resource ON budget_allocations(resource_id)",

            // Durable queue table
            """
            CREATE TABLE durable_queue (
                id TEXT PRIMARY KEY,
                queue_name TEXT NOT NULL,
                payload TEXT NOT NULL,
                priority INTEGER NOT NULL DEFAULT 0,
                status TEXT NOT NULL DEFAULT 'pending',
                created_at TEXT NOT NULL,
                scheduled_at TEXT,
                locked_until TEXT,
                attempt_count INTEGER NOT NULL DEFAULT 0,
                last_error TEXT
            )
            """,

            "CREATE INDEX idx_queue_pending ON durable_queue(queue_name, status, priority DESC, scheduled_at)",
            "CREATE INDEX idx_queue_status ON durable_queue(status)",

            // Audit log table
            """
            CREATE TABLE audit_logs (
                id TEXT PRIMARY KEY,
                timestamp TEXT NOT NULL,
                level TEXT NOT NULL,
                category TEXT NOT NULL,
                action TEXT NOT NULL,
                actor TEXT,
                resource_type TEXT,
                resource_id TEXT,
                details TEXT,
                ip_address TEXT,
                user_agent TEXT
            )
            """,

            "CREATE INDEX idx_audit_timestamp ON audit_logs(timestamp DESC)",
            "CREATE INDEX idx_audit_category ON audit_logs(category)",
            "CREATE INDEX idx_audit_actor ON audit_logs(actor)",

            // Circuit breaker state
            """
            CREATE TABLE circuit_breakers (
                resource_id TEXT PRIMARY KEY,
                state TEXT NOT NULL DEFAULT 'closed',
                failure_count INTEGER NOT NULL DEFAULT 0,
                last_failure_at TEXT,
                opened_at TEXT,
                next_retry_at TEXT
            )
            """,

            // LLM usage tracking
            """
            CREATE TABLE llm_usage (
                id TEXT PRIMARY KEY,
                provider TEXT NOT NULL,
                model TEXT NOT NULL,
                job_id TEXT REFERENCES jobs(id),
                prompt_tokens INTEGER NOT NULL,
                completion_tokens INTEGER NOT NULL,
                total_tokens INTEGER NOT NULL,
                latency_ms REAL NOT NULL,
                estimated_cost REAL,
                created_at TEXT NOT NULL
            )
            """,

            "CREATE INDEX idx_llm_usage_provider ON llm_usage(provider)",
            "CREATE INDEX idx_llm_usage_created ON llm_usage(created_at DESC)",

            // Settings table
            """
            CREATE TABLE settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL,
                description TEXT,
                updated_at TEXT NOT NULL
            )
            """
        };

        return ExecuteAsync(connection, statements, ct);
    }

    public override Task DownAsync(SqliteConnection connection, CancellationToken ct = default)
    {
        var statements = new[]
        {
            "DROP TABLE IF EXISTS settings",
            "DROP TABLE IF EXISTS llm_usage",
            "DROP TABLE IF EXISTS circuit_breakers",
            "DROP TABLE IF EXISTS audit_logs",
            "DROP TABLE IF EXISTS durable_queue",
            "DROP TABLE IF EXISTS budget_allocations",
            "DROP TABLE IF EXISTS safety_budgets",
            "DROP TABLE IF EXISTS approvals",
            "DROP TABLE IF EXISTS plugin_actions",
            "DROP TABLE IF EXISTS plugins",
            "DROP TABLE IF EXISTS collaboration_messages",
            "DROP TABLE IF EXISTS collaborations",
            "DROP TABLE IF EXISTS agents",
            "DROP TABLE IF EXISTS job_steps",
            "DROP TABLE IF EXISTS jobs"
        };

        return ExecuteAsync(connection, statements, ct);
    }
}
