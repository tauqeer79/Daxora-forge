"""Verify the approved numeric-watermark upsert policy, including late business dates and source deletions."""
from progressive_warehouse import Database,Workflow,quote
import argparse,json,time,uuid
from pathlib import Path

def run(args):
    db=Database(args.psql);api=Workflow(args.url,args.state)
    conn=next(c for c in api.call("/connections") if c["id"]==args.connection)
    token="wk"+uuid.uuid4().hex[:8];source=token+"_settlements";schema=token+"_published";table="public."+quote(source)
    db.sql(f"CREATE TABLE {table}(receipt integer PRIMARY KEY,posted_on date NOT NULL,change_seq bigint NOT NULL,amount_usd numeric(16,2) NOT NULL); INSERT INTO {table} VALUES (1,'2026-04-02',10,10.05),(2,'2026-04-03',20,10.05),(3,'2026-04-04',30,-2.10)")
    req={"name":"Settlement ledger "+token,"description":"Signed USD receipts, one posting per receipt; change_seq advances on insert/update. Original dates can arrive late.","objects":[{"connectionId":conn["id"],"connectionName":conn["name"],"path":"public."+source}],"reprofile":True,"analyze":True,"destination":conn["id"],"schema":schema}
    j=api.finish(api.call("/discovery",req));model_id=j['modelId'];route="/designer/models/"+model_id
    m=api.call(route)["model"];ent=m['entities'][0];assert ent["objectPath"]=="public."+source
    api.call(route+"/entities/"+ent["id"]+"/refresh",{"revision":m["updatedAt"],"refresh":3,"watermark":"change_seq","keepHistory":False},method="PUT")
    review=api.call("/models/"+model_id+"/review?target="+conn["id"]+"&schema="+schema+"&aggregates=false")
    job=api.call("/models/"+model_id+"/approval",{"revision":review["revision"],"target":conn["id"],"schema":schema,"aggregates":False})
    out={"connection":"PostgreSQL loopback fixture","source":source,"schema":schema,"policy":"IncrementalUpsert","watermark":"change_seq","stages":[]}
    def record(): (args.output/"watermark.json").write_text(json.dumps(out,indent=2))
    record()
    for step,expected in [("initial",("3","18.00","30")),("late_and_correction",("4","26.55","50")),("noop",("4","26.55","50")),("physical_delete",("3","16.50","50"))]:
        if step=="late_and_correction":db.sql(f"BEGIN; UPDATE {table} SET amount_usd=10.10,change_seq=40 WHERE receipt=1; INSERT INTO {table} VALUES(4,'2025-01-01',50,8.50);COMMIT")
        if step=="physical_delete":db.sql(f"DELETE FROM {table} WHERE receipt=2")
        start=time.monotonic()
        if step!="initial":job=api.call("/publications/"+last+"/refresh",{})
        job=api.finish(job);last=job["id"];receipt=api.call("/publications/"+last);r=receipt["tables"][0]
        columns={c["sources"][0].removeprefix("source."):quote(c["name"]) for c in r["outputColumns"]};dest=quote(schema)+"."+quote(r["destinationTable"])
        actual=db.sql("SELECT count(*),sum("+columns["amount_usd"]+"),max("+columns["change_seq"]+") FROM "+dest).split("|")
        source_totals=db.sql(f"SELECT count(*),sum(amount_usd),max(change_seq) FROM {table}").split("|")
        assert source_totals==list(expected)
        late=int(db.sql("SELECT count(*) FROM "+dest+" WHERE "+columns["posted_on"]+"='2025-01-01'"))
        out["stages"].append(dict(stage=step,publication=last,expected=expected,actual=actual,reconciled=actual==list(expected),lateRecords=late,read=r["rowsRead"],written=r["rowsWritten"],watermark=r["watermark"],loadMode=r["loadMode"],seconds=round(time.monotonic()-start,3)));record()
        if step=="late_and_correction":assert late==1
        assert actual==list(expected)
    print("Numeric-watermark target independently reconciled across four releases.")
if __name__=="__main__":
    p=argparse.ArgumentParser()
    for n in ["url","psql","connection"]:p.add_argument("--"+n,required=True)
    p.add_argument("--state",type=Path,required=True);p.add_argument("--output",type=Path,required=True)
    run(p.parse_args())
