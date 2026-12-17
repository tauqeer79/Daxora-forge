// Generated from the table map in deploy/sql (keep both in sync via tools/gen-metadata-schema.py).
namespace DataEngineering.Infrastructure.Storage;

public static class SqlMetadataSchema
{
    /// <summary>Collection (file name) → table in schema [de].</summary>
    public static string TableFor(string collection) => "de." + collection.Replace('-', '_') switch
    {
        var t when Tables.Contains(t) => t,
        var t => throw new InvalidOperationException($"No metadata table for collection '{t}'."),
    };

    public static readonly HashSet<string> Tables = ["users", "connections", "pipelines", "pipeline_versions", "runs", "agents", "watermarks", "schedules", "scenarios", "approved_queries", "charts", "dashboards", "projects", "backfills", "code_library", "step_groups", "guided_drafts", "guided_terms", "flow_prefs", "notebooks", "aggregates", "git_links", "comments", "inbox", "plugins", "llm_usage", "prompts", "knowledge_banks", "knowledge_chunks", "deployments", "notifications", "schema_drift", "catalog", "trigger_tokens", "profiles", "profile_jobs", "models", "settings", "shared_state", "data_contracts", "data_products", "feature_sets", "intel_findings", "intel_plans", "intel_investigations"];

    public const string Sql = """
        -- Daxora ETL: SQL Server metadata schema (generated; the app creates the same on start).
        -- Each table keeps the full record in [json] (source of truth) plus readable columns computed from it.
        
        IF SCHEMA_ID(N'de') IS NULL EXEC(N'CREATE SCHEMA de');
        -- Tenants: one row per organisation. On-premises installs use only 'default'. host = the web address that tenant uses.
        IF OBJECT_ID(N'de.tenants', N'U') IS NULL
        CREATE TABLE de.tenants (
            id nvarchar(50) NOT NULL CONSTRAINT PK_de_tenants PRIMARY KEY,
            name nvarchar(200) NOT NULL,
            host nvarchar(255) NULL,
            is_active bit NOT NULL CONSTRAINT DF_de_tenants_active DEFAULT 1,
            created_utc datetime2(3) NOT NULL CONSTRAINT DF_de_tenants_created DEFAULT SYSUTCDATETIME(),
            CONSTRAINT CK_de_tenants_id CHECK (id NOT LIKE '%[^a-z0-9-]%'));
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_de_tenants_host')
            CREATE UNIQUE INDEX UX_de_tenants_host ON de.tenants (host) WHERE host IS NOT NULL;
        IF NOT EXISTS (SELECT 1 FROM de.tenants WHERE id = N'default') INSERT de.tenants (id, name) VALUES (N'default', N'Default organisation');
        -- Platform users and roles (passwords hashed)
        IF OBJECT_ID(N'de.users', N'U') IS NULL
        CREATE TABLE de.users (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_users_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_users_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_users_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_users PRIMARY KEY CLUSTERED (tenant_id, id),
            user_name AS CAST(JSON_VALUE(json,'$.UserName') AS nvarchar(100)),
            display_name AS CAST(JSON_VALUE(json,'$.DisplayName') AS nvarchar(200)),
            email AS CAST(JSON_VALUE(json,'$.Email') AS nvarchar(256)),
            role AS CAST(JSON_VALUE(json,'$.Role') AS nvarchar(30)),
            is_disabled AS CAST(CASE JSON_VALUE(json,'$.IsDisabled') WHEN 'true' THEN 1 WHEN 'false' THEN 0 END AS bit),
            external_provider AS CAST(JSON_VALUE(json,'$.ExternalProvider') AS nvarchar(20)),
            created_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.CreatedAt'), 127),
            last_login_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.LastLoginAt'), 127)
        );
        -- Data source and destination connections (secrets encrypted)
        IF OBJECT_ID(N'de.connections', N'U') IS NULL
        CREATE TABLE de.connections (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_connections_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_connections_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_connections_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_connections PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200)),
            connector_key AS CAST(JSON_VALUE(json,'$.ConnectorKey') AS nvarchar(40)),
            role AS CAST(JSON_VALUE(json,'$.Role') AS nvarchar(30)),
            owner_name AS CAST(JSON_VALUE(json,'$.OwnerName') AS nvarchar(100)),
            is_disabled AS CAST(CASE JSON_VALUE(json,'$.IsDisabled') WHEN 'true' THEN 1 WHEN 'false' THEN 0 END AS bit),
            last_test_succeeded AS CAST(CASE JSON_VALUE(json,'$.LastTestSucceeded') WHEN 'true' THEN 1 WHEN 'false' THEN 0 END AS bit),
            last_tested_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.LastTestedAt'), 127),
            created_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.CreatedAt'), 127)
        );
        -- Pipeline designs
        IF OBJECT_ID(N'de.pipelines', N'U') IS NULL
        CREATE TABLE de.pipelines (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_pipelines_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_pipelines_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_pipelines_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_pipelines PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200)),
            source_object AS CAST(JSON_VALUE(json,'$.Source.ObjectPath') AS nvarchar(400)),
            target_table AS CAST(JSON_VALUE(json,'$.Target.Table') AS nvarchar(200)),
            load_mode AS CAST(JSON_VALUE(json,'$.LoadMode') AS nvarchar(30)),
            current_version AS TRY_CONVERT(int, JSON_VALUE(json,'$.CurrentVersion')),
            deployed_version AS TRY_CONVERT(int, JSON_VALUE(json,'$.DeployedVersion')),
            is_disabled AS CAST(CASE JSON_VALUE(json,'$.IsDisabled') WHEN 'true' THEN 1 WHEN 'false' THEN 0 END AS bit),
            owner_name AS CAST(JSON_VALUE(json,'$.OwnerName') AS nvarchar(100)),
            updated_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.UpdatedAt'), 127)
        );
        -- Immutable compiled versions
        IF OBJECT_ID(N'de.pipeline_versions', N'U') IS NULL
        CREATE TABLE de.pipeline_versions (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_pipeline_versions_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_pipeline_versions_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_pipeline_versions_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_pipeline_versions PRIMARY KEY CLUSTERED (tenant_id, id),
            pipeline_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.PipelineId')),
            version AS TRY_CONVERT(int, JSON_VALUE(json,'$.Version')),
            design_hash AS CAST(JSON_VALUE(json,'$.DesignHash') AS nvarchar(80)),
            created_by AS CAST(JSON_VALUE(json,'$.CreatedBy') AS nvarchar(100)),
            created_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.CreatedAt'), 127)
        );
        -- Run history
        IF OBJECT_ID(N'de.runs', N'U') IS NULL
        CREATE TABLE de.runs (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_runs_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_runs_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_runs_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_runs PRIMARY KEY CLUSTERED (tenant_id, id),
            pipeline_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.PipelineId')),
            pipeline_name AS CAST(JSON_VALUE(json,'$.PipelineName') AS nvarchar(200)),
            version AS TRY_CONVERT(int, JSON_VALUE(json,'$.Version')),
            status AS CAST(JSON_VALUE(json,'$.Status') AS nvarchar(20)),
            trigger_text AS CAST(JSON_VALUE(json,'$.Trigger') AS nvarchar(200)),
            agent_name AS CAST(JSON_VALUE(json,'$.AgentName') AS nvarchar(100)),
            queued_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.QueuedAt'), 127),
            started_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.StartedAt'), 127),
            ended_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.EndedAt'), 127),
            rows_read AS TRY_CONVERT(bigint, JSON_VALUE(json,'$.RowsRead')),
            rows_written AS TRY_CONVERT(bigint, JSON_VALUE(json,'$.RowsWritten')),
            rows_rejected AS TRY_CONVERT(bigint, JSON_VALUE(json,'$.RowsRejected')),
            failed_step AS CAST(JSON_VALUE(json,'$.FailedStep') AS nvarchar(200))
        );
        -- Run history grows large: indexes for the queries the platform runs (best effort; a server that refuses one still starts).
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_de_runs_status')
            BEGIN TRY CREATE INDEX IX_de_runs_status ON de.runs (tenant_id, status) INCLUDE (pipeline_id); END TRY BEGIN CATCH END CATCH;
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_de_runs_pipeline')
            BEGIN TRY CREATE INDEX IX_de_runs_pipeline ON de.runs (tenant_id, pipeline_id, queued_at DESC); END TRY BEGIN CATCH END CATCH;
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_de_runs_queued')
            BEGIN TRY CREATE INDEX IX_de_runs_queued ON de.runs (tenant_id, queued_at DESC); END TRY BEGIN CATCH END CATCH;
        -- Runtime agents
        IF OBJECT_ID(N'de.agents', N'U') IS NULL
        CREATE TABLE de.agents (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_agents_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_agents_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_agents_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_agents PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(100)),
            host AS CAST(JSON_VALUE(json,'$.Host') AS nvarchar(200)),
            pool AS CAST(JSON_VALUE(json,'$.Pool') AS nvarchar(50)),
            agent_version AS CAST(JSON_VALUE(json,'$.Version') AS nvarchar(40)),
            is_revoked AS CAST(CASE JSON_VALUE(json,'$.IsRevoked') WHEN 'true' THEN 1 WHEN 'false' THEN 0 END AS bit),
            last_seen_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.LastSeenAt'), 127)
        );
        -- Incremental / CDC positions per pipeline
        IF OBJECT_ID(N'de.watermarks', N'U') IS NULL
        CREATE TABLE de.watermarks (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_watermarks_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_watermarks_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_watermarks_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_watermarks PRIMARY KEY CLUSTERED (tenant_id, id),
            watermark_column AS CAST(JSON_VALUE(json,'$.Column') AS nvarchar(200)),
            watermark_value AS CAST(JSON_VALUE(json,'$.Value') AS nvarchar(100)),
            run_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.RunId')),
            updated_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.UpdatedAt'), 127)
        );
        -- Schedules
        IF OBJECT_ID(N'de.schedules', N'U') IS NULL
        CREATE TABLE de.schedules (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_schedules_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_schedules_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_schedules_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_schedules PRIMARY KEY CLUSTERED (tenant_id, id),
            pipeline_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.PipelineId')),
            pipeline_name AS CAST(JSON_VALUE(json,'$.PipelineName') AS nvarchar(200)),
            cron AS CAST(JSON_VALUE(json,'$.Cron') AS nvarchar(100)),
            time_zone AS CAST(JSON_VALUE(json,'$.TimeZone') AS nvarchar(100)),
            enabled AS CAST(CASE JSON_VALUE(json,'$.Enabled') WHEN 'true' THEN 1 WHEN 'false' THEN 0 END AS bit),
            next_run_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.NextRunAt'), 127),
            last_fired_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.LastFiredAt'), 127)
        );
        -- Scenarios: pipelines run in order with conditions, on a schedule or on demand
        IF OBJECT_ID(N'de.scenarios', N'U') IS NULL
        CREATE TABLE de.scenarios (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_scenarios_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_scenarios_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_scenarios_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_scenarios PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200)),
            cron AS CAST(JSON_VALUE(json,'$.Cron') AS nvarchar(100)),
            enabled AS CAST(CASE JSON_VALUE(json,'$.Enabled') WHEN 'true' THEN 1 WHEN 'false' THEN 0 END AS bit),
            last_status AS CAST(JSON_VALUE(json,'$.LastStatus') AS nvarchar(30)),
            next_run_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.NextRunAt'), 127)
        );
        -- Approved queries: reviewed read-only queries that plain-English questions are answered with
        IF OBJECT_ID(N'de.approved_queries', N'U') IS NULL
        CREATE TABLE de.approved_queries (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_approved_queries_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_approved_queries_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_approved_queries_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_approved_queries PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200)),
            approved AS CAST(CASE JSON_VALUE(json,'$.Approved') WHEN 'true' THEN 1 WHEN 'false' THEN 0 END AS bit),
            approved_by AS CAST(JSON_VALUE(json,'$.ApprovedBy') AS nvarchar(100))
        );
        -- Charts: saved visualisations over tables
        IF OBJECT_ID(N'de.charts', N'U') IS NULL
        CREATE TABLE de.charts (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_charts_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_charts_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_charts_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_charts PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200)),
            chart_type AS CAST(JSON_VALUE(json,'$.Type') AS nvarchar(30)),
            object_path AS CAST(JSON_VALUE(json,'$.ObjectPath') AS nvarchar(400))
        );
        -- Dashboards: tiles of charts
        IF OBJECT_ID(N'de.dashboards', N'U') IS NULL
        CREATE TABLE de.dashboards (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_dashboards_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_dashboards_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_dashboards_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_dashboards PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200)),
            created_by AS CAST(JSON_VALUE(json,'$.CreatedBy') AS nvarchar(100))
        );
        -- GenAI: model calls through the gateway (no prompt text)
        IF OBJECT_ID(N'de.llm_usage', N'U') IS NULL
        CREATE TABLE de.llm_usage (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_llm_usage_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_llm_usage_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_llm_usage_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_llm_usage PRIMARY KEY CLUSTERED (tenant_id, id),
            purpose AS CAST(JSON_VALUE(json,'$.Purpose') AS nvarchar(100))
        );
        -- GenAI: Prompt Studio templates
        IF OBJECT_ID(N'de.prompts', N'U') IS NULL
        CREATE TABLE de.prompts (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_prompts_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_prompts_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_prompts_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_prompts PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200))
        );
        -- GenAI: knowledge banks (document sets)
        IF OBJECT_ID(N'de.knowledge_banks', N'U') IS NULL
        CREATE TABLE de.knowledge_banks (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_knowledge_banks_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_knowledge_banks_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_knowledge_banks_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_knowledge_banks PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200))
        );
        -- GenAI: searchable document chunks
        IF OBJECT_ID(N'de.knowledge_chunks', N'U') IS NULL
        CREATE TABLE de.knowledge_chunks (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_knowledge_chunks_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_knowledge_chunks_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_knowledge_chunks_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_knowledge_chunks PRIMARY KEY CLUSTERED (tenant_id, id),
            bank_id AS CAST(JSON_VALUE(json,'$.BankId') AS nvarchar(36))
        );
        -- Rolling aggregates (daily/weekly/monthly summary tables)
        IF OBJECT_ID(N'de.aggregates', N'U') IS NULL
        CREATE TABLE de.aggregates (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_aggregates_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_aggregates_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_aggregates_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_aggregates PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200))
        );
        -- Git repositories linked to projects (token encrypted)
        IF OBJECT_ID(N'de.git_links', N'U') IS NULL
        CREATE TABLE de.git_links (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_git_links_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_git_links_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_git_links_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_git_links PRIMARY KEY CLUSTERED (tenant_id, id),
            remote AS CAST(JSON_VALUE(json,'$.RemoteUrl') AS nvarchar(400))
        );
        -- Discussions on objects
        IF OBJECT_ID(N'de.comments', N'U') IS NULL
        CREATE TABLE de.comments (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_comments_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_comments_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_comments_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_comments PRIMARY KEY CLUSTERED (tenant_id, id),
            object_id AS CAST(JSON_VALUE(json,'$.ObjectId') AS nvarchar(100))
        );
        -- Mentions and replies per user
        IF OBJECT_ID(N'de.inbox', N'U') IS NULL
        CREATE TABLE de.inbox (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_inbox_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_inbox_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_inbox_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_inbox PRIMARY KEY CLUSTERED (tenant_id, id),
            user_name AS CAST(JSON_VALUE(json,'$.UserName') AS nvarchar(100))
        );
        -- Installed plugins (step templates, Python modules)
        IF OBJECT_ID(N'de.plugins', N'U') IS NULL
        CREATE TABLE de.plugins (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_plugins_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_plugins_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_plugins_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_plugins PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200))
        );
        -- Code library: reusable Python modules and SQL snippets
        IF OBJECT_ID(N'de.code_library', N'U') IS NULL
        CREATE TABLE de.code_library (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_code_library_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_code_library_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_code_library_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_code_library PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200))
        );
        IF OBJECT_ID(N'de.step_groups', N'U') IS NULL
        CREATE TABLE de.step_groups (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_step_groups_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_step_groups_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_step_groups_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_step_groups PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200))
        );
        IF OBJECT_ID(N'de.guided_drafts', N'U') IS NULL
        CREATE TABLE de.guided_drafts (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_guided_drafts_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_guided_drafts_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_guided_drafts_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_guided_drafts PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200))
        );
        IF OBJECT_ID(N'de.guided_terms', N'U') IS NULL
        CREATE TABLE de.guided_terms (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_guided_terms_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_guided_terms_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_guided_terms_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_guided_terms PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200))
        );
        IF OBJECT_ID(N'de.flow_prefs', N'U') IS NULL
        CREATE TABLE de.flow_prefs (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_flow_prefs_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_flow_prefs_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_flow_prefs_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_flow_prefs PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200))
        );
        -- Notebooks over dataset samples
        IF OBJECT_ID(N'de.notebooks', N'U') IS NULL
        CREATE TABLE de.notebooks (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_notebooks_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_notebooks_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_notebooks_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_notebooks PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200))
        );
        -- Backfills: one run per partition of a date range
        IF OBJECT_ID(N'de.backfills', N'U') IS NULL
        CREATE TABLE de.backfills (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_backfills_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_backfills_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_backfills_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_backfills PRIMARY KEY CLUSTERED (tenant_id, id),
            pipeline_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.PipelineId')),
            pipeline_name AS CAST(JSON_VALUE(json,'$.PipelineName') AS nvarchar(200))
        );
        -- Projects (workspaces) and their members
        IF OBJECT_ID(N'de.projects', N'U') IS NULL
        CREATE TABLE de.projects (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_projects_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_projects_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_projects_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_projects PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200)),
            created_by AS CAST(JSON_VALUE(json,'$.CreatedBy') AS nvarchar(100))
        );
        -- Deployments and rollbacks
        IF OBJECT_ID(N'de.deployments', N'U') IS NULL
        CREATE TABLE de.deployments (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_deployments_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_deployments_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_deployments_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_deployments PRIMARY KEY CLUSTERED (tenant_id, id),
            pipeline_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.PipelineId')),
            pipeline_name AS CAST(JSON_VALUE(json,'$.PipelineName') AS nvarchar(200)),
            version AS TRY_CONVERT(int, JSON_VALUE(json,'$.Version')),
            kind AS CAST(JSON_VALUE(json,'$.Kind') AS nvarchar(20)),
            environment AS CAST(JSON_VALUE(json,'$.Environment') AS nvarchar(30)),
            deployed_by AS CAST(JSON_VALUE(json,'$.By') AS nvarchar(100)),
            deployed_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.At'), 127)
        );
        -- Alert e-mails sent
        IF OBJECT_ID(N'de.notifications', N'U') IS NULL
        CREATE TABLE de.notifications (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_notifications_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_notifications_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_notifications_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_notifications PRIMARY KEY CLUSTERED (tenant_id, id),
            sent_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.At'), 127),
            kind AS CAST(JSON_VALUE(json,'$.Kind') AS nvarchar(30)),
            subject AS CAST(JSON_VALUE(json,'$.Subject') AS nvarchar(400)),
            recipients AS CAST(JSON_VALUE(json,'$.Recipients') AS nvarchar(1000)),
            sent AS CAST(CASE JSON_VALUE(json,'$.Sent') WHEN 'true' THEN 1 WHEN 'false' THEN 0 END AS bit),
            run_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.RunId'))
        );
        -- Detected source schema changes
        IF OBJECT_ID(N'de.schema_drift', N'U') IS NULL
        CREATE TABLE de.schema_drift (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_schema_drift_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_schema_drift_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_schema_drift_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_schema_drift PRIMARY KEY CLUSTERED (tenant_id, id),
            pipeline_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.PipelineId')),
            pipeline_name AS CAST(JSON_VALUE(json,'$.PipelineName') AS nvarchar(200)),
            object_path AS CAST(JSON_VALUE(json,'$.ObjectPath') AS nvarchar(400)),
            detected_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.DetectedAt'), 127),
            acknowledged AS CAST(CASE JSON_VALUE(json,'$.Acknowledged') WHEN 'true' THEN 1 WHEN 'false' THEN 0 END AS bit),
            occurrences AS TRY_CONVERT(int, JSON_VALUE(json,'$.Occurrences'))
        );
        -- Data catalog entries
        IF OBJECT_ID(N'de.catalog', N'U') IS NULL
        CREATE TABLE de.catalog (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_catalog_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_catalog_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_catalog_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_catalog PRIMARY KEY CLUSTERED (tenant_id, id),
            connection_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.ConnectionId')),
            object_path AS CAST(JSON_VALUE(json,'$.ObjectPath') AS nvarchar(400)),
            display_name AS CAST(JSON_VALUE(json,'$.DisplayName') AS nvarchar(200)),
            owner AS CAST(JSON_VALUE(json,'$.Owner') AS nvarchar(100)),
            classification AS CAST(JSON_VALUE(json,'$.Classification') AS nvarchar(30)),
            certified AS CAST(CASE JSON_VALUE(json,'$.Certified') WHEN 'true' THEN 1 WHEN 'false' THEN 0 END AS bit),
            updated_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.UpdatedAt'), 127)
        );
        -- API trigger tokens (hashed)
        IF OBJECT_ID(N'de.trigger_tokens', N'U') IS NULL
        CREATE TABLE de.trigger_tokens (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_trigger_tokens_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_trigger_tokens_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_trigger_tokens_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_trigger_tokens PRIMARY KEY CLUSTERED (tenant_id, id),
            pipeline_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.PipelineId')),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(100)),
            hint AS CAST(JSON_VALUE(json,'$.Hint') AS nvarchar(10)),
            revoked AS CAST(CASE JSON_VALUE(json,'$.Revoked') WHEN 'true' THEN 1 WHEN 'false' THEN 0 END AS bit),
            created_by AS CAST(JSON_VALUE(json,'$.CreatedBy') AS nvarchar(100)),
            last_used_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.LastUsedAt'), 127)
        );
        -- Durable warehouse analysis and publication queue
        IF OBJECT_ID(N'de.profile_jobs', N'U') IS NULL
        CREATE TABLE de.profile_jobs (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_profile_jobs_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_profile_jobs_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_profile_jobs_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_profile_jobs PRIMARY KEY CLUSTERED (tenant_id, id),
            owner_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.OwnerId')),
            status AS CAST(JSON_VALUE(json,'$.Status') AS nvarchar(24)),
            worker_pool AS CAST(JSON_VALUE(json,'$.WorkerPool') AS nvarchar(100)),
            lease_until AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.LeaseUntil'), 127));

        -- Data profiles
        IF OBJECT_ID(N'de.profiles', N'U') IS NULL
        CREATE TABLE de.profiles (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_profiles_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_profiles_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_profiles_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_profiles PRIMARY KEY CLUSTERED (tenant_id, id),
            connection_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.ConnectionId')),
            connection_name AS CAST(JSON_VALUE(json,'$.ConnectionName') AS nvarchar(200)),
            object_path AS CAST(JSON_VALUE(json,'$.ObjectPath') AS nvarchar(400)),
            rows_scanned AS TRY_CONVERT(bigint, JSON_VALUE(json,'$.RowsScanned')),
            duplicate_pct AS TRY_CONVERT(float, JSON_VALUE(json,'$.DuplicatePct')),
            profiled_by AS CAST(JSON_VALUE(json,'$.ProfiledBy') AS nvarchar(100)),
            profiled_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.ProfiledAt'), 127)
        );
        -- Data models
        IF OBJECT_ID(N'de.models', N'U') IS NULL
        CREATE TABLE de.models (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_models_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_models_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_models_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_models PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200)),
            style AS CAST(JSON_VALUE(json,'$.Style') AS nvarchar(30)),
            owner_name AS CAST(JSON_VALUE(json,'$.OwnerName') AS nvarchar(100)),
            ai_model AS CAST(JSON_VALUE(json,'$.AiModel') AS nvarchar(100)),
            updated_at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.UpdatedAt'), 127)
        );
        -- Platform settings (single row)
        IF OBJECT_ID(N'de.settings', N'U') IS NULL
        CREATE TABLE de.settings (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_settings_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_settings_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_settings_updated DEFAULT SYSUTCDATETIME()
        );
        -- Shared state for several web servers: download tickets, server heartbeats, latest background checks
        IF OBJECT_ID(N'de.shared_state', N'U') IS NULL
        CREATE TABLE de.shared_state (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_shared_state_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_shared_state_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_shared_state_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_shared_state PRIMARY KEY CLUSTERED (tenant_id, id),
            state_key AS CAST(JSON_VALUE(json,'$.Key') AS nvarchar(200))
        );
        -- Data contracts: what a pipeline's output promises its consumers (1.63)
        IF OBJECT_ID(N'de.data_contracts', N'U') IS NULL
        CREATE TABLE de.data_contracts (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_data_contracts_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_data_contracts_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_data_contracts_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_data_contracts PRIMARY KEY CLUSTERED (tenant_id, id),
            pipeline_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.PipelineId')),
            pipeline_name AS CAST(JSON_VALUE(json,'$.PipelineName') AS nvarchar(200)),
            owner AS CAST(JSON_VALUE(json,'$.Owner') AS nvarchar(100)),
            status AS CAST(JSON_VALUE(json,'$.Status') AS nvarchar(20)),
            version AS TRY_CONVERT(int, JSON_VALUE(json,'$.Version'))
        );
        -- Data products: owned sets of pipeline outputs offered to consumers (1.63)
        IF OBJECT_ID(N'de.data_products', N'U') IS NULL
        CREATE TABLE de.data_products (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_data_products_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_data_products_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_data_products_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_data_products PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200)),
            domain AS CAST(JSON_VALUE(json,'$.Domain') AS nvarchar(100)),
            owner AS CAST(JSON_VALUE(json,'$.Owner') AS nvarchar(100)),
            status AS CAST(JSON_VALUE(json,'$.Status') AS nvarchar(20)),
            version AS TRY_CONVERT(int, JSON_VALUE(json,'$.Version'))
        );
        -- Feature sets: registered pipeline outputs read by entity key, point-in-time when dated (1.63)
        IF OBJECT_ID(N'de.feature_sets', N'U') IS NULL
        CREATE TABLE de.feature_sets (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_feature_sets_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_feature_sets_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_feature_sets_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_feature_sets PRIMARY KEY CLUSTERED (tenant_id, id),
            name AS CAST(JSON_VALUE(json,'$.Name') AS nvarchar(200)),
            pipeline_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.PipelineId')),
            owner AS CAST(JSON_VALUE(json,'$.Owner') AS nvarchar(100))
        );
        -- Project Intelligence findings (one per problem or opportunity, with evidence and lifecycle)
        IF OBJECT_ID(N'de.intel_findings', N'U') IS NULL
        CREATE TABLE de.intel_findings (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_intel_findings_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_intel_findings_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_intel_findings_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_intel_findings PRIMARY KEY CLUSTERED (tenant_id, id),
            project_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.ProjectId')),
            pipeline_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.PipelineId')),
            kind AS CAST(JSON_VALUE(json,'$.Kind') AS nvarchar(40)),
            status AS CAST(JSON_VALUE(json,'$.Status') AS nvarchar(20)),
            signature AS CAST(JSON_VALUE(json,'$.Signature') AS nvarchar(400))
        );
        -- Project Intelligence improvement plans (typed change, steps, before / estimated / actual)
        IF OBJECT_ID(N'de.intel_plans', N'U') IS NULL
        CREATE TABLE de.intel_plans (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_intel_plans_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_intel_plans_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_intel_plans_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_intel_plans PRIMARY KEY CLUSTERED (tenant_id, id),
            project_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.ProjectId')),
            finding_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.FindingId')),
            pipeline_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.PipelineId')),
            state AS CAST(JSON_VALUE(json,'$.State') AS nvarchar(30))
        );
        -- Project Intelligence analyses (why each ran, what it checked and found)
        IF OBJECT_ID(N'de.intel_investigations', N'U') IS NULL
        CREATE TABLE de.intel_investigations (
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_intel_investigations_tenant DEFAULT N'default',
            id uniqueidentifier NOT NULL,
            json nvarchar(max) NOT NULL CONSTRAINT CK_de_intel_investigations_json CHECK (ISJSON(json) = 1),
            updated_utc datetime2(3) NOT NULL CONSTRAINT DF_de_intel_investigations_updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_de_intel_investigations PRIMARY KEY CLUSTERED (tenant_id, id),
            project_id AS TRY_CONVERT(uniqueidentifier, JSON_VALUE(json,'$.ProjectId')),
            at AS TRY_CONVERT(datetimeoffset(3), JSON_VALUE(json,'$.At'), 127)
        );
        -- Data Protection key ring (decrypts stored secrets), shared by every web server
        IF OBJECT_ID(N'de.dp_keys', N'U') IS NULL
        CREATE TABLE de.dp_keys (
            name nvarchar(200) NOT NULL CONSTRAINT PK_de_dp_keys PRIMARY KEY,
            xml nvarchar(max) NOT NULL,
            created_utc datetime2(3) NOT NULL CONSTRAINT DF_de_dp_keys_created DEFAULT SYSUTCDATETIME()
        );
        -- Audit trail
        IF OBJECT_ID(N'de.audit_log', N'U') IS NULL
        CREATE TABLE de.audit_log (
            seq bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_de_audit_log PRIMARY KEY,
            tenant_id nvarchar(50) NOT NULL CONSTRAINT DF_de_audit_tenant DEFAULT N'default',
            at datetimeoffset(3) NOT NULL,
            actor nvarchar(100) NOT NULL,
            action nvarchar(100) NOT NULL,
            target nvarchar(400) NOT NULL,
            success bit NOT NULL,
            details nvarchar(2000) NULL,
            json nvarchar(max) NOT NULL);
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_de_audit_log_at') CREATE INDEX IX_de_audit_log_at ON de.audit_log (tenant_id, at);
        """;
}
