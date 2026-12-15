"""Read-only independent verification of the 32-table acceptance fixture."""
import argparse
import json
import os
import subprocess
from datetime import datetime
from decimal import Decimal
from pathlib import Path


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def quoted(name):
    return '"' + name.replace('"', '""') + '"'


def query(sql):
    return subprocess.check_output(
        [os.environ.get("PSQL", "psql"), "-XAtq", "-v", "ON_ERROR_STOP=1", "-c", sql],
        text=True,
    ).strip().split("|")


def seconds_covered(intervals):
    intervals = sorted(intervals)
    start, end = intervals[0]
    seconds = 0
    for left, right in intervals[1:]:
        if left > end:
            seconds += (end - start).total_seconds()
            start, end = left, right
        else:
            end = max(end, right)
    return seconds + (end - start).total_seconds()


def timing(metadata, receipt):
    job = next(j for j in read(metadata / "profile-jobs.json") if j["Id"] == receipt["publicationId"])
    run_index = {r["Id"]: r for r in read(metadata / "runs.json")}
    bounds = [
        tuple(datetime.fromisoformat(run_index[t["runId"]][k]) for k in ("QueuedAt", "StartedAt", "EndedAt"))
        for t in receipt["tables"]
    ]
    start = datetime.fromisoformat(job["Submitted"])
    stop = datetime.fromisoformat(receipt["validatedAt"])
    first = min(a for a, _, _ in bounds)
    last = max(c for _, _, c in bounds)
    busy = seconds_covered([(a, c) for a, _, c in bounds])
    executing = seconds_covered([(b, c) for _, b, c in bounds])
    return dict(
        start=start.isoformat(), end=stop.isoformat(), total_seconds=(stop-start).total_seconds(),
        approval_to_first_queue=(first-start).total_seconds(),
        inter_wave_idle=(last-first).total_seconds()-busy,
        queued_without_execution=busy-executing, executing=executing,
        last_run_to_validation=(stop-last).total_seconds(),
    )


def verify(receipt, gold):
    domains = {v["fact"]: v for v in gold["domains"].values()}
    tables = []
    for t in receipt["tables"]:
        source = ".".join(map(quoted, t["sourceObject"].split(".")))
        dest = quoted(t["destinationSchema"]) + "." + quoted(t["destinationTable"])
        source_columns, dest_columns = [], []
        for c in t["outputColumns"]:
            assert len(c["sources"]) == 1, "Unaccounted generated column"
            col = quoted(c["sources"][0].removeprefix("source."))
            if c["canonicalType"].startswith("String") and any("trim" in o.lower() for o in c["operations"]):
                col = "btrim("+col+")"
            source_columns.append(col)
            dest_columns.append(quoted(c["name"]))
        a = f"SELECT {','.join(source_columns)} FROM {source}"
        b = f"SELECT {','.join(dest_columns)} FROM {dest}"
        n, missing, extra = map(int, query(f"SELECT (SELECT count(*) FROM {dest}),"
            f"(SELECT count(*) FROM (({a}) EXCEPT ALL ({b})) x),"
            f"(SELECT count(*) FROM (({b}) EXCEPT ALL ({a})) x)"))
        assert missing == extra == 0
        row = dict(source=t["sourceObject"], destination=t["destinationTable"], mapped_columns=len(dest_columns),
                   rows=n, missing=missing, extra=extra)
        if expected := domains.get(t["sourceObject"].split(".")[1]):
            key = next(c["name"] for c in t["outputColumns"] if c["name"].endswith("_Event_Number"))
            amount = next(c["name"] for c in t["outputColumns"] if c["name"].endswith("_Amount_USD"))
            distinct, total = query(f"SELECT count(distinct {quoted(key)}), sum({quoted(amount)}) FROM {dest}")
            assert int(distinct) == expected["facts"] == n and Decimal(total) == Decimal(expected["amount"])
            row.update(distinct_keys=int(distinct), amount_usd=total, expected=expected)
        tables.append(row)
    assert len(tables) == 32 and sum(r["rows"] for r in tables) == 112
    assert sum("expected" in r for r in tables) == len(domains) == 8
    return tables


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    for k in ("receipt", "metadata", "gold", "output"):
        ap.add_argument(k, type=Path)
    args = ap.parse_args()
    assert os.environ["PGDATABASE"].startswith("daxora_workflow_")
    receipt = read(args.receipt)
    timing_result = timing(args.metadata, receipt)
    checked = verify(receipt, read(args.gold))
    report = dict(publication=receipt["publicationId"], release_schema=receipt["releaseSchema"],
                  reference_checks=len(receipt["referenceChecks"]), timing=timing_result, tables=checked)
    args.output.write_text(json.dumps(report, indent=2))
    print("Verified", len(checked), "tables in", timing_result["total_seconds"], "seconds from approval to validated receipt")
