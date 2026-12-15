"""Independent undeclared edge discovery, weak-overlap ambiguity and three-column candidate validation."""
from progressive_warehouse import Workflow,Database,quote
import argparse,json,uuid,time
from pathlib import Path
p=argparse.ArgumentParser()
p.add_argument("--tuple-decoy", action="store_true", help="Add an incomplete parent with identical scalar domains and a declared control edge.")
for f in ("url","connection","psql"):p.add_argument("--"+f,required=True)
p.add_argument("--state",type=Path,required=True);p.add_argument("--output",type=Path,required=True);a=p.parse_args()
w=Workflow(a.url,a.state);db=Database(a.psql);uid="ud"+uuid.uuid4().hex[:7];schema=uid+"_warehouse"
parties=uid+"_settlement_owners";tickets=uid+"_payments";products=uid+"_tariff_revisions";lines=uid+"_meter_readings";bad=uid+"_diagnostic";teams=uid+"_teams";agents=uid+"_agents";cases=uid+"_cases"
def tbl(name):return "public."+quote(name)
expected=[{"from":tickets,"to":parties,"columns":[["payee_token","ledger_label"]]}, {"from":lines,"to":products,"columns":[["origin","territory"],["cycle","effective_on"],["billing_code","tier"]]}]
ambiguous=[{"from":cases,"to":name,"columns":[["entity_code","code"]]} for name in (teams,agents)]
guide=dict(fixture=uid,expected=expected,ambiguous=ambiguous,decoys=[bad],declaredForeignKeys=0,sourceTables=[parties,tickets,products,lines,bad,teams,agents,cases])
if a.tuple_decoy:
    false_parent=uid+"_superseded_schedule"
    declared_child=uid+"_remittance_advice"
    guide["sourceTables"].extend([false_parent,declared_child])
    guide["decoys"].append(false_parent)
    guide["declaredForeignKeys"]=1
    declared={"from":declared_child,"to":parties,"columns":[["account_ref","ledger_label"]]}
    guide["declaredControl"]=declared
(a.output/"undocumented-gold.json").write_text(json.dumps(guide,indent=2))
db.sql(f"""CREATE TABLE {tbl(parties)}(ledger_label text PRIMARY KEY,legal_name text NOT NULL);
 INSERT INTO {tbl(parties)} SELECT 'P-'||i,'Accounting party '||i FROM generate_series(1,12)i;
 CREATE TABLE {tbl(tickets)}(receipt bigint PRIMARY KEY,payee_token text NOT NULL,settled_amount_usd decimal(16,4) NOT NULL);
 INSERT INTO {tbl(tickets)} SELECT 20000+i,'P-'||(1+i%12),CASE WHEN i%8=0 THEN -12.0001 ELSE 20.0002 END FROM generate_series(1,420)i;
 CREATE TABLE {tbl(products)}(territory integer,effective_on date,tier text,unit_rate numeric(15,6),PRIMARY KEY(territory,effective_on,tier));
 INSERT INTO {tbl(products)} SELECT n,DATE '2025-01-01'+yr,'T-'||cl,(n+yr+cl)::numeric/9 FROM generate_series(100,103)n CROSS JOIN generate_series(0,2)yr CROSS JOIN generate_series(1,3)cl;
 CREATE TABLE {tbl(lines)}(reading bigint PRIMARY KEY,origin int NOT NULL,cycle date NOT NULL,billing_code text NOT NULL,quantity decimal(10,2));
 INSERT INTO {tbl(lines)} SELECT 40000+i,100+(i%4),DATE '2025-01-01'+((i/4)%3),'T-'||(1+(i/12)%3),i%17 FROM generate_series(1,720)i;
 CREATE TABLE {tbl(bad)}(code text PRIMARY KEY,note text);INSERT INTO {tbl(bad)} SELECT 'P-'||i,'Diagnostic '||i FROM generate_series(1,6)i;
 CREATE TABLE {tbl(teams)}(code text PRIMARY KEY,title text);INSERT INTO {tbl(teams)} SELECT 'X-'||i,'Team '||i FROM generate_series(1,10)i;
 CREATE TABLE {tbl(agents)}(code text PRIMARY KEY,title text);INSERT INTO {tbl(agents)} SELECT 'X-'||i,'Agent '||i FROM generate_series(1,10)i;
 CREATE TABLE {tbl(cases)}(case_key bigint PRIMARY KEY,entity_code text);INSERT INTO {tbl(cases)} SELECT 90000+i,'X-'||(1+i%10) FROM generate_series(1,120)i;""")
