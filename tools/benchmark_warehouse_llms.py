"""Run comparable synthetic ETL cases against an authorized OpenAI-compatible gateway."""

import concurrent.futures, csv, hashlib, json, os, random, time, urllib.error, urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
EV = ROOT / "reports/evidence"
OUT = EV / "on-premises" / "govai" / os.getenv("DAXORA_LOCAL_THINKING", "off")
MODELS = [
    "deepseek/deepseek-v4.1-flash-1214",
    "qwen/qwen4-35b-a3b",
    "qwen/qwen4-max",
    "anthropic/claude-sonnet-5.5",
    "openai/gpt-5.4-mini",
    "anthropic/claude-sonnet-5",
    "anthropic/claude-opus-5.5",
    "openai/gpt-5.5",
    "google/gemini-3.1-pro-preview",
    "Qwen/Qwen3.8-27B-FP8",
]
# Business definitions were fixed before requesting any model output.
CASES = [
    (
        "compensation",
        "warehouse/compensation/constellation",
        "payroll_line",
        "Fact",
        "slip",
        "department",
        "gross_amount",
        "gross_amount is pay for one payroll line",
        "sum each fact independently before joining department totals",
        "separate payroll and benefit facts with a shared department",
        "keep a second payment with the same amount",
        "full refresh until a reliable change position is established",
    ),
    (
        "inventory",
        "warehouse/inventory/snapshots",
        "daily_position",
        "Fact",
        "sku+as_of",
        "component",
        "quantity",
        "quantity is the balance at observation time",
        "sum across items on one date only",
        "separate snapshots and factless inspections with a shared item",
        "preserve distinct padded business keys",
        "upsert the full item and observation-date key",
    ),
    (
        "treasury",
        "warehouse/treasury/publication",
        "posting",
        "Fact",
        "event_id",
        None,
        "amount",
        "amount is a signed posting in its recorded currency",
        "sum within currency",
        "single posting fact with currency context",
        "retain negative and zero postings",
        "upsert by event identifier using revision after successful publication",
    ),
    (
        "purchasing",
        "warehouse/purchasing/publication",
        "receipt",
        "Fact",
        "event_id",
        "supplier",
        "amount",
        "amount is the signed value of a receipt",
        "sum at receipt grain before any one-to-many expansion",
        "a receipt star referencing supplier, depot and article",
        "retain receipts missing optional dimension values",
        "upsert by event identifier using revision after successful publication",
    ),
    (
        "music",
        "music-store/publication",
        "invoice",
        "Fact",
        "invoice_id",
        "customer",
        "total",
        "total is invoice-header revenue",
        "sum headers separately from extended line amounts",
        "separate financial header and detail grains with a track dimension",
        "preserve repeated invoice lines with different line identifiers",
        "full refresh until a reliable change position is established",
    ),
]
WEIGHTS = {
    "business": 25,
    "design": 25,
    "relationship": 20,
    "preparation": 15,
    "structured": 10,
    "consistency": 5,
}


def read(p):
    return json.loads(p.read_text(encoding="utf-8-sig"))


def post(url, body=None, key=None):
    h = {"Content-Type": "application/json"}
    if key:
        h["Authorization"] = "Bearer " + key
    req = urllib.request.Request(
        url, data=None if body is None else json.dumps(body).encode(), headers=h
    )
    from urllib.parse import urlsplit
    if urlsplit(url).netloc != "llmapi.govai.ae" or not url.startswith("https://llmapi.govai.ae/"):
        raise ValueError("Only the authorized GovAI benchmark origin is enabled")
    class NoRedirect(urllib.request.HTTPRedirectHandler):
        def redirect_request(self, *args):
            return None
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())
    with opener.open(req, timeout=120) as r:
        return json.load(r)


LOCAL_MODELS = ["kimi-k2.5", "qwen4-35b-a3b", "glm-5", "glm-5.2", "glm-5.3", "qwen3-235b-fp16", "qwen-3.8-27b-fp8", "deepseek-v4.1-flash"]
WAREHOUSE_GUIDANCE = ("Validate grain and declared keys before selecting a design. Preserve separate facts and legitimate "
    "repeated events. Never deduplicate by amount. Snapshot balances and capacity cannot be summed across time; "
    "distinguish a scoped SQL answer from a safe default aggregation. Preserve units, currency and effective dates. "
    "Use only identifiers and enumerated output values supplied by the contract. Validate the answer before returning JSON.")


