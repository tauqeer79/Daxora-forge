from progressive_warehouse import Workflow
import argparse,json
from pathlib import Path
p=argparse.ArgumentParser();p.add_argument("--state",type=Path,required=True);p.add_argument("--url",required=True);p.add_argument("--output",type=Path,required=True);a=p.parse_args();api=Workflow(a.url,a.state)
out=[]
for domain in ("maintenance","research","transport","mixed50"):
    proof=json.loads((a.output/(domain+".json")).read_text());records=[]
    previous=api.call("/publications/"+proof["stages"][-1]["publication"]+"/versions")
    for st in proof["stages"]:
        m=json.loads((a.output/(domain+"-"+st["stage"]+"-manifest.json")).read_text())
        ts=m["tables"];storage=next(v["storageBytes"] for v in previous if v["id"]==st["publication"])
        records.append(dict(stage=st["stage"],seconds=st["seconds"],storedBytes=storage,tables=len(ts),rowsWritten=sum(t["rowsWritten"] for t in ts),aggregateTableExecutionSeconds=round(sum(t["executionSeconds"] for t in ts),4),maxReportedAgentMemoryMb=max(t["agentPeakMemoryMb"] for t in ts)))
    out.append(dict(domain=domain,expectedEdges=proof["expectedEdges"],discoverySeconds=proof["discoverySeconds"],selectedSourceTables=len(proof["sourceTables"]),totalRetainedStorageBytes=sum(v["storageBytes"] for v in previous if v["retained"]),freshReleases=records))
(a.output/"release-metrics.json").write_text(json.dumps(out,indent=2));print("Stored metrics for four fixtures.")
