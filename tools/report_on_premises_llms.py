"""Render the on-premises campaign from retained local gateway results."""
import json
from pathlib import Path
from reportlab.lib import colors
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import getSampleStyleSheet
from reportlab.platypus import SimpleDocTemplate, Paragraph, Spacer, Table, TableStyle, PageBreak

reports = Path(__file__).resolve().parents[1] / "reports"
root = reports / "evidence/on-premises"
styles = getSampleStyleSheet()
story = []


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def prose(text, style="BodyText"):
    story.extend([Paragraph(text, styles[style]), Spacer(1, 5)])


def table(rows):
    t = Table(rows, repeatRows=1, hAlign="LEFT")
    t.setStyle(TableStyle([("BACKGROUND",(0,0),(-1,0),colors.HexColor("#184951")),
        ("TEXTCOLOR",(0,0),(-1,0),colors.white),("FONTSIZE",(0,0),(-1,-1),8.5),
        ("ROWBACKGROUNDS",(0,1),(-1,-1),[colors.white,colors.HexColor("#edf3f2")])]))
    story.extend([t,Spacer(1,8)])


scores = read(root/"govai/off/scores.json")
thinking = read(root/"govai/on/scores.json")
primary = "deepseek-v4.1-flash"
prose("GovAI warehouse model selection", "Title")
prose("Daxora ETL | Engineering and validation | 15 December 2026")
prose("Decision", "Heading2")
prose("Use deepseek-v4.1-flash at the authorized GovAI endpoint for warehouse recommendations. It achieved 97.22% on both free-response groups and matched all 24 quantitative checks across six databases, with zero critical recommendations. The application retains deterministic validation and administrator model selection. No automatic LLM fallback is enabled.")
prose("Configuration and discovery", "Heading2")
prose("The Windows user variables ReportStudio__Ai__Endpoint, ReportStudio__Ai__ApiKey and ReportStudio__Ai__Model successfully authenticated to https://llmapi.govai.ae/chat/completions. The general model is qwen4-35b-a3b. Both catalog paths returned HTTP 200 and listed 40 deployment IDs. Earlier HTTP 401 responses came from the saved Daxora credential. No key is included in this report.")
prose("Production transport permits only the GovAI HTTPS origin for model requests, embeddings, health checks and agent jobs. It disables redirects, proxy forwarding and external fallback. No external LLM services were used in this correction. The deployment IDs below were requested directly; immutable weight revisions and internal routing are unavailable.")
prose("Scores with thinking requested off", "Heading2")
rows=[["GovAI deployment ID","Screen %","Holdout %","Expansion %","Critical*","Invalid JSON*"]]
for m,v in scores.items():
    h,e=v["holdout"],v["expansion"]
    rows.append([m,v["screen"]["weighted"],h["weighted"],e["weighted"],len(h["critical"])+len(e["critical"]),h["json_failures"]+e["json_failures"]])
table(rows)
prose("* Across both free-response groups. A missing answer earns no correctness credit. Critical and invalid JSON counts can differ. No passing result is inferred from an unavailable answer.")
story.append(PageBreak())
prose("Accuracy, reasoning and resource use","Title")
prose("Five recognition fixtures and six free-response databases were each evaluated twice. SQLite executed model-generated read-only queries against original and changed data. The scoring weights were 25% business semantics, 25% design, 20% relationships and grain, 15% preparation, 10% structure and 5% consistency.")
rows=[["Winner group"]+list(scores[primary]["holdout"]["scores"])]
for phase in ["holdout","expansion"]:
    rows.append([phase]+list(scores[primary][phase]["scores"].values()))
table(rows)
prose("The current environment default scored 94.17% and 88.61% on the two held-out groups. The selected warehouse model improved these by 3.05 and 8.61 percentage points. This comparison applies to these fixtures. The two models use the same on-premises gateway.")
rows=[["Deployment / thinking flag","Median s (holdout)","Input tokens*","Output tokens*","Holdout %","Expansion %"]]
for mode,group in [("off",scores),("on",thinking)]:
    for m,v in group.items():
        rows.append([m+" / "+mode,v["holdout"]["median_sec"],sum(x["tokens_and_usd"]["prompt_tokens"] for x in v.values()),sum(x["tokens_and_usd"]["completion_tokens"] for x in v.values()),v["holdout"]["weighted"],v["expansion"]["weighted"]])
table(rows)
prose("* Across all three phases for each setting. Token counts include only reported usage. The gateway accepted the thinking flag; internal reasoning activation was not independently observable. Kimi answered the short availability probe, but an HTTP success alone did not establish valid free-response JSON.")
prose("Earlier local DGX comparison","Heading2")
prose("Qwen/Qwen3.8-27B-FP8 on DGX improved from 72.64% to 91.39% on holdout and from 79.45% to 86.11% on expansion with revised instructions and thinking requested off. Two critical expansion responses remained. DGX is excluded from application routing.")
story.append(PageBreak())
prose("Execution evidence and limits","Title")
prose("Primary SQL reconciliation","Heading2")
rows=[["Case","Actual / counterfactual","Repetitions matching"]]
for phase in ["holdout","expansion"]:
    obs=scores[primary][phase]["observations"]
    for case in sorted(set(x["case"] for x in obs)):
        matches=[x for x in obs if x["case"]==case]
        rows.append([case,str(matches[0]["financial_results"]),sum("financial" not in x["failed"] for x in matches)])
table(rows)
prose("Application verification","Heading2")
for m in ["qwen4-35b-a3b",primary]:
    files=sorted((root/"govai/native").glob("analyzer-"+m+"-*.json"))
    prose(m+": "+str(len(files))+" retained native Daxora analyzer results using PostgreSQL source fixtures. Native outputs and direct gateway scoring are archived separately.")
prose("The general model follows the three environment variables. The release seeds the verified warehouse profile on managed startup, stores its credential through existing encryption and preserves subsequent administrator selections. Deployment to the installed Windows service and testing across customer data were outside the observed runs.")
prose("Catalog scope","Heading2")
prose(", ".join(read(root/"govai-catalog.json"))+".")
prose("Other catalog entries include speech, OCR, embeddings and rerankers. Eight language deployments received identical screening and warehouse tasks. Larger schemas, production concurrency, historical load reconciliation and a fresh blind test remain separate acceptance work. No service fee or hardware cost was inferred from token counts.")
SimpleDocTemplate(str(reports/"Daxora_On_Premises_LLM_Validation.pdf"),pagesize=A4,leftMargin=36,rightMargin=36,topMargin=34,bottomMargin=32).build(story)
