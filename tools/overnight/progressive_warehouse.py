"""Exercise discovery, atomic publication and changed-source re-publication on a loopback scratch database."""
import argparse
import json
import os
import re
import subprocess
import time
import uuid
from decimal import Decimal
from pathlib import Path
from urllib import request, error, parse

DOMAINS = {
    "maintenance": (["depot"], ["service_charge"]),
    "research": (["laboratory", "grant", "investigator", "sponsor"], ["disbursement"]),
    "transport": (["terminal", "carrier", "port", "vessel", "voyage", "region", "operator", "tariff"],
                  ["booking_charge", "handling_charge"]),
}

LARGE_DOMAINS = {'marine_premium': ['port_authority', 'underwriter', 'vessel_class', 'policy_term'], 'clinic_invoice': ['specialty', 'care_team', 'facility', 'payer'], 'mineral_sale': ['quarry', 'grade', 'assayer', 'offtaker'], 'tuition_payment': ['campus', 'course', 'cohort', 'scholarship'], 'venue_royalty': ['performer', 'venue', 'distributor', 'album'], 'lab_fee': ['analyte', 'instrument', 'lab_unit', 'assay'], 'power_rebate': ['utility', 'meter_class', 'tariff', 'service_zone'], 'courier_charge': ['carrier', 'delivery_hub', 'parcel_type', 'service_level'], 'harvest_payment': ['crop', 'farm', 'cooperative', 'quality_grade'], 'rail_booking': ['rail_line', 'station', 'fare_class', 'contract']}
DOMAINS["mixed50"] = ([d for children in LARGE_DOMAINS.values() for d in children],list(LARGE_DOMAINS))

def quote(s):
    return '"' + s.replace('"', '""') + '"'

class Database:
    def __init__(self, psql):
        if os.environ.get("PGHOST") not in ("127.0.0.1","localhost") or not re.fullmatch(r"daxora_workflow_[a-z0-9]+",os.environ.get("PGDATABASE","")):
            raise ValueError("A local, isolated Daxora workflow fixture database is required")
        self.psql = psql
    def sql(self, statement):
        return subprocess.run([self.psql,"-XAtq","-v","ON_ERROR_STOP=1"],input=statement,text=True,capture_output=True,check=True).stdout.strip()

class Workflow:
    def __init__(self, url, state):
        address=parse.urlsplit(url)
        if address.hostname not in ("localhost","127.0.0.1") or address.scheme!="http":raise ValueError("Loopback HTTP test host required")
        self.base=url.rstrip("/")+"/api/warehouse/v1"; self.headers={"Accept":"application/json","Content-Type":"application/json"}
        cookies=json.loads(state.read_text(encoding="utf-8-sig"))["cookies"]
        self.headers["Cookie"]="; ".join(c["name"]+"="+c["value"] for c in cookies if c["domain"].lstrip(".")==address.hostname)
        token=self.call("/session"); self.headers[token["headerName"]]=token["requestToken"]
    def call(self,path,data=None,method=None):
        req=request.Request(self.base+path, data=None if data is None else json.dumps(data).encode(),headers=self.headers,method=method)
        try:
            with request.urlopen(req,timeout=180) as resp:
                payload=resp.read();return json.loads(payload) if payload else None
        except error.HTTPError as e: raise RuntimeError(f"{path}: HTTP {e.code} {e.read(400).decode()}") from None
    def finish(self, job):
        deadline=time.monotonic()+1200
        while time.monotonic()<deadline:
            current=next(j for j in self.call("/jobs") if j["id"]==job["id"])
            if current["status"]=="Succeeded":return current
            if current["status"] not in ("Running","Queued"): raise ValueError(current["error"] or current["status"])
            time.sleep(1)
        raise TimeoutError("Durable job exceeded the fixture deadline")

def prepare(db, dims, facts, references, adjustments):
    for d in dims:
        db.sql(f"CREATE TABLE public.{quote(d)}(code integer PRIMARY KEY, description text NOT NULL); INSERT INTO public.{quote(d)} VALUES(11,'North'),(17,'South');")
    for f in facts:
        foreign=", ".join(f"{quote(d+'_ref')} integer NOT NULL REFERENCES public.{quote(d)}(code)" for d in references[f])
        refs=",".join("11" for d in references[f])
        posting=Decimal("19.25")+adjustments[f]
        db.sql(f"CREATE TABLE public.{quote(f)}(event_id integer PRIMARY KEY, {foreign}, settled_amount_usd numeric(16,2) NOT NULL); INSERT INTO public.{quote(f)} VALUES (100,{refs},{posting}),(101,{refs},{posting}),(102,{refs},-3.50);")

