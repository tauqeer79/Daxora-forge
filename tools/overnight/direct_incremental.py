"""Test the saved pipeline checkpoint and immutable published views against real source changes."""
from progressive_warehouse import Workflow, Database,quote
from pathlib import Path
import argparse,json,time,re

def run(a):
    api=Workflow(a.url,a.state);db=Database(a.psql);e=json.loads((a.output/"watermark.json").read_text())
    s=e["source"];assert re.fullmatch(r"wk[0-9a-f]{8}_settlements",s)
    src="public."+quote(s);rid=e['stages'][-1]['publication']
    t=api.call("/publications/"+rid)['tables'][0];pid=t['pipelineId'];col={c['sources'][0][7:]:quote(c['name']) for c in t['outputColumns']}
    stage=quote("dx_stage_"+rid.replace("-",""))+"."+quote(t['destinationTable']);live=quote(t['destinationSchema'])+"."+quote(t['destinationTable'])
    def totals(table):return db.sql(f"SELECT count(*),sum({col['amount_usd']}) FROM {table}")
    def checkpoint():
        return next(c["Value"] for c in json.loads(a.checkpoints.read_text(encoding="utf-8-sig")) if c["PipelineId"]==pid)
    out={"pipeline":pid,"publishedVersion":rid,"stages":[]}
    def execute(label,expected,existing=None):
        j=existing or api.call("/designer/pipelines/"+pid+"/execute",{});start=time.monotonic()
        deadline=start+120
        while time.monotonic()<deadline:
            res=api.call("/operations/runs?pipeline="+pid+"&limit=10")
            rows=next(v for v in res.values() if isinstance(v,list) and v and isinstance(v[0],dict) and 'id' in v[0])
            r=next((x for x in rows if x['id']==j['id']),None)
            if r and r["isFinished"]:break
            time.sleep(.5)
        state={"case":label,"run":j['id'],"status":r['status'],"read":r['rowsRead'],"written":r['rowsWritten'],"checkpoint":checkpoint(),"stagingRowsAndSum":totals(stage),"publishedRowsAndSum":totals(live),"seconds":round(time.monotonic()-start,3)}
        out['stages'].append(state);(a.output/"direct-incremental.json").write_text(json.dumps(out,indent=2))
        assert state["status"]==expected,state
        return state
    if a.resume:
        out=json.loads((a.output/"direct-incremental.json").read_text())
        assert out["pipeline"]==pid and out["stages"][-1]["case"]=="destination failure"
    else:
        assert totals(stage)==totals(live)=="3|16.50" and checkpoint()=="50"
        r=execute("unchanged","Succeeded");assert r['read']==0 and r['written']==0
        db.sql(f"ALTER TABLE {stage} ADD CONSTRAINT reject_test_receipt CHECK ({col['receipt']}<>5)")
        try:
            db.sql(f"BEGIN;UPDATE {src} SET change_seq=60,amount_usd=-1.80 WHERE receipt=3; INSERT INTO {src} VALUES(5,'2024-04-01',70,1.17);COMMIT")
            r=execute("destination failure","Failed");assert r['checkpoint']=="50" and r['publishedRowsAndSum']=="3|16.50"
        finally:db.sql(f"ALTER TABLE {stage} DROP CONSTRAINT reject_test_receipt")
    # The agent creates a durable retry with its own run ID; use the queued retry instead of enqueueing a duplicate.
    response=api.call("/operations/runs?pipeline="+pid+"&limit=10")
    history=next(v for v in response.values() if isinstance(v,list) and v and isinstance(v[0],dict) and "id" in v[0])
    failure=next(r for r in history if r["id"]==out["stages"][-1]["run"])
    retry=next((r for r in history if r["id"]!=failure["id"] and r["queuedAt"]>=failure["queuedAt"] and r["attempt"]>failure["attempt"]),None)
    r=execute("retry with original checkpoint","Succeeded",retry);assert r['read']==2 and r['checkpoint']=="70" and r['stagingRowsAndSum']=="4|17.97"
    r=execute("repeat","Succeeded");assert r['read']==0 and r['stagingRowsAndSum']=="4|17.97"
    db.sql(f"DELETE FROM {src} WHERE receipt=4")
    r=execute("physical delete without tombstone","Succeeded");assert r['read']==0 and r['stagingRowsAndSum']=="4|17.97"
    out["deletionSemantics"]="A numeric watermark does not emit a physical source deletion. The published replacement snapshot workflow separately reconciled deletes."
    out["sourceAfterDelete"]=db.sql(f"SELECT count(*),sum(amount_usd) FROM {src}");(a.output/"direct-incremental.json").write_text(json.dumps(out,indent=2))
    print("Durable delta extraction, failed checkpoint, retry, late insert and repeat reconciled.")
if __name__=="__main__":
    p=argparse.ArgumentParser()
    p.add_argument("--url",required=True);p.add_argument("--state",type=Path,required=True);p.add_argument("--checkpoints",type=Path,required=True);p.add_argument("--psql",required=True);p.add_argument("--output",type=Path,required=True)
    p.add_argument("--resume",action="store_true")
    run(p.parse_args())
