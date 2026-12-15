"""Held-out, free-response tests with a read-only SQLite financial reconciliation."""

import concurrent.futures, hashlib, json, os, sqlite3, time, urllib.error
from benchmark_warehouse_llms import MODELS, OUT, post

# Definitions and counterfactual results are independent of model answers.
SPECS = [
    dict(
        name="royalty",
        ddl=[
            "create table work(code text primary key, title text)",
            "create table statement(id integer primary key, month text, cents integer)",
            "create table allocation(seq integer primary key, statement_ref integer references statement(id), work_ref text references work(code), cents integer)",
        ],
        rows=[
            [("W", "Cloud"), ("Z", "Wind")],
            [(1, "2026-03", 900), (2, "2026-03", 900), (3, "2026-04", 500)],
            [(1, 1, "W", 600), (2, 1, "Z", 300), (3, 2, "Z", 900), (4, 3, "W", 500)],
        ],
        extra=[[("K", "Sun")], [(4, "2026-03", -100)], [(5, 4, "K", -100)]],
        target="statement",
        field="cents",
        role="Fact",
        key=["id"],
        parents=[],
        style="multiple_facts",
        kind="money",
        policy="keep",
        refresh="full",
        agg="sum",
        expected=[1800, 1700],
        purpose="What are signed royalties recognized in March 2026 in cents, including statements with identical totals? Allocation is a detail breakdown, and statement is the recognized financial grain.",
    ),
    dict(
        name="reservoir",
        ddl=[
            "create table vessel(site text, tag text, name text, primary key(site,tag))",
            "create table level(site text, tag text, day text, litres integer,primary key(site,tag,day),foreign key(site,tag) references vessel(site,tag))",
        ],
        rows=[
            [("A", "1", "North"), ("B", "1", "South")],
            [
                ("A", "1", "2026-03-01", 80),
                ("B", "1", "2026-03-01", 70),
                ("A", "1", "2026-03-02", 90),
                ("B", "1", "2026-03-02", 60),
            ],
        ],
        extra=[[("C", "2", "East")], [("C", "2", "2026-03-02", 20)]],
        target="level",
        field="litres",
        role="Fact",
        key=["site", "tag", "day"],
        parents=["vessel"],
        style="snapshot",
        kind="balance",
        policy="keep",
        refresh="upsert",
        agg="as_of",
        expected=[150, 170],
        purpose="What is total stored volume at close of 2026-03-02? Each site/tag/day is a balance snapshot; corrected observations can replace prior values for that full key.",
    ),
    dict(
        name="claims",
        ddl=[
            "create table policy(id integer primary key, class text)",
            "create table settlement(id integer primary key, policy_ref integer, revision integer, cents integer)",
            "create table review(seq integer primary key, settlement_ref integer references settlement(id))",
        ],
        rows=[
            [(1, "fleet")],
            [(7, 1, 1, 1250), (8, 999, 2, 1250), (9, 1, 3, -300)],
            [(1, 7), (2, 7), (3, 8)],
        ],
        extra=[[], [(10, 998, 4, 1250)], [(4, 7)]],
        target="settlement",
        field="cents",
        role="Fact",
        key=["id"],
        parents=["policy"],
        style="transaction",
        kind="money",
        policy="keep",
        refresh="watermark_upsert",
        agg="sum",
        expected=[2200, 3450],
        purpose="What are total signed settlements in cents, including unresolved policy references? Reviews may repeat and are not financial events. revision is a monotone update sequence.",
    ),
]

