"""Compare observed metadata to independent fixture roles, keys, measures and labelled joins."""
from pathlib import Path
import argparse,json,collections
from progressive_warehouse import DOMAINS,LARGE_DOMAINS
p=argparse.ArgumentParser();p.add_argument("directory",type=Path);a=p.parse_args()
reports=[]
for domain in ("maintenance","research","transport","mixed50"):
    gold=json.loads((a.directory/(domain+".json")).read_text());token=gold['testId'];expected_dims,expected_facts=DOMAINS[domain]
    manifest=json.loads((a.directory/(domain+"-initial-manifest.json")).read_text())
    metrics=collections.defaultdict(lambda:{"correct":0,"total":0});errors=[];advice=[]
    def check(k,actual,expected,source):
        correct=actual==expected;metrics[k]["correct"]+=int(correct);metrics[k]["total"]+=1
        if not correct:errors.append({"check":k,"source":source,"actual":actual,"expected":expected})
    for t in manifest['tables']:
        name=t["sourceObject"].split(".")[-1].removeprefix(token)
        fact=name in expected_facts;assert fact or name in expected_dims
        s=t["semantics"]; pk="event_id" if fact else "code"
        check("Table role",s["role"],"Fact" if fact else "Dimension",name)
        check("Declared grain key",s["declaredSourceKey"],[pk],name)
        check("Grain description",s["grain"].lower(),"one row per "+pk,name)
        cs={c['sourceName']:c for c in s["sourceColumns"]};types={c['sources'][0][7:]:c['canonicalType'] for c in t['outputColumns']}
        check("Business identifier",cs[pk]['role'],"Identifier",name+"."+pk)
        check("Identifier aggregation",cs[pk]['aggregation'],"CountDistinct",name+"."+pk)
        if not fact:continue
        amount="settled_amount_usd";key=name+"."+amount
        check("Financial measure role",cs[amount]["role"],"Measure",key)
        check("Financial aggregation",cs[amount]["aggregation"],"Sum",key)
        check("Decimal precision",types[amount],"Decimal(16,2)",key)
        ds=LARGE_DOMAINS[name] if domain=="mixed50" else expected_dims
        for d in ds:
            ref=token+d+"_ref";check("Foreign key semantics",cs[ref]['role'],"ForeignKey",name+"."+ref)
        for edge in s['relationships']:
            check("Cardinality",edge["cardinality"],"ManyToOne",name+"→"+edge["targetSource"])
        if cs[amount].get("currencyCodeHint")!="USD":
            advice.append({"source":name+"."+amount,"physicalLabel":cs[amount]['businessName'],"explicitCurrencyHint":cs[amount].get("currencyCodeHint")})
    reports.append(dict(domain=domain,sourceTables=len(manifest["tables"]),categories=metrics,errors=errors,advisoryCurrencyGaps=advice,
                        correct=sum(x["correct"] for x in metrics.values()),total=sum(x["total"] for x in metrics.values())))
(a.directory/"gold-metadata-comparison.json").write_text(json.dumps({"scope":"Deterministic metadata assertions for the declared source DDL and independent gold. These checks are not a general AI benchmark.", "datasets":reports},indent=2))
for r in reports:print(r['domain'],r['correct'],r['total'])
