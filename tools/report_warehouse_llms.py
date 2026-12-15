"""Render the verified model selection section and append it to the prior Daxora report."""

import json, statistics, zipfile
from pathlib import Path
from xml.sax.saxutils import escape
from pypdf import PdfReader, PdfWriter
from reportlab.lib import colors
from reportlab.lib.pagesizes import A4
from reportlab.lib.units import mm
from reportlab.lib.styles import getSampleStyleSheet, ParagraphStyle
from reportlab.platypus import (
    SimpleDocTemplate,
    Paragraph,
    Spacer,
    Table,
    TableStyle,
    PageBreak,
)
from benchmark_warehouse_llms import ROOT, EV, MODELS, read

OUT = EV / "llm-comparison"  # Immutable prior campaign. No network access.
reports = ROOT / "reports"
scores = read(OUT / "scores.json")
catalog = {m["id"]: m for m in read(OUT / "catalog.json")}
for entry in read(OUT / "dgx-catalog.json"):
    catalog[entry["id"]] = dict(entry, context_length=entry["max_model_len"], canonical_slug="unreported")
winner = "anthropic/claude-sonnet-5.5"
styles = getSampleStyleSheet()
styles.add(
    ParagraphStyle(
        name="B",
        fontName="Helvetica",
        fontSize=10,
        leading=14,
        spaceAfter=7,
        textColor=colors.HexColor("#153a43"),
    )
)
styles.add(ParagraphStyle(name="C", fontName="Helvetica", fontSize=8.1, leading=10.4))
styles.add(
    ParagraphStyle(
        name="W",
        fontName="Helvetica-Bold",
        textColor=colors.white,
        fontSize=8,
        leading=10,
    )
)
story = []


def p(t):
    story.append(Paragraph(escape(str(t)), styles["B"]))


def h(t):
    story.append(Paragraph(escape(t), styles["Heading1"]))


def sub(t):
    story.append(Paragraph(escape(t), styles["Heading2"]))


def page():
    story.append(PageBreak())


def tb(rows, widths):
    tab = Table(
        [
            [
                Paragraph(escape(str(cell)), styles["W" if i == 0 else "C"])
                for cell in row
            ]
            for i, row in enumerate(rows)
        ],
        colWidths=[v * mm for v in widths],
        repeatRows=1,
        hAlign="LEFT",
    )
    tab.setStyle(
        TableStyle(
            [
                ("BACKGROUND", (0, 0), (-1, 0), colors.HexColor("#174954")),
                (
                    "ROWBACKGROUNDS",
                    (0, 1),
                    (-1, -1),
                    [colors.white, colors.HexColor("#eaf2f3")],
                ),
                ("VALIGN", (0, 0), (-1, -1), "TOP"),
                ("TOPPADDING", (0, 0), (-1, -1), 5),
                ("BOTTOMPADDING", (0, 0), (-1, -1), 5),
            ]
        )
    )
    story.extend([tab, Spacer(1, 8)])


def footer(c, d):
    c.setFillColor(colors.HexColor("#174954"))
    c.rect(0, A4[1] - 7, A4[0], 7, fill=1, stroke=0)
    c.setFont("Helvetica", 8)
    c.drawString(
        18 * mm,
        12 * mm,
        "DAXORA ETL     /     LIVE MODEL EVALUATION     /     15 DECEMBER 2026",
    )
    c.drawRightString(192 * mm, 12 * mm, str(d.page))


def short(m):
    return m.split("/")[-1]


def pct(x):
    return f"{x:.2f}"


def ph(m, mode):
    return scores[m].get(mode, {})


def logs(m):
    return [
        json.loads(f.read_text(encoding="utf-8-sig"))
        for f in OUT.glob("*.json")
        if f.name.startswith(short(m) + "-")
        or f.name.startswith("holdout-" + short(m) + "-")
    ]


def liveapp():
    return [read(f)["summary"] for f in sorted(OUT.glob("application-*.json"))]


