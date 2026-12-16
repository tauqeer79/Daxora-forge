"""Blind, independent specimen and specimen-cabinet accessions against the actual guided discovery API."""
import argparse
import json
import time
import uuid
from pathlib import Path
from progressive_warehouse import Database, Workflow, quote

p=argparse.ArgumentParser()
for arg in ("url","connection","psql"): p.add_argument("--"+arg, required=True)
for arg in ("state","output"): p.add_argument("--"+arg, required=True,type=Path)
p.add_argument("--additional-calendar",action="store_true")
args=p.parse_args()
w=Workflow(args.url,args.state)
db=Database(args.psql)
uid="con"+uuid.uuid4().hex[:7]
ledger, drawings, crates, transfers=[uid+"_"+part for part in ("cabinet_inventory","field_drawings","shipping_crates","accessions")]
def table(n): return "public."+quote(n)
members=[("label","accession_tag"),("sheet","folio"),("day_received","catalogued_on")]
def key(a,b,cols):return (a,b,tuple(sorted(tuple(x) for x in cols)))
gold={key(transfers,ledger,members),key(transfers,crates,[("shipping_label","tracking_ref")])}
declared=key(drawings,crates,[("box_ref","tracking_ref")])
args.output.mkdir(exist_ok=True,parents=True)
(args.output/"gold.json").write_text(json.dumps(dict(truth=sorted(gold),declared=declared,expectedSpecimens=360,expectedCrates=15,expectedCatalogKeys=30),indent=2))
db.sql(f"""CREATE TABLE {table(ledger)}(accession_tag text,folio int,catalogued_on date,coverage numeric(8,3),PRIMARY KEY(accession_tag,folio,catalogued_on));
 INSERT INTO {table(ledger)} SELECT 'MS-'||l,100+f,DATE '2023-07-19'+d,0.125*f FROM generate_series(1,3)l CROSS JOIN generate_series(1,5)f CROSS JOIN generate_series(1,2)d;
 CREATE TABLE {table(crates)}(tracking_ref text PRIMARY KEY,temperature numeric(9,3));INSERT INTO {table(crates)} SELECT 'TOTE-'||i,4.875+i FROM generate_series(1,15)i;
 CREATE TABLE {table(transfers)}(record_no bigint PRIMARY KEY,label text,sheet integer,day_received date,shipping_label text,weight_kg numeric(12,5));
 INSERT INTO {table(transfers)} SELECT 310000+i,'MS-'||(1+i%3),101+(i/3)%5,DATE '2023-07-20'+((i/15)%2),'TOTE-'||(1+i%15),2.12345 + i/1000.0 FROM generate_series(1,360)i;
 CREATE TABLE {table(drawings)}(sketch_key bigint PRIMARY KEY,box_ref text REFERENCES {table(crates)}(tracking_ref),surveyed_on date);
 INSERT INTO {table(drawings)} SELECT 420000+i,'TOTE-'||(1+i%15),DATE '2021-09-01'+i FROM generate_series(1,45)i;""")
if args.additional_calendar:
    db.sql(f"ALTER TABLE {table(transfers)} ADD COLUMN packaging_day date; UPDATE {table(transfers)} SET packaging_day=DATE '2020-03-01'+(record_no%14)::int")
conn=next(x for x in w.call("/connections") if x["id"]==args.connection)
objects=[dict(connectionId=conn["id"],connectionName=conn["name"],path="public."+n) for n in [ledger,drawings,crates,transfers]]
t=time.monotonic()
job=w.finish(w.call("/discovery",dict(name="Conservation accession register "+uid,description="Conservation intake; records, cabinet entries, crates and field sketches.",objects=objects,reprofile=True,analyze=True,destination=conn["id"],schema=uid+"_warehouse")))
m=w.call("/designer/models/"+job["modelId"])["model"]; paths={e["id"]:e["objectPath"].split(".")[-1] for e in m["entities"]}
edges=[]
for r in m["relationships"]:
    c=[(x["source"],x["target"]) for x in r["joinColumns"]] or [(r["fromColumn"],r["toColumn"])]
    edges.append((key(paths[r["fromEntityId"]],paths[r["toEntityId"]],c),r["status"],(r["evidence"] or {}).get("declaredConstraint")))
for r in m["compositeCandidates"]:
    c=[(x["source"],x["target"]) for x in r["columns"]]
    edges.append((key(r["source"].split(".")[-1],r["target"].split(".")[-1],c),r["status"],r.get("declaredConstraint")))
got={x[0] for x in edges}
out=dict(fixture=uid,model=job["modelId"],rowCount=450,seconds=round(time.monotonic()-t,3),proposals=edges,correctUndocumented=len(gold & got),missing=list(gold-got),additional=sorted(got-gold-{declared}),declaredControl=any(e==declared and name for e,status,name in edges),automaticallyAccepted=sum(status in (1,"Accepted") for _,status,_ in edges))
out["candidateRecall"]=out["correctUndocumented"]/len(gold);out["candidatePrecision"]=out["correctUndocumented"]/max(1,len(got-{declared}))
(args.output/"actual.json").write_text(json.dumps(out,indent=2))
print("held-out natural history:",out["candidateRecall"],out["candidatePrecision"],"declared",out["declaredControl"])
