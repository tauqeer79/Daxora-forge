"""Compare PostgreSQL-only copy-and-delta against native full snapshot materialization in a private transaction."""
from progressive_warehouse import Database,quote
from pathlib import Path
import argparse,json,time,uuid
p=argparse.ArgumentParser();p.add_argument("--psql",required=True);p.add_argument("--output",required=True,type=Path);a=p.parse_args()
db=Database(a.psql);g=json.loads((a.output/"high-volume.json").read_text());assert g["rows"]==100000
source=g["sourceTables"][-1];assert source.startswith("hv") and source.endswith("_posting")
ns="delta_proto_"+uuid.uuid4().hex[:8];db.sql("CREATE SCHEMA "+quote(ns))
src=quote(ns)+".source";prior=quote(ns)+".prior";full=quote(ns)+".full_copy";delta=quote(ns)+".delta_copy"
db.sql(f"CREATE TABLE {src} AS SELECT event_id,settled_amount,currency,event_id AS change_seq FROM public.{quote(source)};ALTER TABLE {src} ADD PRIMARY KEY(event_id);CREATE INDEX ON {src}(change_seq); CREATE TABLE {prior} AS SELECT * FROM {src};ALTER TABLE {prior} ADD PRIMARY KEY(event_id);")
prev=100000;db.sql(f"BEGIN;UPDATE {src} SET settled_amount=settled_amount+1.0001,change_seq=100001 WHERE event_id=17;DELETE FROM {src} WHERE event_id=21;INSERT INTO {src} VALUES(100001,-82.1001,'USD',100002);COMMIT")
def timed(sql):
 start=time.monotonic();db.sql(sql);return round(time.monotonic()-start,4)
baseline=timed(f"BEGIN;CREATE TABLE {full} AS SELECT * FROM {src};ALTER TABLE {full} ADD PRIMARY KEY(event_id);COMMIT")
seed=timed(f"BEGIN;CREATE TABLE {delta} AS SELECT * FROM {prior};ALTER TABLE {delta} ADD PRIMARY KEY(event_id);COMMIT")
def apply():
 return timed(f"""BEGIN;DELETE FROM {delta} d WHERE NOT EXISTS(SELECT 1 FROM {src} s WHERE s.event_id=d.event_id);
 INSERT INTO {delta} SELECT * FROM {src} WHERE change_seq>{prev} ON CONFLICT(event_id) DO UPDATE SET settled_amount=excluded.settled_amount,currency=excluded.currency,change_seq=excluded.change_seq;COMMIT""")
advance=apply();proof=timed(f"""DO $body$ BEGIN IF EXISTS((SELECT * FROM {full} EXCEPT ALL SELECT * FROM {delta}) UNION ALL (SELECT * FROM {delta} EXCEPT ALL SELECT * FROM {full})) THEN RAISE EXCEPTION 'copy mismatch';END IF;END $body$""")
# Exercise the safety boundary: an in-place source edit that violates the agreed watermark.
db.sql(f"UPDATE {src} SET settled_amount=settled_amount+.05 WHERE event_id=18")
stale=int(db.sql(f"SELECT count(*) FROM (SELECT * FROM {src} EXCEPT ALL SELECT * FROM {delta}) x"))
assert stale==1
out=dict(sourceRows=g["rows"],sourceMutations={"inserts":1,"markedUpdates":1,"deletes":1},nativeFullSnapshotSeconds=baseline,nativeSeedCopySeconds=seed,nativeDeltaApplySeconds=advance,nativeEqualityProofSeconds=proof,deltaReadRows=2,alignmentBeforeUnmarkedEdit=True,unmarkedUpdateDetectedByEquivalenceProof=stale,scope="Diagnostic native materialization. Each interval includes a separate loopback psql process and connection. Excludes ETL service scheduling and client transfer. No application change enabled by this result.")
(a.output/"native-delta-prototype.json").write_text(json.dumps(out,indent=2));print("Native comparison completed with equality proof and unmarked-update detection.")