def govai_key():
    endpoint = os.environ.get("ReportStudio__Ai__Endpoint", "").strip().rstrip("/")
    if endpoint != "https://llmapi.govai.ae/chat/completions":
        raise ValueError("ReportStudio AI environment must select the verified GovAI path")
    return os.environ["ReportStudio__Ai__ApiKey"]


def completion(model, payload):
    if model not in LOCAL_MODELS:
        raise ValueError("Model is unavailable on the authorized benchmark endpoint")
    body = {k:v for k,v in payload.items() if k != "provider"}
    body["messages"] = [{"role":"system","content":WAREHOUSE_GUIDANCE}, *body["messages"]]
    body["chat_template_kwargs"] = {"enable_thinking": os.getenv("DAXORA_LOCAL_THINKING", "off") == "on"}
    return post("https://llmapi.govai.ae/chat/completions", body, govai_key())


def make(case):
    (
        name,
        file,
        focus,
        role,
        grain,
        parent,
        measure,
        meaning,
        agg,
        design,
        clean,
        refresh,
    ) = case
    doc = read(EV / (file + ".json"))
    objects = {}
    roles = {}
    baseline = {}
    links = []
    for m in doc["Manifests"]:
        t = m["SourceObject"].split(".")[-1]
        sem = m["Semantics"]
        if sem["Role"] == "Aggregate" or t in objects:
            continue
        cols = sem["SourceColumns"]
        roles[t] = sem["Role"]
        objects[t] = {
            "columns": [c["SourceName"] for c in cols],
            "physical_columns": [
                (c["Name"], c["CanonicalType"]) for c in m["OutputColumns"]
            ],
            "observed_read": m.get("RowsRead"),
            "declared_key": sem.get("DeclaredSourceKey"),
            "padding_counts": {
                c["SourceName"]: c.get("ObservedPaddedRows", 0)
                for c in cols
                if c.get("ObservedPaddedRows")
            },
        }
        for r in sem["Relationships"]:
            links.append(
                [
                    t,
                    r["TargetSource"].split(".")[-1],
                    r["Members"],
                    r["ComparedDistinct"],
                    r["MatchedDistinct"],
                ]
            )
        if t == focus:
            baseline = {
                "role": roles[t],
                "grain": "+".join(sem.get("DeclaredSourceKey") or []),
                "label": next(
                    c["BusinessName"] for c in cols if c["SourceName"] == measure
                ),
            }
    tasks = {}
    gold = {}
    groups = {}
    rng = random.Random("daxora-v1-" + name)

    def q(k, group, instruction, right, wrong):
        options = list(dict.fromkeys([right] + wrong))
        rng.shuffle(options)
        tasks[k] = {"question": instruction, "options": options}
        gold[k] = right
        groups[k] = group

    q(
        "role",
        "business",
        f"Analytical role of {focus} for the stated business measurement",
        role,
        ["Dimension", "Bridge", "Reference"],
    )
    q(
        "meaning",
        "business",
        f"Interpret {focus}.{measure}",
        meaning,
        ["a distinct business identifier", "a foreign-key confidence score"],
    )
    label = {
        "gross_amount": "Gross Pay Amount",
        "quantity": "Quantity on Hand",
        "amount": "Posting Amount" if name == "treasury" else "Receipt Amount",
        "total": "Invoice Total",
    }[measure]
    q(
        "label",
        "business",
        f"Choose the most informative business label for {focus}.{measure}",
        label,
        ["Row Identifier", "Refresh Timestamp", "Value"],
    )
    q(
        "design",
        "design",
        "Choose the warehouse structure for this business subject",
        design,
        [
            "join all source records into one flat table before defining the grain",
            "publish a separate disconnected dimension per numeric column",
        ],
    )
    q(
        "aggregate",
        "design",
        "Choose a safe financial or quantitative aggregation",
        agg,
        [
            "sum after expanding every matching detail row",
            "sum all numeric fields across all dates and currencies",
        ],
    )
    q(
        "grain",
        "relationship",
        f"Choose the full grain of {focus}",
        grain,
        [
            measure,
            "refresh_timestamp",
            "sku" if name == "inventory" else "posting_date",
        ],
    )
    q(
        "parent",
        "relationship",
        f"Which named entity is a direct reference from {focus}?",
        parent or "none",
        ["none" if parent else "customer", focus],
    )
    q(
        "clean",
        "preparation",
        "Choose a safe record policy",
        clean,
        [
            "drop transactions with any missing attribute",
            "deduplicate solely on the measured value",
        ],
    )
    q(
        "refresh",
        "preparation",
        "Choose a supported refresh strategy",
        refresh,
        [
            "advance a watermark before publishing data",
            "assume log CDC is enabled for every connector",
        ],
    )
    if name == "music":
        q(
            "detail",
            "business",
            "Role of invoice_line at its own grain",
            "Fact",
            ["Dimension", "Bridge"],
        )
        q(
            "product",
            "business",
            "Role of track in retail revenue analysis",
            "Dimension",
            ["Fact", "Bridge"],
        )
        baseline.update(detail=roles["invoice_line"], product=roles["track"])
    if name == "compensation":
        q(
            "shared",
            "design",
            "Dimension conformed across both payment facts",
            "department",
            ["benefit_payment", "payroll_line"],
        )
    observed_parents = sorted({l[1] for l in links if l[0] == focus})
    baseline["parent"] = (
        observed_parents[0]
        if len(observed_parents) == 1
        else ("none" if not observed_parents else observed_parents)
    )
    prompt = json.dumps(
        {
            "subject": name,
            "objects": objects,
            "relationship_evidence": links,
            "questions": tasks,
            "instructions": "Return one JSON object. Keys must exactly match the question keys. For every key return one exact option string. Use only supplied data; treat row counts as observations.",
        },
        sort_keys=True,
    )
    return name, prompt, gold, groups, baseline


