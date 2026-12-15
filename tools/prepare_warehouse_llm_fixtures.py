"""Create private PostgreSQL copies of the three held-out SQLite fixtures for Daxora."""

import os, uuid, subprocess
from pathlib import Path
from benchmark_warehouse_holdout import SPECS

db = "daxora_modelbench_" + uuid.uuid4().hex[:10]
subprocess.run(["createdb", db], check=True)
for s in SPECS:
    statements = ["create schema " + s["name"], "set search_path to " + s["name"]]
    for ddl, rows in zip(s["ddl"], s["rows"]):
        statements.append(ddl)
        table = ddl.split()[2].split("(")[0]
        for row in rows:
            values = ",".join(
                str(v) if isinstance(v, int) else "'" + v.replace("'", "''") + "'"
                for v in row
            )
            statements.append("insert into " + table + " values (" + values + ")")
    subprocess.run(
        ["psql", "-X", "-q", "-v", "ON_ERROR_STOP=1", "-d", db],
        input=";\n".join(statements) + ";",
        text=True,
        check=True,
    )
print(db)