n = sum(v["calls"] for m in scores.values() for v in m.values())
totalcost = sum(
    v["tokens_and_usd"]["cost"] for m in scores.values() for v in m.values()
)
h("Live LLM evaluation and model selection")
p("Daxora ETL engineering addendum | 15 December 2026")
sub("Decision")
p(
    f"Recommend {winner} for warehouse interpretation on an authorized OpenRouter connection. It scored {pct(ph(winner,'holdout')['weighted'])}% on the first three free-response databases and {pct(ph(winner,'expansion')['weighted'])}% on three additional databases. All 24 quantitative comparisons matched (12 expected totals, each tested twice). Both groups met the 90% target."
)
p(
    f"{len(MODELS)} model IDs completed live comparisons. The scoring harness made {n} requests across a five-dataset screen and two free-response rounds. OpenRouter reported USD {totalcost:.4f} for 186 requests. DGX returned no price for its 22 requests. The application tests are separate and overlap the same models."
)
p(
    "The application supports an administrator-selected warehouse connection. The verified primary was configured and run against isolated synthetic databases through the actual application. The installed enterprise default uses GovAI. Its authenticated catalog and completion probes returned HTTP 401. Approval for enterprise data on the other endpoint is outstanding."
)
p(
    "An additional standalone service bootstrap was blocked by the host approval policy. The verified integration ran using Daxora application services and isolated persisted settings. No second general-purpose warehouse model cleared the same critical-failure gate. The fallback is deterministic evidence and human approval. DeepSeek is independently verified for guided-intent parsing on the tested Oracle cases. An outage does not trigger an automatic transfer to another provider."
)
tb(
    [
        ["Result", "Evidence"],
        [
            "Data correctness",
            "Executable SQL was checked on original and changed inputs. Credits, repeated amounts, missing references and snapshot dates were preserved in the selected model’s checks.",
        ],
        [
            "Residual errors",
            "The selected model missed the royalty multiple-fact design on both runs. Two freight labels missed the predefined naming test.",
        ],
        [
            "Scope",
            "Small synthetic fixtures, public music-store metadata and two runs per case. Production accuracy and the reliability of the named provider over time remain open.",
        ],
    ],
    [42, 132],
)
page()
h("Discovery and exact model identities")
p(
    "The authenticated OpenRouter user catalog provided model identifiers, canonical revision slugs, advertised context and provider capabilities. Successful completion receipts prove inference access for nine OpenRouter candidates and one DGX candidate. Individual server builds and immutable weights were not disclosed."
)
tb(
    [
        [
            "Requested API ID",
            "Catalog revision suffix",
            "Context tokens",
            "Reasoning control advertised",
        ]
    ]
    + [
        [
            m,
            catalog[m].get("canonical_slug", m).rsplit("-", 1)[-1],
            f"{catalog[m]['context_length']:,}",
            (
                "Yes"
                if "reasoning" in catalog[m].get("supported_parameters", [])
                else "Unreported"
            ),
        ]
        for m in MODELS
    ],
    [73, 34, 33, 34],
)
p(
    "Synchronous OpenAI-compatible chat was used with temperature 0 and JSON object mode. Reasoning effort was left at each provider’s default. Reasoning token counts are present when reported. No low, medium or high effort mode was separately verified. The catalog and endpoint-capabilities files retain full canonical slugs, provider-specific limits and pricing."
)
p(
    "Daxora’s saved model is qwen3-235b-fp16 at https://llmapi.govai.ae/chat/completions. The saved Daxora credential was used only on its configured HTTPS host. Model discovery and a harmless authenticated completion both returned HTTP 401. DGX served Qwen/Qwen3.8-27B-FP8 anonymously over HTTP. Its HTTPS probe failed. No credentials or enterprise records were sent to DGX. Only synthetic or public schema evidence was used for the external benchmark."
)
page()
h("Design and scoring protocol")
tb(
    [
        ["Phase", "Inputs and independent evidence"],
        [
            "Screen - five databases",
            "Compensation, inventory, treasury, purchasing and digital music. Catalog and measured relationship evidence came from retained source-to-destination runs. The multiple-choice screen measures recognition; distractors make this the easier task.",
        ],
        [
            "Held out - three databases",
            "Royalty statements and allocations, reservoir snapshots and claims settlements. Independently written business definitions and SQL fixtures fixed the expected results before the calls. No raw sample records or answers were in the prompt.",
        ],
        [
            "Expansion - three databases",
            "Freight line charges, benefit entitlements and fleet capacity. Eight candidates received both expansion repetitions. These cases remain separate from initial selection.",
        ],
        [
            "Native application",
            "Real PostgreSQL discovery, profiling and warehouse advisor; governed live gateway; optional stored recommendation. The separate Oracle guided planner exercised bilingual requests, bounded references and approval.",
        ],
    ],
    [48, 126],
)
p(
    "The requested weights apply to business semantics (25%), warehouse design (25%), relationships and grain (20%), preparation (15%), structured reliability (10%) and consistency (5%). Each category averages its individual checks. The weighted score is the sum of the six category percentages multiplied by their weights. The six hold-out databases have equal representation per round."
)
p(
    "Each case ran twice per model on the same prompt hash. The hold-out JSON contract checked field names and value types. Consistency compared normalized structured decisions and executed totals, allowing harmless changes in SQL wording. Friendly names were evaluated using disclosed semantic keywords. Unusable responses received zero on unanswered checks. An incorrect scalar result, destructive deduplication or a general snapshot rollup unsafe across time blocked promotion."
)
p(
    "SQLite executed model SQL inside memory-only copies using an authorizer, restricted functions and a time limit. The queries were never executed against an enterprise database. The grader was corrected to permit legitimate window functions and LIKE; all saved responses were rescored without reissuing inference calls."
)
page()
h("Weighted scores and promotion gates")
rows = [
    [
        "Model",
        "Screen %",
        "Held out %",
        "Expansion %",
        "Critical runs H / E",
        "Invalid JSON H / E",
    ]
]
for m in MODELS:
    a = ph(m, "holdout")
    b = ph(m, "expansion")
    rows.append(
        [
            short(m),
            pct(ph(m, "screen")["weighted"]),
            pct(a["weighted"]),
            pct(b["weighted"]) if b else "-",
            f"{len(a['critical'])} / {len(b['critical']) if b else '-'}",
            f"{a['json_failures']} / {b['json_failures'] if b else '-'}",
        ]
    )
