# Daxora ETL | isolated acceptance runbook

This bundle describes a single Windows workstation. Do not point any test at the installation used by other users. The disposable database names, URLs and worker registrations in evidence will not remain active.

## Build from BI_NextGen

    git rev-parse HEAD
    cd frontend
    npm ci --ignore-scripts
    npm run build
    cd ..
    dotnet publish src/DataEngineering.Web -c Release --no-restore -o <new-lab>/Web
    dotnet publish src/DataEngineering.Runtime -c Release --no-restore -o <new-lab>/Runtime
    dotnet build tests/DataEngineering.Tests -c Release --no-restore -o tests/DataEngineering.Tests/bin/done18

Full regression source 6fa9466. Latest source 7033a38 received a targeted four-window PostgreSQL run after changing the marker check. Rollback checkpoint bb5651a. The lab used the existing restored packages and an incremental npm install of @tanstack/react-table 8.21.3. Restore from approved internal mirrors for a clean build. Keep backups before any schema migration. Never drop a live metadata table to revert an application build.

## Private process configuration

Use a new empty directory and a new SQL Server database. Before any host starts, create a private JSON configuration file with the following example structure. Replace all placeholders and set BI_NEXTGEN_CONFIG to its absolute path for every process. Reject the launch if the effective paths or database are inherited from an installation. Ensure a private encryption key ring, output root and identity with no access to shared targets.

    {"DataEngineering":{"DataPath":"<private-root>","MetadataProvider":"SqlServer","BuiltInAgent":{"Enabled":false},"Warehouse":{"External":true}}}

Supply ConnectionStrings__Metadata through an isolated secret store. Set ASPNETCORE_URLS to an unused loopback listener for the lab. Do not start the scheduler until all stored jobs and writable destinations have been inspected. Supply only the authorized ReportStudio__Ai__Endpoint, ReportStudio__Ai__ApiKey and ReportStudio__Ai__Model environment variables. No cloud fallback.

    dotnet <new-lab>/Web/DataEngineering.Web.dll
    dotnet <new-lab>/Web/DataEngineering.Web.dll --warehouse-worker
    dotnet <new-lab>/Web/DataEngineering.Web.dll --scheduler-only
    dotnet <new-lab>/Runtime/DataEngineering.Runtime.dll

Use separate worker processes with DataEngineering__Warehouse__Capabilities set to Analysis and Publication. Match DataEngineering__Warehouse__Pool to the configured queue. Each runtime needs its own Agent__ControlPlaneUrl, Agent__Name, Agent__Token, Agent__WorkPath, Agent__OutputRoot and Agent__MaxParallelRuns. For non-loopback deployments require trusted TLS and restrict network egress. Use one service identity per trust boundary. For Windows services, systemd or OpenShift, map these entry points into separately managed services, mount the protected configuration and set worker CPU and memory limits. No remote or container certification was performed.

## Tenancy and rollback

File metadata is single-instance. The SQL installation script is deploy/sql/01-create-metadata-database.sql. It now includes step_groups, guided_drafts, guided_terms and flow_prefs. Tenant routing uses de.tenants. Register the default hostname and every required web, control and worker hostname in the same reviewed migration before enabling host routing. The current schema permits one host per tenant. Once any tenant host is assigned, unmatched and disabled hosts return HTTP 421. Allow the directory cache to expire (30 seconds). Restrict setup to the provisioning administrator and trusted networks until the first admin is created. Verify unique tenant identities, per-tenant secret protection and connection visibility. Never copy test identities to a live directory. No self-service tenant provisioning UI was added.

For rollback drain private workers, preserve logs and published data, restore the prior binaries and the matching configuration or database backup in isolation. Do not reset a publication watermark or remove any active or leased version. Refer to the published source policy before combining facts. A forecast table is separate from warehouse activation and must be scheduled independently.

## Reproduce the checks

Harness guards require a disposable LocalDB instance matching DxReal_ followed by eight hex digits, a private PostgreSQL server and isolated service paths. Supply DAXORA_TEST_LOCALDB_INSTANCE, DAXORA_CROSS_DATABASE_LOCALDB=1, PG_TEST_PORT, PG_TEST_PASSWORD, PG_LAB_DIRECTORY, DAXORA_RELEASE_LAB, TEST_STACK=1 and the isolated LAB_READER and LAB_WRITER secrets to appropriate opt-in tests. Never print these values. Check SHOW data_directory before any SQL. The private synthetic case source and key are in tests/enterprise-analytics. The scripts depend on the generated lab artifacts and databases. They are not one-click database installers.

    dotnet tests/DataEngineering.Tests/bin/done18/DataEngineering.Tests.dll
    python tests/enterprise-analytics/score.py <case-directory>
    python tests/enterprise-analytics/compare.py <output-directory> <successful-publication-log>
    psql -X -v ON_ERROR_STOP=1 -d dispatch_write -f tests/enterprise-analytics/dispatch-reconcile.sql

In the final full run no TEST_FILTER was set. LAB_LIMIT=0 omitted the prior tiny-job benchmark. Long outage checks ran separately with LONG_OUTAGE_TEST=1 on 173de99. For the mixed test select TEST_FILTER=Enterprise operational workload, REAL_AGENTS=4, REAL_ROWS=500000 and LAB_PARTITIONS=100 or 200. For scheduled files use TEST_FILTER=Clocked multi-format runtime soak, LAB_SQL_SOAK=1 and LAB_WINDOWS=40. For the changing groups case select TEST_FILTER=Analytical publication with changing, ANALYTIC_WINDOWS=4 and ANALYTIC_ROWS=100000. Isolated browser sessions use REAL_BROWSER=1 and LAB_ANALYTICS_UI=1 with dispatch_read and dispatch_write. The tests create and retire their own metadata databases. The browser harness is intentionally interactive. End it by removing only its own temporary interactive/url marker.

## BI interpretation

For each summary select a single compatible source, one grain and compatible measurement units. Check sourcePolicy, summary, dimension keys and outputColumns. Use the detail source when filters or drill levels are absent. Never add detail and summary, sibling summaries, or header and line totals together. Recalculate averages from component sums and valid counts. Exact distinct counts do not roll up. Forecast points are model outputs, not revenue. Do not assume automatic query routing.

