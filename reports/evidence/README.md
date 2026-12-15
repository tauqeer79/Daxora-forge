# Daxora warehouse validation evidence

The SQL exports contain synthetic fixtures and their populated PostgreSQL warehouse tables. Each scenario directory contains its editable pipeline designs and the semantic manifests returned for actual runs. The saved pipeline connection IDs belong to the test harness. Bind source and destination connections before deploying them elsewhere.

## Restore and verify

Use PostgreSQL 18 client tools on PATH and a disposable database server. Set PGHOST, PGPORT, PGUSER and the usual PostgreSQL password mechanism for that server. From the project root run:

    ./tools/Verify-WarehouseExports.ps1 -EvidenceDirectory ./reports/evidence/warehouse

The verifier creates a uniquely named database, restores all available SQL dumps and queries the destination tables. It checks signed transaction totals and distinct keys, the two independently grained HR facts, and inventory balances for each observation date. It leaves the restored database available for inspection. The supplied restore-verification.json lists the database used during this assignment and the verified dumps.

## Repeat development tests

Build the .NET 8 solution in Release, then execute tests/DataEngineering.Tests/bin/Release/net8.0/DataEngineering.Tests.dll. TEST_FILTER selects a test by name. An unavailable integration reports skipped or partial. For the PostgreSQL acceptance tests, use a disposable cluster with a dedicated daxora user and set DAXORA_PHASE2_PG_PORT and PGPASSWORD. The test harness creates temporary schemas. DAXORA_WAREHOUSE_EVIDENCE retains the named fixtures and writes the corresponding JSON. Without that setting the harness removes its own temporary schemas.

DAXORA_WIDE_WAREHOUSE=1 enables the 50-table publication fixture. DAXORA_DEEP_DISCOVERY=1 enables the 55-table discovery case. DAXORA_LARGE_KEYS=1 enables the 200,005-member reference. DAXORA_RELATION_SEED and DAXORA_WAREHOUSE_SEED select reproducible synthetic trials. DAXORA_VOLUME_ROWS runs an independent signed-value reconciliation and replay up to two million source transactions. Run the named fixture, randomized and large-volume tests separately so the evidence directory is unambiguous.

Oracle, MySQL, MariaDB, SQL Server, ODBC and Dremio integration require separate disposable services. The published figures identify the scenarios actually executed. The native Oracle and MySQL publishing tests use two fresh source tables, a unique destination schema and the application's generated pipelines. They remove their own temporary objects after independent SQL reconciliation.

## Interpreting the results

The labeled relationship suites use independently constructed expected column pairs and an adversarial alternative. Seeded trials vary data within a known fixture family. Environment-specific and randomized reruns overlap coverage with the broad suite. The PDF reports these separately. The solution-advisories file records a point-in-time scan. Published manifests distinguish the logical relationship from a matching visible destination foreign-key declaration.

## Independently query the semantic manifest

The native-sources directory contains three further populated PostgreSQL exports produced from Oracle, MySQL and Dremio. Run the same restore verifier with that directory and save the verifier output as restore-native-verification.json. For a new restore, update the Database field in each corresponding verification JSON with the database the verifier created. Provide PGHOST, PGPORT, PGUSER and credentials for those restored databases, then run python reports/evidence/verify_manifest_consumer.py with psql on PATH. The program projects manifest columns, executes mapped to-one joins and records row counts, null keys and non-null orphans in external-manifest-verification.json.