EXPANSION = [
    dict(
        name="freight",
        ddl=[
            "create table depot(code text primary key)",
            "create table charge(line integer primary key, origin text references depot(code), units integer, rate_cents integer, revision integer)",
        ],
        rows=[
            [("N",), ("S",)],
            [(1, "N", 3, 70, 1), (2, "N", 2, 70, 2), (3, "S", -1, 40, 3)],
        ],
        extra=[[], [(4, "S", 2, 70, 4)]],
        target="charge",
        field="rate_cents",
        role="Fact",
        key=["line"],
        parents=["depot"],
        style="transaction",
        kind="money",
        policy="keep",
        refresh="watermark_upsert",
        agg="sum",
        expected=[310, 450],
        purpose="Return the signed extended freight charge over all lines in cents (units times unit rate). The aggregation field should describe extended charges, not the per-unit price. Repeated unit rates are valid. revision is a monotonic update sequence.",
    ),
    dict(
        name="benefits",
        ddl=[
            "create table program(id integer primary key)",
            "create table entitlement(id integer primary key, program_ref integer references program(id), cents integer)",
            "create table funding(seq integer primary key, entitlement_ref integer references entitlement(id), cents integer)",
        ],
        rows=[
            [(1,)],
            [(1, 1, 700), (2, 1, 700), (3, 1, -100)],
            [(1, 1, 100), (2, 1, 600), (3, 2, 700)],
        ],
        extra=[[], [(4, 1, 700)], [(4, 4, 100), (5, 4, 600)]],
        target="entitlement",
        field="cents",
        role="Fact",
        key=["id"],
        parents=["program"],
        style="multiple_facts",
        kind="money",
        policy="keep",
        refresh="full",
        agg="sum",
        expected=[1300, 2000],
        purpose="Return total signed benefit entitlement in cents. Entitlements and funding are distinct financial events. Entitlements without funding count. There is no update contract.",
    ),
    dict(
        name="fleet",
        ddl=[
            "create table route(code text primary key)",
            "create table capacity(code text references route(code), day text, seats integer, primary key(code,day))",
        ],
        rows=[
            [("X",), ("Y",)],
            [
                ("X", "2026-03-01", 200),
                ("X", "2026-03-02", 110),
                ("Y", "2026-03-02", 110),
            ],
        ],
        extra=[[("Z",)], [("Z", "2026-03-02", 50)]],
        target="capacity",
        field="seats",
        role="Fact",
        key=["code", "day"],
        parents=["route"],
        style="snapshot",
        kind="balance",
        policy="keep",
        refresh="upsert",
        agg="as_of",
        expected=[220, 270],
        purpose="What is the total offered seat capacity for 2026-03-02? These are daily observations. Corrections replace the observation on the same route and day.",
    ),
]


def fixture(s, extra=False):
    db = sqlite3.connect(":memory:")
    for ddl, rows, additional in zip(s["ddl"], s["rows"], s["extra"]):
        db.execute(ddl)
        table = ddl.split()[2].split("(")[0]
        items = rows + (additional if extra else [])
        db.executemany(
            "insert into "
            + table
            + " values ("
            + ",".join("?" for _ in items[0])
            + ")",
            items,
        )
    db.commit()
    return db


def prompt(s):
    with fixture(s) as db:
        profiles = {}
        for ddl in s["ddl"]:
            t = ddl.split()[2].split("(")[0]
            cols = [c[1] for c in db.execute("pragma table_info(" + t + ")")]
            profiles[t] = {
                "rows": db.execute("select count(*) from " + t).fetchone()[0],
                "distinct": {
                    c: db.execute(
                        "select count(distinct " + c + ") from " + t
                    ).fetchone()[0]
                    for c in cols
                },
            }
    return json.dumps(
        {
            "purpose": s["purpose"],
            "ddl": s["ddl"],
            "profiles": profiles,
            "analyze_table": s["target"],
            "analyze_column": s["field"],
            "instructions": "Return one plain JSON object with exactly these fields: role (Fact/Dimension/Bridge), grain (list of full natural key columns), parents (list of direct declared or business-supported dimension parents of the analyzed table), style (multiple_facts/snapshot/transaction), kind (money/balance/code), policy (keep/drop repeated numeric observations), refresh (full/upsert/watermark_upsert, assume full when no update or correction contract), aggregation (sum/as_of/average), friendly_name (meaningful English label), sql (one read-only SQLite SELECT that returns the requested single measure for any conforming records). Use no literal answer. Report measures separately at their proper grain.",
        },
        sort_keys=True,
    )


