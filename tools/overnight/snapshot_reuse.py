"""Exercise opt-in storage reuse through the authenticated release workflow."""
from progressive_warehouse import Workflow,Database,quote
from pathlib import Path
import argparse,json,time,re
p=argparse.ArgumentParser()
for field in ("url","connection","psql"):p.add_argument("--"+field,required=True)
p.add_argument("--state",type=Path,required=True);p.add_argument("--output",type=Path,required=True);a=p.parse_args()
api=Workflow(a.url,a.state);db=Database(a.psql);gold=json.loads((a.output/"high-volume.json").read_text());old=gold["publication"];source=gold["sourceTables"][-1]
assert re.fullmatch("hv[0-9a-f]{8}_posting",source) and gold["rows"]==100000
snapshot=api.call("/publications/"+old);base=snapshot["releaseSchema"];namespace=gold["destinationSchema"]
settings=api.call("/connection-manager/"+a.connection);original=dict(settings["settings"]);settings.update(newSecret=None,clearSecret=False)
evidence={"parent":old,"parentStorageBytes":gold["storageBytes"],"sourceRows":gold["rows"],"publications":[]}
def save(): (a.output/"snapshot-reuse.json").write_text(json.dumps(evidence,indent=2))
def next_version(prev,mode):
 start=time.monotonic();j=api.finish(api.call("/publications/"+prev+"/refresh",{}));r=api.call("/publications/"+j["id"])
 versions=api.call("/publications/"+j["id"]+"/versions");v=next(v for v in versions if v["id"]==j["id"])
 o=dict(case=mode,id=j["id"],schema=r['releaseSchema'],shared=r.get('sharedSnapshotSchema'),rows=v["rows"],tables=v["tables"],storageBytes=v["storageBytes"],seconds=round(time.monotonic()-start,3));evidence["publications"].append(o);save();return o
fact=next(t for t in snapshot["tables"] if t["sourceObject"]=="public."+source)
cols={c["sources"][0][7:]:quote(c["name"]) for c in fact["outputColumns"]};dest=quote(namespace)+"."+quote(fact["destinationTable"]);src="public."+quote(source)
def amount():return db.sql(f"SELECT {cols['settled_amount']} FROM {dest} WHERE {cols['event_id']}=1")
initial=amount();change_applied=False
try:
 settings["settings"]["warehouseSnapshotStorage"]="Reuse verified snapshots"
 api.call("/connections",settings);verified=api.call("/connection-manager/"+a.connection);assert verified["settings"]["warehouseSnapshotStorage"]=="Reuse verified snapshots"
 alias=next_version(old,"unchanged")
 assert alias["shared"]==base and alias["storageBytes"]==0 and amount()==initial
 db.sql(f"UPDATE {src} SET settled_amount=settled_amount+0.0001 WHERE event_id=1");change_applied=True
 changed=next_version(alias["id"],"one decimal correction")
 assert changed["shared"] is None and changed["storageBytes"]>0
 from decimal import Decimal
 assert Decimal(amount())==Decimal(initial)+Decimal(".0001")
 api.call("/publications/"+alias["id"]+"/restore",{"expectedActive":changed["id"]})
 assert amount()==initial
 evidence["rollbackToSharedVersion"]=True;evidence["correctedSourceDecimalDifference"]="0.0001";save()
finally:
 if change_applied:db.sql(f"UPDATE {src} SET settled_amount=settled_amount-0.0001 WHERE event_id=1")
 settings["settings"]=original;api.call("/connections",settings)
print("Unchanged snapshot reused exactly; one decimal change forced an independent copy; rollback verified.")
