"""Record recovery of a durable multi-table release interrupted at a PostgreSQL lock wait."""
from progressive_warehouse import Database,Workflow,quote
from urllib.error import URLError
from pathlib import Path
import argparse,subprocess,time,json,re,os
p=argparse.ArgumentParser()
for n in ("url","psql"):p.add_argument("--"+n,required=True)
for n in ("state","output","signal"):p.add_argument("--"+n,type=Path,required=True)
a=p.parse_args()
api=Workflow(a.url,a.state);db=Database(a.psql)
gold=json.loads((a.output/"mixed50.json").read_text());old=gold["stages"][-1]["publication"]
selected=next(x for x in gold["stages"][-1]["tables"] if x["source"].endswith("tuition_payment"));name=selected["source"]
assert re.fullmatch(r"v[0-9a-f]{7}_tuition_payment",name)
def active():
    return next(v["id"] for v in api.call("/publications/"+old+"/versions") if v["active"])
assert active()==old
j=api.call("/publications/"+old+"/refresh",{});started=time.monotonic();jid=j["id"];artifact=a.output/"worker-restart.json"
def status():return next(x for x in api.call("/jobs") if x["id"]==jid)
deadline=started+180
while time.monotonic()<deadline:
    j=status()
    if j["scenarioId"]:break
    if j["status"]=="Failed":raise RuntimeError(j["error"])
    time.sleep(.25)
assert j["scenarioId"]
holder=subprocess.Popen([a.psql,"-XAtq","-v","ON_ERROR_STOP=1"],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True,env={**os.environ,"PGAPPNAME":"daxora_worker_recovery_fixture"})
try:
    holder.stdin.write("BEGIN;LOCK TABLE public."+quote(name)+" IN ACCESS EXCLUSIVE MODE;SELECT 1;\n");holder.stdin.flush()
    assert holder.stdout.readline().strip()=="1"
    deadline=time.monotonic()+240
    while time.monotonic()<deadline:
        waiting=int(db.sql(f"SELECT count(*) FROM pg_locks WHERE relation='public.{name}'::regclass AND NOT granted"))
        if waiting:break
        time.sleep(.5)
    assert waiting
    report=dict(publication=jid,priorActive=old,selectedSource=name,waitingSqlBackends=waiting,queuedAt=j["submitted"],durableStageBeforeShutdown=status()["progress"])
    artifact.write_text(json.dumps(report,indent=2));a.signal.write_text(jid)
    # The test harness stops only its isolated application, then starts it using the same durable metadata.
    deadline=time.monotonic()+120
    while time.monotonic()<deadline:
        try:status()
        except (URLError,ConnectionError):break
        time.sleep(.1)
    else:raise RuntimeError("Application shutdown was not observed")
finally:
    holder.stdin.write("ROLLBACK;\n");holder.stdin.close();holder.wait(15)
deadline=time.monotonic()+600
while time.monotonic()<deadline:
    try:
        j=status()
        if j["status"] in ("Succeeded","Failed","Cancelled"):break
    except (URLError,ConnectionError):pass
    time.sleep(1)
report.update(result=j["status"],error=j.get("error"),progress=j["progress"],durationSeconds=round(time.monotonic()-started,3),finalActive=active())
artifact.write_text(json.dumps(report,indent=2))
assert j["status"]=="Succeeded",report["error"]
receipt=api.call("/publications/"+jid)
assert receipt["publicationId"]==jid and len(receipt["tables"])==50
from progressive_warehouse import reconcile,LARGE_DOMAINS
token=gold["testId"];facts=[token+f for f in LARGE_DOMAINS];refs={token+f:[token+d for d in ds] for f,ds in LARGE_DOMAINS.items()};dims=[x for ds in refs.values() for x in ds]
from decimal import Decimal
report["reconciledTables"]=len(reconcile(db,receipt,dims,facts,refs,{f:Decimal(i) for i,f in enumerate(facts)},True));artifact.write_text(json.dumps(report,indent=2))
print("Interrupted worker recovered and all 50 tables reconciled.")
