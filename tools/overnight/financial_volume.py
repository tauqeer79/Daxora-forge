"""100,000 financial postings with exact decimals, a three-column foreign key and separate accounting currencies."""
import argparse,json,subprocess,time,uuid
from collections import defaultdict
from decimal import Decimal
from pathlib import Path
from progressive_warehouse import Workflow,Database,quote
def run(a):
 api=Workflow(a.url,a.state);db=Database(a.psql);uid="hv"+uuid.uuid4().hex[:8];schema=uid+"_published";book=uid+"_book";cc=uid+"_currency";ft=uid+"_posting";n=a.rows
 assert 1<=n<=200000
 money=Decimal("888888888888.1234")
 def amount(i):return (-money if i%5==0 else money)+Decimal(i%17)/10000
 gold=defaultdict(Decimal);counts=defaultdict(int)
 for i in range(1,n+1):
  currency="USD" if i%3==0 else "AED";gold[currency]+=amount(i);counts[currency]+=1
 out=dict(rows=n,sourceTables=[book,cc,ft],declaredForeignKeys=[{"source":ft,"target":book,"members":["region","branch","class"]},{"source":ft,"target":cc,"members":["currency"]}],expectedAmounts={k:str(v) for k,v in gold.items()},expectedCounts=counts)
 def save(): (a.output/"high-volume.json").write_text(json.dumps(out,indent=2))
 save()
 db.sql(f"""CREATE TABLE public.{book}(region int,branch int,class int,description text,PRIMARY KEY(region,branch,class));
 INSERT INTO public.{book} SELECT r,b,c,concat_ws('-',r,b,c) FROM generate_series(0,1) r CROSS JOIN generate_series(0,2) b CROSS JOIN generate_series(0,1)c;
 CREATE TABLE public.{cc}(code text PRIMARY KEY,description text);INSERT INTO public.{cc} VALUES('USD','US dollar'),('AED','UAE dirham');
 CREATE TABLE public.{ft}(event_id bigint PRIMARY KEY,region int NOT NULL,branch int NOT NULL,class int NOT NULL,currency text REFERENCES public.{cc}(code),posted_on date NOT NULL,settled_amount numeric(22,4) NOT NULL,FOREIGN KEY(region,branch,class) REFERENCES public.{book}(region,branch,class));
 INSERT INTO public.{ft} SELECT i,i%2,(i/2)%3,(i/6)%2,CASE WHEN i%3=0 THEN 'USD' ELSE 'AED' END,DATE '2025-01-01'+(i%310),
 (CASE WHEN i%5=0 THEN -888888888888.1234 ELSE 888888888888.1234 END)+(i%17)/10000.0 FROM generate_series(1,{n}) i;""")
 c=next(c for c in api.call("/connections") if c["id"]==a.connection);obj=[{"connectionId":c["id"],"connectionName":c["name"],"path":"public."+x} for x in (book,cc,ft)]
 start=time.monotonic();j=api.finish(api.call("/discovery",dict(name="Interbank clearing "+uid,description="Settled financial transactions in AED or USD. Never sum currencies together. Each event is a distinct immutable posting.",objects=obj,reprofile=True,analyze=True,destination=a.connection,schema=schema)));out["discoverySeconds"]=round(time.monotonic()-start,3);save()
 mid=j["modelId"];review=api.call("/models/"+mid+"/review?target="+c['id']+"&schema="+schema+"&aggregates=false")
 start=time.monotonic();j=api.finish(api.call("/models/"+mid+"/approval",dict(revision=review["revision"],target=c["id"],schema=schema,aggregates=False)));out["publicationSeconds"]=round(time.monotonic()-start,3)
 manifest=api.call("/publications/"+j["id"]);(a.output/"high-volume-manifest.json").write_text(json.dumps(manifest,indent=2))
 t=next(t for t in manifest["tables"] if t["sourceObject"]=="public."+ft);maps={c["sources"][0][7:]:c for c in t["outputColumns"]}
 dst=quote(schema)+"."+quote(t["destinationTable"]);col=lambda n:quote(maps[n]["name"])
 result=db.sql(f'SELECT {col("currency")},count(*),count(DISTINCT {col("event_id")}),sum({col("settled_amount")}) FROM {dst} GROUP BY 1 ORDER BY 1')
 out["actual"]={};out["publication"]=j["id"];out["destinationSchema"]=schema;out["peakAgentReportedMb"]=max(y["agentPeakMemoryMb"] for y in manifest["tables"]);out["currencyContexts"]=next(c["aggregationContextSources"] for c in t["semantics"]["sourceColumns"] if c["sourceName"]=="settled_amount");out["actualKeys"]=[dict(target=r["targetSource"],members=[k["source"] for k in r["members"]],orphanRows=r["orphanRows"]) for r in t["semantics"]["relationships"]]
 out["decimalType"]=maps["settled_amount"]["canonicalType"]
 for line in result.splitlines():
  currency,rows,unique,total=line.split("|");out["actual"][currency]=dict(rows=int(rows),businessKeys=int(unique),sum=total)
 save()
 assert out["decimalType"]=="Decimal(22,4)" and len(out["actualKeys"])==2 and sorted(len(k["members"]) for k in out["actualKeys"])==[1,3]
 assert all(k["orphanRows"]==0 for k in out["actualKeys"])
 for k in counts:assert out["actual"][k]["rows"]==out["actual"][k]["businessKeys"]==counts[k] and Decimal(out["actual"][k]["sum"])==gold[k]
 assert set(maps)=={"event_id","region","branch","class","currency","posted_on","settled_amount"}
 dest_cols=",".join(col(k) for k in maps);source_cols=",".join(quote(k) for k in maps);ss="SELECT "+source_cols+" FROM public."+ft;dd="SELECT "+dest_cols+" FROM "+dst
 out["sourceMinusDestination"]=int(db.sql(f"SELECT count(*) FROM (({ss}) EXCEPT ALL ({dd})) d"));out["destinationMinusSource"]=int(db.sql(f"SELECT count(*) FROM (({dd}) EXCEPT ALL ({ss})) d"))
 out["storageBytes"]=next(v["storageBytes"] for v in api.call("/publications/"+j["id"]+"/versions") if v["active"]);save()
 assert out["sourceMinusDestination"]==out["destinationMinusSource"]==0
 print("High-volume financial release reconciled by currency, composite key, and every posted row.")
if __name__=="__main__":
 p=argparse.ArgumentParser()
 for n in ["url","connection","psql"]:p.add_argument("--"+n,required=True)
 p.add_argument("--rows",type=int,default=100000);p.add_argument("--state",type=Path,required=True);p.add_argument("--output",type=Path,required=True)
 run(p.parse_args())
