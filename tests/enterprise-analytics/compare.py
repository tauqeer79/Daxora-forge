"""Compare views on one validated Daxora release. Only temp objects and read-only SELECT statements."""
import json,os,re,statistics,subprocess,sys
from pathlib import Path
def pg(sql):
    return subprocess.run(['psql','-X','-qAt','-v','ON_ERROR_STOP=1','-h','127.0.0.1','-p',os.environ['PG_TEST_PORT'],'-U','postgres','-d','postgres'],
                          input=sql,text=True,capture_output=True,check=True).stdout.strip()
assert pg('show data_directory;')==os.environ['PG_LAB_DIRECTORY'].replace(chr(92),'/')
folder=Path(sys.argv[1])
s=Path(sys.argv[2]).read_text(encoding='utf-8-sig')
assert '1 passed, 0 failed' in s
schema=re.search(r'destination=(serve_[0-9a-f]{8})',s)[1]
n=int(re.search(r'destination=\w+ rows=(\d+)',s)[1])
release=pg(f"select publication_id from {schema}.daxora_warehouse_publications_v1 where is_active;")
assert re.fullmatch('[0-9a-f-]{36}',release)
physical='dx_release_'+release.replace('-','')
metadata=json.loads(pg(f"select manifest from {schema}.daxora_warehouse_publications_v1 where is_active;"))
detail_table,=[t['destinationTable'] for t in metadata['tables'] if t['semantics']['role']=='Fact']
levels={t['semantics']['summary']['timeLevel']:t['destinationTable'] for t in metadata['tables'] if t['semantics'].get('summary')}
tables=[detail_table]+[levels[p] for p in ('day','month','quarter')]
assert all(re.fullmatch('[A-Za-z_0-9]+',t) for t in tables)
sizes={t:int(pg(f"""select pg_total_relation_size('{physical}."{t}"');""")) for t in tables}
results=[]
for period,table in zip(['day','month','quarter'],tables[1:]):
    col='"'+period.title()+'"'
    records=int(pg(f'select count(*) from {schema}."{table}";'))
    for condition in ['true',"zone='Coast'"]:
        detail=f"""select date_trunc('{period}',service_date)::date,zone,sum(fare),count(*) from {schema}."{detail_table}" where {condition} group by 1,2"""
        summary=f"""select {col},zone,"Sum_fare","Row_Count" from {schema}."{table}" where {condition}"""
        diff=pg(f"""with a as ({detail}),b as ({summary}) select count(*) from ((table a except all table b) union all (table b except all table a)) z;""")
        assert diff=='0',(period,condition,diff)
        series={}
        for key,query in [('detail',detail),('summary',summary)]:
            raw=pg('begin read only;set local max_parallel_workers_per_gather=2;'+
                   ('EXPLAIN (ANALYZE,BUFFERS,FORMAT JSON) '+query+';\n')*12+'commit;')
            scans=[]
            while raw:
                obj,pos=json.JSONDecoder().raw_decode(raw)
                raw=raw[pos:].lstrip()
                scans.append(obj[0])
            assert len(scans)==12
            ms=[x['Execution Time'] for x in scans]
            p50=statistics.median(ms[1:])
            p95=statistics.quantiles(ms[1:],n=100,method='inclusive')[94]
            series[key]={'first_ms':ms[0],'warm_p50_ms':p50,'warm_p95_ms':p95,'all_ms':ms,'plan':scans[0]['Plan'],'query':query}
        results.append(dict(period=period,where=condition,detail=n,groups=records,summary_bytes=sizes[table],runs=series))
        print(n,period,condition,records,*[series[k]['warm_p50_ms'] for k in series])
(folder/f'bench-{n}.json').write_text(json.dumps(dict(detail_bytes=sizes[tables[0]],schema=schema,results=results),indent=2))
(folder/f'manifest-{n}.json').write_text(json.dumps(metadata,indent=2))

