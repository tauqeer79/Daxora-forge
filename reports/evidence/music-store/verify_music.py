"""Check the restored warehouse against Chinook's independently distributed SQLite artifact."""
import csv
import hashlib
import io
import json
import os
import sqlite3
import subprocess
from decimal import Decimal
from pathlib import Path

folder = Path(__file__).resolve().parent
source_path = Path(os.environ["DAXORA_CHINOOK_SQLITE"])
source = sqlite3.connect(source_path.as_uri() + "?mode=ro", uri=True)
database = os.environ["DAXORA_CHINOOK_RESTORE"]
plans = json.loads((folder/"pipelines.json").read_text(encoding="utf-8-sig"))
model = json.loads((folder/"publication.json").read_text(encoding="utf-8-sig"))

def quote(value):
    return '"' + value.replace('"','""') + '"'

def query(sql):
    raw = subprocess.check_output(["psql","-X","-q","--csv","-t","-v","ON_ERROR_STOP=1","-d",database,"-c",sql],encoding="utf-8")
    return list(csv.reader(io.StringIO(raw)))

def projection(entity, names):
    plan = next(p for p in plans if p["Source"]["ObjectPath"]=="public."+entity and p["WarehouseSemantics"]["Role"]!="Aggregate")
    columns = {c["SourceName"]:quote(c["TargetName"]) for c in plan["Columns"]}
    target = quote(model["Destination"]) + "." + quote(plan["Target"]["Table"])
    return query("SELECT "+",".join(columns[n] for n in names)+" FROM "+target+" ORDER BY 1")

expected = [(int(k),int(c),Decimal(str(v))) for k,c,v in source.execute("SELECT InvoiceId,CustomerId,Total FROM Invoice ORDER BY InvoiceId")]
actual = [(int(k),int(c),Decimal(v)) for k,c,v in projection("invoice",["invoice_id","customer_id","total"])]
assert expected == actual
expected_lines = [(int(k),int(i),int(t),Decimal(str(p)),int(q)) for k,i,t,p,q in source.execute("SELECT InvoiceLineId,InvoiceId,TrackId,UnitPrice,Quantity FROM InvoiceLine ORDER BY InvoiceLineId")]
actual_lines = [(int(k),int(i),int(t),Decimal(p),int(q)) for k,i,t,p,q in projection("invoice_line",["invoice_line_id","invoice_id","track_id","unit_price","quantity"])]
assert expected_lines == actual_lines
tables = [r[0] for r in source.execute("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'")]
counts = {t:source.execute("SELECT count(*) FROM "+quote(t)).fetchone()[0] for t in tables}
result = {"UpstreamCommit":"7f67772503d71ba90f19283c38e93923addb43fa","SQLiteSHA256":hashlib.sha256(source_path.read_bytes()).hexdigest(),"RestoredDatabase":database,"SourceCounts":counts,"SourceRows":sum(counts.values()),"VerifiedInvoices":len(actual),"VerifiedLines":len(actual_lines),"InvoiceTotal":str(sum(v for _,_,v in actual)),"LineTotal":str(sum(p*q for _,_,_,p,q in actual_lines))}
def normalize(name):
    return name.rsplit(".",1)[-1].replace("_","").lower()

expected_edges = {(normalize(t),normalize(fk[3]),normalize(fk[2]),normalize(fk[4]))
                  for t in tables for fk in source.execute("PRAGMA foreign_key_list("+quote(t)+")")}
observed_edges = {(normalize(m["SourceObject"]),normalize(member["Source"]),normalize(edge["TargetSource"]),normalize(member["Target"]))
                  for m in model["Manifests"] if m["Semantics"]["Role"] != "Aggregate"
                  for edge in m["Semantics"]["Relationships"] for member in edge["Members"]}
result["Relationships"] = {"Correct":len(expected_edges & observed_edges),
                           "Missing":sorted(expected_edges-observed_edges),"Unexpected":sorted(observed_edges-expected_edges)}
expected_roles = {"invoice":"Fact","invoice_line":"Fact","track":"Dimension","playlist_track":"Bridge"}
roles = {e["ObjectPath"].split(".")[-1]:e["Role"] for e in model["Design"]}
result["RoleChecks"] = [{"Entity":name,"Expected":role,"Actual":roles[name],"Passed":role==roles[name]} for name,role in expected_roles.items()]
(folder/"independent-reconciliation.json").write_text(json.dumps(result,indent=2),encoding="utf-8")
print(result["SourceRows"],result["VerifiedInvoices"],result["VerifiedLines"],result["InvoiceTotal"],result["LineTotal"])