tb(rows, [55, 21, 23, 24, 26, 25])
p(
    "H and E denote the two free-response rounds, six responses per round and model. A critical run can have multiple reasons. A dash means the expansion was not run. A syntactically valid answer can still fail the required schema. Critical gate counts are separate from the weighted score."
)
sub("Held-out accuracy by category (%)")
rows = [
    ["Model", "Business", "Design", "Relations / grain", "Prep", "JSON", "Consistency"]
]
for m in MODELS:
    v = ph(m, "holdout")["scores"]
    rows.append(
        [short(m)]
        + [
            f"{v[k]:.1f}"
            for k in [
                "business",
                "design",
                "relationship",
                "preparation",
                "structured",
                "consistency",
            ]
        ]
    )
tb(rows, [52, 23, 19, 26, 15, 15, 24])
page()
h("Expected versus observed outcomes")
rows = [
    ["Database and measure", "Original / changed expected", "Primary actual, twice"]
]
for name, title, expected in [
    ("royalty", "Recognized royalties (cents)", "1,800 / 1,700"),
    ("reservoir", "Closing volume (litres)", "150 / 170"),
    ("claims", "Signed settlements (cents)", "2,200 / 3,450"),
    ("freight", "Extended freight charge (cents)", "310 / 450"),
    ("benefits", "Benefit entitlement (cents)", "1,300 / 2,000"),
    ("fleet", "Seats on reporting date", "220 / 270"),
]:
    v = ph(
        winner, "holdout" if name in ("royalty", "reservoir", "claims") else "expansion"
    )
    actual = [r["financial_results"] for r in v["observations"] if r["case"] == name]
    rows.append(
        [
            title,
            expected,
            "; ".join(" / ".join(str(x) for x in pair) for pair in actual),
        ]
    )
tb(rows, [66, 47, 61])
p(
    "Qwen 4 Max returned 950 and 2,200 cents for claims where the independent totals were 2,200 and 3,450. The lost 1,250 cents would change the published measure. Two DeepSeek claims runs exhausted the completion budget without a usable answer. Both are visible in the response evidence."
)
p(
    "Claude Opus 5.5 returned the correct filtered fleet totals but proposed an unrestricted sum for the snapshot field. That recommendation would overcount seats across days. The generic metadata recommendation and the scoped SQL query were scored independently. The selected Sonnet model correctly separated these cases."
)
p(
    "The royalty screen and held-out tests distinguish two separate accounting grains. Even when a model computes header revenue correctly, its warehouse-style recommendation may still omit the allocation fact. Correct SQL on a single report does not certify a complete constellation."
)
page()
h("Deterministic baseline and application integration")
targets = {"royalty": "statement", "reservoir": "level", "claims": "settlement"}
rows = [
    [
        "Fact under evaluation",
        "Daxora deterministic",
        "Original live advisor",
        "Integrated primary",
    ]
]
for case, t in targets.items():
    before = read(OUT / f"analyzer-claude-sonnet-5.5-{case}.json")
    f = OUT / "final" / f"analyzer-claude-sonnet-5.5-{case}.json"
    after = (
        read(f)
        if f.exists()
        else read(OUT / "integrated" / f"analyzer-claude-sonnet-5.5-{case}.json")
    )
    ident = case + "." + t
    br = next(x["Role"] for x in before["Baseline"] if x["ObjectPath"] == ident)

    def role(obj):
        return next(
            (x["Role"] for x in obj["Analysis"]["Tables"] if x["Object"] == ident),
            "Missing",
        )

    rows.append([ident, br, role(before), role(after)])
