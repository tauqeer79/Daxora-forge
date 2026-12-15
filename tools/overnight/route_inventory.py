"""Rebuild migration inventory from the original route declarations and SPA dispatch table."""
import csv
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
EVIDENCE = ROOT / "reports/evidence/overnight"
INITIAL = ROOT / "reports/evidence/phase5/screen-inventory.csv"
FRONTEND = ROOT / "frontend/src/screenRoutes.json"

def route_template(route):
    return re.sub(r"\{\w+:guid\}", ":id", route, flags=re.IGNORECASE).rstrip("/") or "/"

def main():
    routes = set(json.loads(FRONTEND.read_text(encoding="utf-8-sig")))
    with INITIAL.open(encoding="utf-8-sig", newline="") as f:
        baseline = list(csv.DictReader(f))
    checks_path = EVIDENCE / "route-verification.json"
    checks = json.loads(checks_path.read_text(encoding="utf-8-sig")) if checks_path.exists() else {}
    checks = {route_template(k): v for k, v in checks.items()}
    for owner in ("analytics", "designers", "operations"):
        path = EVIDENCE / owner / "route-status.json"
        if path.exists():
            values = json.loads(path.read_text(encoding="utf-8-sig"))
            checks.update({route_template(k): v for k, v in values.items()})
    records = []
    for original in baseline:
        path = original["Route"]
        wired = route_template(path) in routes
        evidence = checks.get(route_template(path), {})
        records.append({
            "route": path, "page": original["Page"],
            "previous": "React content in Blazor layout" if original["ContentRenderer"]=="React" else "Not migrated",
            "react_route_registered": wired,
            "status": evidence.get("status", "React rendering implemented" if wired else "Not migrated"),
            "evidence": evidence.get("evidence",""),
            "remaining": evidence.get("remaining","Page actions and parity unverified." if wired else "Original Blazor page remains active."),
        })
    with (EVIDENCE / "route-inventory.csv").open("w", encoding="utf-8-sig", newline="") as out:
        writer = csv.DictWriter(out, fieldnames=records[0]); writer.writeheader(); writer.writerows(records)
    print(f"{sum(r['react_route_registered'] for r in records)} of {len(records)} original route templates registered")

if __name__=="__main__":
    main()