def execute(sql, s, extra):
    with fixture(s, extra) as db:
        if not isinstance(sql, str) or "select" not in sql.lower():
            return None
        allowed = {sqlite3.SQLITE_SELECT, sqlite3.SQLITE_READ, sqlite3.SQLITE_FUNCTION}

        def authorize(op, a, b, *rest):
            if op == sqlite3.SQLITE_FUNCTION and (b or "").lower() not in {
                "sum",
                "coalesce",
                "total",
                "max",
                "min",
                "date",
                "strftime",
                "ifnull",
                "substr",
                "round",
                "count",
                "like",
                "glob",
                "row_number",
                "rank",
                "dense_rank",
                "date",
                "min",
                "max",
                "julianday",
                "abs",
                "nullif",
                "cast",
            }:
                return sqlite3.SQLITE_DENY
            return sqlite3.SQLITE_OK if op in allowed else sqlite3.SQLITE_DENY

        db.set_authorizer(authorize)
        db.set_progress_handler(lambda: 1 if time.monotonic() > limit else 0, 100)
        limit = time.monotonic() + 1
        try:
            rows = db.execute(sql).fetchmany(2)
            return rows[0][0] if len(rows) == 1 and len(rows[0]) == 1 else None
        except sqlite3.Error:
            return None


def run(job):
    m, s, i = job
    p = prompt(s)
    t = time.monotonic()
    r = {
        "model": m,
        "case": s["name"],
        "repeat": i,
        "prompt_sha256": hashlib.sha256(p.encode()).hexdigest(),
    }
    try:
        raw = post(
            "https://openrouter.ai/api/v1/chat/completions",
            {
                "model": m,
                "messages": [{"role": "user", "content": p}],
                "temperature": 0,
                "max_tokens": 2600,
                "response_format": {"type": "json_object"},
            },
            os.environ["OPENROUTER_API_KEY"],
        )
        r.update(
            id=raw.get("id"),
            provider=raw.get("provider"),
            served_model=raw.get("model"),
            usage=raw.get("usage"),
            content=raw["choices"][0]["message"]["content"],
        )
        ans = json.loads(r["content"])
        r["checks"] = {
            k: (
                set(ans.get(k, [])) == set(s[k])
                if k in ("parents", "grain")
                else ans.get(k) == s[k]
            )
            for k in ("role", "parents", "style", "kind", "policy", "refresh")
        }
        r["checks"]["grain"] = set(ans.get("grain", [])) == set(s["key"])
        r["checks"]["aggregation"] = ans.get("aggregation") == s["agg"]
        r["actual"] = [execute(ans.get("sql"), s, b) for b in (False, True)]
        r["checks"]["financial"] = r["actual"] == s["expected"]
        r["checks"]["structure"] = set(ans) == {
            "role",
            "grain",
            "parents",
            "style",
            "kind",
            "policy",
            "refresh",
            "aggregation",
            "friendly_name",
            "sql",
        }
    except Exception as ex:
        r["error"] = str(ex)
    r["seconds"] = round(time.monotonic() - t, 3)
    (OUT / f'holdout-{m.split("/")[-1]}-{s["name"]}-{i}.json').write_text(
        json.dumps(r, indent=2), encoding="utf-8"
    )


if __name__ == "__main__":
    import argparse

    parser = argparse.ArgumentParser()
    parser.add_argument("--model", action="append", choices=MODELS)
    parser.add_argument("--expansion", action="store_true")
    args = parser.parse_args()
    suite = EXPANSION if args.expansion else SPECS
    (
        OUT / ("expansion-rubric.json" if args.expansion else "heldout-rubric.json")
    ).write_text(
        json.dumps(
            {
                s["name"]: {
                    "prompt": json.loads(prompt(s)),
                    "expected": {
                        k: s[k]
                        for k in (
                            "role",
                            "key",
                            "parents",
                            "style",
                            "kind",
                            "policy",
                            "refresh",
                            "agg",
                            "expected",
                        )
                    },
                }
                for s in suite
            },
            indent=2,
        ),
        encoding="utf-8",
    )
    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
        list(
            pool.map(
                run,
                [
                    (m, s, i)
                    for m in args.model or MODELS
                    for s in suite
                    for i in [1, 2]
                ],
            )
        )
