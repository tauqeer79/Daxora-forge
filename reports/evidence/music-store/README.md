# Digital music store validation

This case uses Luis Rocha's Chinook 1.4.5 at commit 7f67772503d71ba90f19283c38e93923addb43fa, available at https://github.com/lerocha/chinook-database/tree/7f67772503d71ba90f19283c38e93923addb43fa. See LICENSE.md for the upstream license. SQLite and PostgreSQL were loaded from separate upstream artifacts.

To inspect the retained source and warehouse, create a new disposable PostgreSQL database and run psql -X -v ON_ERROR_STOP=1 -d DATABASE -f published-warehouse.sql. The export contains the upstream public schema and one generated destination schema. The public schema creation in the dump is idempotent so it restores into a normal fresh database.

To repeat the independent comparison, set DAXORA_CHINOOK_SQLITE to the upstream Chinook_Sqlite.sqlite file, DAXORA_CHINOOK_RESTORE to the name of that newly restored database, and ordinary PGHOST, PGPORT, PGUSER and password settings. Run python verify_music.py. The JSON output compares all invoice and invoice-line records across the two database engines, declares relationship endpoint results, and records the four independently reviewed retail roles.

To regenerate with Daxora, point DAXORA_CHINOOK_DATABASE at a disposable PostgreSQL copy with only Chinook tables in its public schema. Set DAXORA_PHASE2_PG_PORT, PGPASSWORD for the local daxora user and DAXORA_CHINOOK_EVIDENCE to a fresh output directory. Build the solution and run the test executable with TEST_FILTER set to external digital music. The test leaves a uniquely named populated warehouse schema for inspection. This fixture uses replay with unchanged source rows.