if a.tuple_decoy:
    db.sql(f"""CREATE TABLE {tbl(false_parent)}(branch integer,posted date,level text,PRIMARY KEY(branch,posted,level));
    INSERT INTO {tbl(false_parent)} SELECT territory,effective_on,tier FROM {tbl(products)} WHERE territory <> 100 OR tier <> 'T-1';
    CREATE TABLE {tbl(declared_child)}(reference bigint PRIMARY KEY,account_ref text REFERENCES {tbl(parties)}(ledger_label));
    INSERT INTO {tbl(declared_child)} SELECT 7000+i,'P-'||(1+i%12) FROM generate_series(1,120)i;""")
c=next(c for c in w.call("/connections") if c["id"]==a.connection);objects=[{"connectionId":c["id"],"connectionName":c["name"],"path":"public."+x} for x in guide["sourceTables"]]
start=time.monotonic();j=w.finish(w.call("/discovery",dict(name="Undocumented tariff and settlements "+uid,description="Payments, tariff revisions, meter readings, and an independent mixed entity-code register. Some legacy codes are reused by unrelated parties.",objects=objects,reprofile=True,analyze=True,destination=c["id"],schema=schema)));m=w.call("/designer/models/"+j["modelId"])["model"];entities={e["id"]:e["objectPath"].split(".")[-1] for e in m["entities"]}
def key(edge):return (edge["from"],edge["to"],tuple(sorted(map(tuple,edge["columns"]))))
proposals=[]
for r in m["relationships"]:
 pairs=[[k["source"],k["target"]] for k in r["joinColumns"]] or [[r["fromColumn"],r["toColumn"]]]
 ev=r.get("evidence") or {}
 proposals.append({"from":entities[r["fromEntityId"]],"to":entities[r["toEntityId"]],"columns":pairs,"status":r["status"],"origin":r["origin"],"confidence":r["confidence"],"rowCount":ev.get("comparedRows"),"orphanRows":ev.get("orphanRows"),"evidenceAmbiguous":ev.get("ambiguousIdentity")})
for r in m["compositeCandidates"]:
 proposals.append({"from":r["source"].split(".")[-1],"to":r["target"].split(".")[-1],"columns":[[k["source"],k["target"]] for k in r["columns"]],"status":r['status'],"origin":"composite validation","rowCount":r.get('comparedRows'),"orphanRows":r.get('orphanRows')})
truth={key(e) for e in expected};ties={key(e) for e in ambiguous};got={key(e) for e in proposals};correct=truth&got;other=got-truth-ties
out={"model":j["modelId"],"seconds":round(time.monotonic()-start,3),"proposals":proposals,"correctDefiniteCandidates":len(correct),"definiteTruth":len(truth),"missingDefinite":[list(e) for e in truth-got],"ambiguousPresented":len(got&ties),"additionalProposals":[list(e) for e in other],"sourceRows":12+420+36+720+6+10+10+120}
if a.tuple_decoy:
    out["sourceRows"]+=153
    out["declaredControlMatches"]=[e for e in proposals if key(e)==key(declared)]
    out["wrongTupleCandidates"]=[e for e in proposals if e["from"]==lines and e["to"]==false_parent]
    designer="/designer/models/"+j["modelId"]
    envelope=w.call(designer)
    candidate=next(c for c in envelope["composites"] if c["source"].endswith(lines) and c["target"].endswith(false_parent))
    assert candidate["orphanRows"]==60 and candidate["comparedRows"]==720
    try:
        w.call(designer+"/relationships/"+candidate["id"],dict(accept=True,revision=envelope["model"]["updatedAt"],reason="Verify the measured orphan guard"))
    except RuntimeError as problem:
        assert "All measured non-null tuples must match" in str(problem),str(problem)
    else:
        raise AssertionError("Native orphaned tuple was accepted")
    out["orphanGuard"]={"blocked":True,"compared":720,"orphans":60}
    envelope=w.call(designer)
    correct_link=next(c for c in envelope["composites"] if c["source"].endswith(lines) and c["target"].endswith(products))
    consent=w.call(designer+"/relationships/"+correct_link["id"],dict(accept=True,revision=envelope["model"]["updatedAt"],reason="Independently confirmed all tariff join members"))
    assert consent["accepted"]
    out["approvedCorrectTuple"]={"compared":correct_link["comparedRows"],"orphans":correct_link["orphanRows"],"accepted":True}
out["automaticAccepted"]=sum(x["status"] in (1,"Accepted") for x in proposals)
out["rawCandidateRecall"]=len(correct)/len(truth)
out["rawCandidatePrecisionExcludingAmbiguousAndDeclaredControls"]=len(correct)/max(1,len(correct)+len(other-({key(declared)} if a.tuple_decoy else set())))
(a.output/"undocumented-results.json").write_text(json.dumps(out,indent=2));print("Measured undocumented candidates",len(correct),"/",len(truth),"ambiguous",len(got&ties),"additional",len(other))
