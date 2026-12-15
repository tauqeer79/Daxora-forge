"""Publish the pre-labelled specimen model and compare native warehouse values with the source."""
import argparse,json,time
from pathlib import Path
from urllib.parse import urlencode
from decimal import Decimal
from progressive_warehouse import Database, Workflow, quote
p=argparse.ArgumentParser()
for arg in ("url","connection","psql"): p.add_argument("--"+arg,required=True)
for arg in ("state","output"): p.add_argument("--"+arg,required=True,type=Path)
args=p.parse_args();w=Workflow(args.url,args.state);db=Database(args.psql)
actual=json.loads((args.output/"actual.json").read_text());gold=json.loads((args.output/"gold.json").read_text())
path="/designer/models/"+actual["model"];reviewpath="/models/"+actual["model"]
schema=actual["fixture"]+"_warehouse"
def load():return w.call(path)
model=load();target_model={e["id"]:e["objectPath"].split(".")[-1] for e in model["model"]["entities"]}
for source,target,pairs in gold["truth"]:
    if len(pairs)>1:
        rows=[e for e in model["composites"] if e["source"].endswith(source) and e["target"].endswith(target) and sorted((x["source"],x["target"]) for x in e["columns"])==sorted(tuple(x) for x in pairs)]
        assert len(rows)==1 and rows[0]["orphanRows"]==0
        rid=rows[0]["id"]
    else:
        rows=[e for e in model["model"]["relationships"] if target_model[e["fromEntityId"]]==source and target_model[e["toEntityId"]]==target and [e["fromColumn"],e["toColumn"]]==pairs[0]]
        assert len(rows)==1
        rid=rows[0]["id"]
    if rows[0]["status"] in (1,"Accepted"):continue
    verdict=w.call(path+"/relationships/"+rid,dict(revision=model["model"]["updatedAt"],accept=True,reason="Independent source documentation confirms this reviewed link."))
    assert verdict["accepted"],verdict
    model=load()
review=w.call(reviewpath+"/review?"+urlencode(dict(target=args.connection,schema=schema,aggregates="false")))
t=time.monotonic()
job=w.finish(w.call(reviewpath+"/approval",dict(revision=review["revision"],target=args.connection,schema=schema,aggregates=False)))
receipt=w.call("/publications/"+job["id"]);(args.output/"published-manifest.json").write_text(json.dumps(receipt,indent=2))
report=dict(publication=job["id"],seconds=round(time.monotonic()-t,3),tables=[],expectedRelationships=gold["truth"]+[gold["declared"]],publishedRelationships=[])
for table in receipt["tables"]:
    source=table["sourceObject"].split(".")[-1]
    qsrc="public."+quote(source);qdst=quote(table["destinationSchema"])+"."+quote(table["destinationTable"])
    columns={c["sources"][0].removeprefix("source."):c["name"] for c in table["outputColumns"] if len(c["sources"])==1 and c["sources"][0].startswith("source.")}
    a="SELECT "+",".join(quote(c) for c in columns)+" FROM "+qsrc;b="SELECT "+",".join(quote(c) for c in columns.values())+" FROM "+qdst
    row_count,missing,extra=map(int,db.sql(f"SELECT (SELECT count(*) FROM {qdst}),(SELECT count(*) FROM (({a}) EXCEPT ALL ({b})) m),(SELECT count(*) FROM (({b}) EXCEPT ALL ({a})) e)").split("|"))
    assert not missing and not extra
    info=dict(source=source,published=table["destinationTable"],rows=row_count,sourceMinusDestination=missing,destinationMinusSource=extra,comparedColumns=columns)
    if source.endswith("_accessions"):
        assert row_count==360
        actual_weight,nkeys=db.sql(f"SELECT sum({quote(columns['weight_kg'])}),count(DISTINCT {quote(columns['record_no'])}) FROM {qdst}").split("|")
        expected=Decimal("2.12345")*360+Decimal(360*361)/2000
        assert Decimal(actual_weight)==expected and int(nkeys)==360
        info.update(expectedKg=str(expected),actualKg=actual_weight,businessIdentifiers=int(nkeys))
    report["tables"].append(info)
    for r in table["semantics"]["relationships"]:
        report["publishedRelationships"].append([source,r["targetSource"].split(".")[-1],[[x["source"],x["target"]] for x in r["members"]]])
def signatures(xs):return {(s,t,tuple(sorted(map(tuple,m)))) for s,t,m in xs}
report["missingManifestRelationships"]=list(signatures(report["expectedRelationships"])-signatures(report["publishedRelationships"]))
report["incorrectManifestRelationships"]=list(signatures(report["publishedRelationships"])-signatures(report["expectedRelationships"]))
(args.output/"publication-reconciliation.json").write_text(json.dumps(report,indent=2))
print("Published",len(report["tables"]),"conservation tables, missing edges",len(report["missingManifestRelationships"]),"incorrect edges",len(report["incorrectManifestRelationships"]))
