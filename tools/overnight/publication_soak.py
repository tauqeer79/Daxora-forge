"""Long-running, read-only probe of an isolated published warehouse across application restarts."""
import argparse
import datetime as dt
import json
import os
import subprocess
import time
import urllib.error
import urllib.request
from pathlib import Path
from urllib.parse import urlsplit

def probe(args, receipt, cookies):
    started = time.monotonic()
    uri = args.base + "/api/warehouse/v1/publications/" + receipt["publicationId"]
    request = urllib.request.Request(uri, headers={"Accept": "application/json", "Cookie": cookies})
    with urllib.request.urlopen(request, timeout=15) as response:
        published = json.load(response)
    if published["publicationId"] != receipt["publicationId"]:
        raise ValueError("The publication identifier changed")
    table = published["tables"][0]
    cols = {c["sources"][0].split(".")[-1]: c["name"] for c in table["outputColumns"]}
    def ident(s): return '"' + s.replace('"', '""') + '"'
    target = ident(table["destinationSchema"]) + "." + ident(table["destinationTable"])
    query = f'SELECT count(*), count(distinct {ident(cols["Lot"])}), sum({ident(cols["Kg"])}), sum({ident(cols["Amount"])}), min({ident(cols["Currency"])}), max({ident(cols["Currency"])}) FROM {target}'
    res = subprocess.run([args.psql, "-XAtq", "-v", "ON_ERROR_STOP=1", "-c", query], capture_output=True, timeout=15)
    if res.returncode: raise RuntimeError("PostgreSQL reconciliation could not run")
    fields = res.stdout.decode().strip().split("|")
    from decimal import Decimal
    assert tuple(map(Decimal, fields[:4])) == (2,2,21,33) and fields[4:]==["USD","USD"]
    return {"verified":True, "milliseconds":round((time.monotonic()-started)*1000), "rows":2, "lots":2, "weightKg":21, "amountUSD":"33.00"}

def main():
    p=argparse.ArgumentParser()
    for name in ("base","receipt","state","output","psql","until"):
        p.add_argument("--"+name,required=True)
    args=p.parse_args()
    assert urlsplit(args.base).hostname=="127.0.0.1" and os.environ["PGDATABASE"].startswith("daxora_workflow_")
    receipt=json.loads(Path(args.receipt).read_text())
    assert receipt["tables"][0]["destinationSchema"].startswith("overnight_")
    state=json.loads(Path(args.state).read_text())
    cookies="; ".join(c["name"]+"="+c["value"] for c in state["cookies"] if c["domain"]=="127.0.0.1")
    deadline=dt.datetime.fromisoformat(args.until)
    while True:
        now=dt.datetime.now(dt.timezone.utc)
        try: result=probe(args,receipt,cookies)
        except Exception as error: result={"verified":False,"error":type(error).__name__}
        with Path(args.output).open("a",encoding="utf-8") as f: f.write(json.dumps({"utc":now.isoformat(),**result})+"\n")
        remaining=(deadline-now).total_seconds()
        if remaining<=0: break
        time.sleep(min(900,remaining))
if __name__=="__main__": main()