def reconcile(db, receipt, dims, facts, references, adjustments, changed):
    out=[]
    for table in receipt["tables"]:
        s=table["sourceObject"].split(".")[-1]; cols=table["outputColumns"]
        dest=quote(table["destinationSchema"])+"."+quote(table["destinationTable"])
        source="public."+quote(s); mapped={}; selected=[]
        for c in cols:
            if len(c["sources"])!=1:raise AssertionError("Unverified output expression")
            name=c["sources"][0].removeprefix("source.")
            mapped[name]=quote(c["name"]);expr=quote(name)
            if c["canonicalType"].startswith("String") and any("trim" in x.lower() for x in c["operations"]):expr="btrim("+expr+")"
            selected.append(expr)
        expected_columns=({"event_id","settled_amount_usd"}|{d+"_ref" for d in references[s]}) if s in facts else {"code","description"}
        assert set(mapped)==expected_columns,(s,expected_columns-set(mapped),set(mapped)-expected_columns)
        a="SELECT "+",".join(selected)+" FROM "+source
        b="SELECT "+",".join(quote(c["name"]) for c in cols)+" FROM "+dest
        missing,extra=map(int,db.sql(f"SELECT (SELECT count(*) FROM (({a}) EXCEPT ALL ({b})) dif),(SELECT count(*) FROM (({b}) EXCEPT ALL ({a})) dif)").split("|"))
        assert not missing and not extra, (s,missing,extra)
        count=int(db.sql("SELECT count(*) FROM "+dest))
        row={"source":s,"warehouse":table["destinationTable"],"rows":count,"missing":missing,"extra":extra,"role":table["semantics"]["role"],"mode":table["loadMode"]}
        if s in facts:
            expected=(Decimal("42.00") if changed else Decimal("35.00"))+2*adjustments[s]
            total,keys=db.sql(f"SELECT sum({mapped['settled_amount_usd']}),count(DISTINCT {mapped['event_id']}) FROM {dest}").split("|")
            assert Decimal(total)==expected and int(keys)==count==3,(s,total,keys,count)
            row.update(expectedTotal=str(expected),actualTotal=total,distinctBusinessKeys=int(keys))
        else:assert s in dims and count==2
        out.append(row)
    assert len(out)==len(dims)+len(facts)
    return out

def run(args):
    db=Database(args.psql); api=Workflow(args.url,args.state)
    dims,facts=DOMAINS[args.domain];token="v"+uuid.uuid4().hex[:7]+"_"
    dims=[token+d for d in dims];facts=[token+f for f in facts]; names=dims+facts
    references={f:([token+d for d in LARGE_DOMAINS[f[len(token):]]] if args.domain=="mixed50" else dims) for f in facts}
    adjustments={f:(Decimal(i) if args.domain=="mixed50" else Decimal(0)) for i,f in enumerate(facts)}
    namespace="wh_"+token.rstrip("_")
    evidence={"domain":args.domain,"testId":token,"sourceTables":names,"expectedEdges":sum(len(v) for v in references.values()),"initialFactTotal":"35.00","changedFactTotal":"42.00","expectedDimensionRows":2,"expectedFactRows":3,"stages":[]}
    args.output.mkdir(parents=True,exist_ok=True)
    def record(): (args.output/(args.domain+".json")).write_text(json.dumps(evidence,indent=2))
    evidence["factExpected"]={f:{"initial":str(Decimal("35.00")+2*adjustments[f]),"changed":str(Decimal("42.00")+2*adjustments[f])} for f in facts}
    record();prepare(db,dims,facts,references,adjustments);started=time.monotonic()
    conn=next(c for c in api.call("/connections") if c["id"]==args.connection)
    objects=[dict(connectionId=conn["id"],connectionName=conn["name"],path="public."+n) for n in names]
    j=api.finish(api.call("/discovery",dict(name=args.domain+" validation "+token,description="Financial settlements in USD. Preserve separately identified repeated postings and corrections.",objects=objects,reprofile=True,analyze=True,destination=args.connection,schema=namespace)))
    evidence["discoverySeconds"]=round(time.monotonic()-started,3)
    review=api.call("/models/"+j["modelId"]+"/review?"+parse.urlencode(dict(target=args.connection,schema=namespace,aggregates="false")));record()
    (args.output/(args.domain+"-review.json")).write_text(json.dumps(review,indent=2))
    job=api.call("/models/"+j["modelId"]+"/approval",dict(revision=review["revision"],target=args.connection,schema=namespace,aggregates=False))
    for step in ("initial","changed","repeat"):
        started=time.monotonic()
        if step=="changed":
            for f in facts:
                # Same row count after a correction, deletion of the negative posting, and insertion.
                refs=",".join("17" for d in references[f])
                corrected=Decimal("22.25")+adjustments[f]
                db.sql(f"BEGIN;UPDATE public.{quote(f)} SET settled_amount_usd={corrected} WHERE event_id=100;DELETE FROM public.{quote(f)} WHERE event_id=102;INSERT INTO public.{quote(f)} VALUES(104,{refs},0.50);COMMIT;")
        if step!="initial":job=api.call("/publications/"+job["id"]+"/refresh",{})
        complete=api.finish(job);receipt=api.call("/publications/"+complete["id"])
        (args.output/(args.domain+"-"+step+"-manifest.json")).write_text(json.dumps(receipt,indent=2))
        expected_edges={(f,d,d+"_ref","code") for f in facts for d in references[f]}
        actual_edges={(t["sourceObject"].split(".")[-1],r["targetSource"].split(".")[-1],c["source"],c["target"])
                      for t in receipt["tables"] for r in t["semantics"]["relationships"] for c in r["members"]}
        truth=len(expected_edges & actual_edges)
        evidence["relationships"]={"correct":truth,"missing":sorted(expected_edges-actual_edges),
            "incorrect":sorted(actual_edges-expected_edges),"precision":truth/max(1,len(actual_edges)),
            "recall":truth/len(expected_edges)}
        record()
        actual=reconcile(db,receipt,dims,facts,references,adjustments,step!="initial")
        evidence["stages"].append(dict(stage=step,publication=complete["id"],destinationSchema=namespace,seconds=round(time.monotonic()-started,3),tables=actual));record()
    print(args.domain, len(names), "tables, all three publications reconciled")

if __name__=="__main__":
    p=argparse.ArgumentParser()
    for n in ("url","connection","psql"):p.add_argument("--"+n,required=True)
    p.add_argument("--domain",required=True,choices=DOMAINS);p.add_argument("--state",type=Path,required=True);p.add_argument("--output",type=Path,required=True)
    run(p.parse_args())