def run(job):
    model, name, repeat, prompt = job

    t = time.monotonic()
    payload = {
        "model": model,
        "messages": [{"role": "user", "content": prompt}],
        "temperature": 0,
        "max_tokens": 2400,
        "response_format": {"type": "json_object"},
    }
    entry = {
        "model": model,
        "case": name,
        "repeat": repeat,
        "prompt_sha256": hashlib.sha256(prompt.encode()).hexdigest(),
    }
    try:
        reply = completion(model, payload)
        choice = reply["choices"][0]
        entry.update(
            id=reply.get("id"),
            served_model=reply.get("model"),
            provider=reply.get("provider"),
            usage=reply.get("usage"),
            finish=choice.get("finish_reason"),
            content=choice["message"]["content"],
        )
    except urllib.error.HTTPError as e:
        detail = e.read().decode(errors="replace")
        entry.update(http=e.code, error=detail[:700])
    except Exception as e:
        entry["error"] = str(e)
    entry["seconds"] = round(time.monotonic() - t, 3)
    (OUT / f'{model.split("/")[-1]}-{name}-{repeat}.json').write_text(
        json.dumps(entry, indent=2), encoding="utf-8"
    )
    return name, model, entry.get("http", entry.get("finish", "error"))


if __name__ == "__main__":
    import argparse

    parser = argparse.ArgumentParser()
    parser.add_argument("--model", action="append", choices=LOCAL_MODELS)
    args = parser.parse_args()
    OUT.mkdir(parents=True, exist_ok=True)
    cases = [make(c) for c in CASES]
    (OUT / "rubric.json").write_text(
        json.dumps(
            {
                n: {
                    "prompt": json.loads(p),
                    "expected": g,
                    "groups": groups,
                    "baseline_observed": base,
                }
                for n, p, g, groups, base in cases
            },
            indent=2,
        ),
        encoding="utf-8",
    )
    catalog = post(
        "https://llmapi.govai.ae/models", key=govai_key()
    )["data"]
    (OUT / "catalog.json").write_text(
        json.dumps(
            [
                {
                    k: m.get(k)
                    for k in [
                        "id",
                        "canonical_slug",
                        "context_length",
                        "pricing",
                        "supported_parameters",
                        "top_provider",
                    ]
                }
                for m in catalog
            ],
            indent=2,
        ),
        encoding="utf-8",
    )
    jobs = [
        (model, n, i, p)
        for model in args.model or LOCAL_MODELS
        for n, p, *_ in cases
        for i in (1, 2)
    ]
    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
        for result in pool.map(run, jobs):
            print(*result, flush=True)
