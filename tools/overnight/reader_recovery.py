"""Surface integrity after cancellation and a real failed extraction, while a transaction reads an older version."""
from progressive_warehouse import Database, Workflow, quote
import argparse,json,os,re,subprocess,time,uuid
from pathlib import Path

def run(args):
    api=Workflow(args.url,args.state); db=Database(args.psql)
    proof=json.loads((args.output/"transport.json").read_text())
    current=proof["stages"][-1];release=current["publication"];schema=current["destinationSchema"]
    source=next(t["source"] for t in current["tables"] if t.get("expectedTotal"))
    assert re.fullmatch(r"v[0-9a-f]{7}_(booking_charge|handling_charge)",source)
    table=next(t for t in json.loads((args.output/"transport-repeat-manifest.json").read_text())["tables"] if t["sourceObject"]=="public."+source)
    amount=next(c["name"] for c in table["outputColumns"] if c["sources"]==["source.settled_amount_usd"])
    view=quote(schema)+"."+quote(table["destinationTable"]); measure="SELECT sum("+quote(amount)+"),count(*) FROM "+view
    assert db.sql(measure)=="42.00|3"
    def versions():return api.call("/publications/"+release+"/versions")
    def active():return next(v['id'] for v in versions() if v['active'])
    assert active()==release
    reader_name="daxora_reader_"+uuid.uuid4().hex[:8]
    reader=subprocess.Popen([args.psql,"-XAtq","-v","ON_ERROR_STOP=1"],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True,env={**os.environ,"PGAPPNAME":reader_name})
    reader.stdin.write("BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;"+measure+";\n");reader.stdin.flush()
    original=reader.stdout.readline().strip();assert original=="42.00|3"
    assert db.sql(f"SELECT count(*) FROM pg_stat_activity WHERE application_name='{reader_name}' AND state='idle in transaction'")=="1"
    result={"existingActive":release,"readerInitial":original,"operations":[]}
    def record(): (args.output/"reader-recovery.json").write_text(json.dumps(result,indent=2))
    def job_status(j):return next(x for x in api.call("/jobs") if x["id"]==j["id"])
    try:
        start=time.monotonic();j=api.call("/publications/"+release+"/refresh",{})
        deadline=time.monotonic()+120
        while time.monotonic()<deadline:
            st=job_status(j)
            if st["status"]=="Running" and st["generatedPipelines"]:break
            if st["status"] in ("Failed","Succeeded"): raise ValueError("Expected an in-flight publication for cancellation")
            time.sleep(.15)
        assert st["status"]=="Running"
        api.call("/jobs/"+j["id"]+"/cancel",{})
        st=job_status(j);assert st["status"] in ("Cancelled","Canceled"),st["status"]
        assert active()==release and db.sql(measure)==original
        result["operations"].append({"case":"cancelled","job":j["id"],"state":st["status"],"pipelineCountAtCancellation":len(st["generatedPipelines"]),"active":active(),"freshReader":db.sql(measure),"seconds":round(time.monotonic()-start,3)});record()
        # Hold an ACCESS EXCLUSIVE source-only lock until extraction has started. Rename just the
        # uniquely owned scratch object to exercise recovery from a missing source table.
        temporary=source+"_offline"
        db.sql("ALTER TABLE public."+quote(source)+" RENAME TO "+quote(temporary))
        try:
            start=time.monotonic();j=api.call("/publications/"+release+"/refresh",{})
            deadline=time.monotonic()+200
            while time.monotonic()<deadline:
                st=job_status(j)
                if st["status"] not in ("Running","Queued"):break
                time.sleep(.5)
            assert st['status']=="Failed",st
            assert active()==release and db.sql(measure)==original
            result["operations"].append({"case":"failed","job":j["id"],"state":st["status"],"failure":st['error'],"active":active(),"freshReader":db.sql(measure),"seconds":round(time.monotonic()-start,3)});record()
        finally: db.sql("ALTER TABLE public."+quote(temporary)+" RENAME TO "+quote(source))
        reader.stdin.write(measure+";COMMIT;\n");reader.stdin.close()
        after=reader.stdout.readline().strip();assert reader.wait(12)==0 and after==original
        result["readerAfterFailures"]=after
        start=time.monotonic();retry=api.finish(api.call("/publications/"+release+"/refresh",{}))
        assert active()==retry['id'] and db.sql(measure)==original
        result['retry']={"job":retry['id'],"state":retry['status'],"seconds":round(time.monotonic()-start,3),"active":active(),"freshReader":db.sql(measure)}
        result['retainedVersions']=versions();record()
    finally:
        if reader.poll() is None:reader.kill();reader.wait()
    print("Cancelled and failed jobs preserved active reader and published view; retry succeeded.")
if __name__=="__main__":
    p=argparse.ArgumentParser()
    p.add_argument("--url",required=True);p.add_argument("--state",type=Path,required=True);p.add_argument("--psql",required=True);p.add_argument("--output",type=Path,required=True)
    run(p.parse_args())
