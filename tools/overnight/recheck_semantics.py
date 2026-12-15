from progressive_warehouse import Workflow,Database,reconcile,DOMAINS
from decimal import Decimal
import argparse,json,time
from pathlib import Path
p=argparse.ArgumentParser()
for n in ["url","connection","psql"]:p.add_argument("--"+n,required=True)
p.add_argument("--state",type=Path,required=True);p.add_argument("--output",type=Path,required=True);a=p.parse_args()
w=Workflow(a.url,a.state);db=Database(a.psql);results=[]
for domain in ["research","transport"]:
 g=json.loads((a.output/(domain+".json")).read_text());old=json.loads((a.output/(domain+"-initial-manifest.json")).read_text());mid=old["modelId"];ns=g["stages"][0]["destinationSchema"]+"_validated"
 review=w.call("/models/"+mid+"/review?target="+a.connection+"&schema="+ns+"&aggregates=false")
 j=w.finish(w.call("/models/"+mid+"/approval",dict(revision=review["revision"],target=a.connection,schema=ns,aggregates=False)))
 m=w.call("/publications/"+j["id"]);(a.output/(domain+"-corrected-manifest.json")).write_text(json.dumps(m,indent=2))
 dims,facts=DOMAINS[domain];token=g["testId"];dims=[token+x for x in dims];facts=[token+x for x in facts]
 rows=reconcile(db,m,dims,facts,{f:dims for f in facts},{f:Decimal(0) for f in facts},True)
 for fact in [t for t in m["tables"] if t["sourceObject"].split(".")[-1] in facts]:
  c={c["sourceName"]:c for c in fact["semantics"]["sourceColumns"]}
  result=dict(fact=fact["sourceObject"],amountCurrency=c["settled_amount_usd"].get("currencyCodeHint"),measure=c["settled_amount_usd"]["aggregation"],key=c["event_id"]["role"],keyAggregation=c["event_id"]["aggregation"],publication=j["id"])
  results.append(result)
 (a.output/"corrected-grain-and-currency.json").write_text(json.dumps(results,indent=2))
 assert all(r["amountCurrency"]=="USD" and r["measure"]=="Sum" and r["key"]=="Identifier" and r["keyAggregation"]=="CountDistinct" for r in results)
print("Previously saved source models preserve declared primary roles, signed sums and currency labels.")