tb(rows, [52, 41, 40, 41])
base = sum(r[1] == "Fact" for r in rows[1:])
chosen = sum(r[3] == "Fact" for r in rows[1:])
p(
    f"On these three labeled facts, classification improved from {base}/3 to {chosen}/3 ({(chosen-base)/3*100:.1f} percentage points). The deterministic engine also produced physical keys and grain. It does not emit all nine benchmark response fields, so a comparable weighted baseline or an overall percentage-point improvement cannot be inferred."
)
p(
    "The integrated package now carries the user’s business objective, declared primary keys and ordered relationship members. Sensitive columns omit numeric means along with sample and range values. Recommendations go through Daxora’s existing validated model catalog. Scoped or missing aggregate applicability is withheld from new measure defaults. Existing protected identifiers and non-additive measures are preserved when applying suggestions."
)
p(
    "Administrators can select a named connection specifically for warehouse recommendations. The provider and protected credential are resolved through Daxora’s existing endpoint resolver. The default remains available for legacy settings. The selected profile cannot be deleted until another connection is chosen. No extra model call or automatic cross-provider retry was added."
)
sub("Executed Oracle guided-planner regression")
rows = [
    [
        "Model",
        "Cases",
        "Validated",
        "Tables",
        "Grain",
        "Invented rejected",
        "Median sec",
    ]
]
for j in liveapp():
    rows.append(
        [
            short(j["model"]),
            j["cases"],
            j["validated_plans"],
            j["tables"],
            j["grain"],
            j["invented_rejected"],
            j["median_seconds"],
        ]
    )
tb(rows, [51, 13, 21, 16, 14, 33, 26])
p(
    "These counts are application regressions, separate from free-response scoring. The evidence preserves case-level output, token totals and approval results."
)
page()
h("Latency, tokens and reported cost")
rows = [["Model", "Calls", "Median sec", "Input tokens", "Output tokens", "USD"]]
for m in MODELS:
    rr = logs(m)
    u = [r.get("usage") or {} for r in rr]
    rows.append(
        [
            short(m),
            len(rr),
            f"{statistics.median(r['seconds'] for r in rr):.2f}",
            f"{sum(x.get('prompt_tokens',0) for x in u):,}",
            f"{sum(x.get('completion_tokens',0) for x in u):,}",
            f"{sum(x.get('cost') or 0 for x in u):.4f}" if any(x.get("cost") is not None for x in u) else "Unreported",
        ]
    )
tb(rows, [56, 15, 23, 29, 29, 22])
p(
    "The table combines screening, initial hold-out and expansion calls per candidate. Costs use gateway-reported USD, including any provider caching adjustment. They are usage estimates rather than an invoice. Guided and native analyzer calls are excluded from these dollars. Guided token counts are preserved in application-*.json; the native analysis contract reports duration and validated suggestions without a per-request charge."
)
sub("Auditable execution evidence")
r = read(OUT / "holdout-claude-sonnet-5.5-claims-1.json")
p(
    f"Primary claims request {r.get('id')} was served by {r.get('provider')} in {r['seconds']} seconds. Model ID returned: {r.get('served_model')}. The saved request SHA-256 binds the same prompt to all candidates. Records contain outputs, usage, elapsed seconds, SQL results and errors. Credentials are excluded."
)
p(
    "The evidence archive includes the scoring and fixture scripts, catalog snapshots, full prompts and expected outcomes, individual gateway receipts, application results and release verification. Repeating a live call can produce a different result even at temperature zero."
)
release = OUT / "release-verification.txt"
if release.exists():
    p(release.read_text(encoding="utf-8-sig").strip())
pdf = reports / "Daxora_Live_LLM_Comparison.pdf"
SimpleDocTemplate(
    str(pdf),
    pagesize=A4,
    leftMargin=18 * mm,
    rightMargin=18 * mm,
    topMargin=16 * mm,
    bottomMargin=18 * mm,
    title="Daxora ETL | Live LLM evaluation and selection",
).build(story, onFirstPage=footer, onLaterPages=footer)
writer = PdfWriter()
old = reports / "Daxora_ETL_3Hour_Intelligent_Backend_Development_Report.pdf"
writer.append(old, outline_item="Backend engineering and validation")
writer.append(pdf, outline_item="Live LLM comparison and model selection")
writer.write(reports / "Daxora_ETL_Engineering_Report_with_Live_LLM_Comparison.pdf")
print(f"{len(PdfReader(pdf).pages)} comparison pages")
