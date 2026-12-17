"""Compare untouched review evidence and published data with the independently authored key."""
import json,sys,subprocess,os,re,collections
from decimal import Decimal
from pathlib import Path
folder=Path(sys.argv[1])
truth=json.loads(Path(__file__).with_name("expected.json").read_text())
def sql(q):
 return subprocess.run(['psql','-X','-qAt','-v','ON_ERROR_STOP=1','-h','127.0.0.1','-p',os.environ['PG_TEST_PORT'],'-U','postgres','-d','postgres'],
  input="begin read only;"+q+";commit;",text=True,capture_output=True,check=True).stdout.strip()
assert sql('show data_directory')==os.environ['PG_LAB_DIRECTORY'].replace(chr(92),'/')
def ident(name):return '"'+name.replace('"','""')+'"'
def key(n):return n if n.endswith('.csv') else n.split('.')[-1]
def links(m):
 ids={e['Id']:key(e['ObjectPath']) for e in m['Entities']}
 edges={}
 for r in m['Relationships']:
  if r['Status']=='Rejected':continue
  pairs=r.get('JoinColumns') or [dict(Source=r['FromColumn'],Target=r['ToColumn'])]
  edges[ids[r['FromEntityId']]+'.'+'+'.join(p['Source'] for p in pairs)+'='+ids[r['ToEntityId']]+'.'+'+'.join(p['Target'] for p in pairs)]=r['Status']
 for r in m.get('CompositeCandidates',[]):
  if r['Status']=='Rejected':continue
  pairs=r['Columns']
  edges[key(r['Source'])+'.'+'+'.join(p['Source'] for p in pairs)+'='+key(r['Target'])+'.'+'+'.join(p['Target'] for p in pairs)]=r['Status']
 return edges
score={}
for case,e in truth.items():
 d=folder/case
 def read(k):return json.loads((d/(k+'.json')).read_text(encoding='utf-8-sig'))
 if not (d/'review.json').exists():continue
 review=read('review')
 raw=read('raw')
 rs=links(raw);expected=set(e['edges'])
 accepted={k for k,v in links(read('applied')).items() if v=='Accepted'} if (d/'applied.json').exists() else set()
 score[case]=r=dict(expected=sorted(expected),found=sorted(rs),accepted=sorted(accepted),false=sorted(set(rs)-expected),
  missing=sorted(expected-set(rs)),wrong_accepted=sorted(accepted-expected),checks=[],physical=[],net={},scheduled=(d/'refresh.json').exists())
 def check(kind,table,result,actual):
  r['checks'].append([kind,table,bool(result),str(actual)])
 loads={key(t['Source']):t for t in review['Loads'] if t['Role']!='Aggregate'}
 choices={key(next(x['ObjectPath'] for x in raw['Entities'] if x['Id']==c['EntityId']))+'.'+c['Source'] for c in review['Choices'] if c['Action']=='Trim'}
 for c in e['clean']:check('cleansing',c,c in choices,sorted(choices))
 manifest=read('refresh') if r['scheduled'] else read('manifest') if (d/'manifest.json').exists() else {'Tables':[]}
 actual={key(t['SourceObject']):t for t in manifest['Tables'] if t['Semantics']['Role']!='Aggregate'}
 for table,(role,grain,attr,measure,op,n,*net) in e['tables'].items():
  plan=loads.get(table,{})
  check('role',table,plan.get('Role')==role,plan.get('Role'))
  check('grain',table,all(c.lower() in plan.get('Grain','').lower() for c in grain.split('+')),plan.get('Grain'))
  check('refresh',table,plan.get('LoadMode')=='Full',plan.get('LoadMode'))
  check('complete',table,table in actual,table in actual)
  if table not in actual:continue
  t=actual[table]
  sc={x['SourceName']:x for x in t['Semantics']['SourceColumns']}
  check('readable label',table,all(sc.get(x,{}).get('BusinessName') and '_' not in sc[x]['BusinessName'] for x in [measure,attr]),sc.get(measure,{}).get('BusinessName'))
  check('semantic',table,sc.get(attr,{}).get('Role') in (('Attribute','Text') if role=='Dimension' else ('Date',)),sc.get(attr,{}).get('Role'))
  if role=='Fact':check('measure',table,sc.get(measure,{}).get('Aggregation')==op,sc.get(measure,{}).get('Aggregation'))
  cols={s[7:]:o['Name'] for o in t['OutputColumns'] for s in o['Sources'] if s.startswith('source.')}
  schema=t['DestinationSchema']
  if not schema.startswith('case_'):schema=read('review')['Loads'][0]['Schema']
  assert re.fullmatch('case_[a-z]+_[a-f0-9]{6}',schema)
  name=ident(schema)+'.'+ident(t['DestinationTable'])
  def column(c):return ident(cols[c])
  if not all(k in cols for k in grain.split('+')+[attr,measure]):
   r['physical'].append([table,False,'Missing expected columns']);continue
  keys=','.join(column(s) for s in grain.split('+'))
  observed=sql(f'select count(*),count(distinct ({keys})) from {name}')
  r['physical'].append([table,observed==f'{n}|{n}',observed])
  coltypes=json.loads(sql(f"select json_object_agg(attname,format_type(atttypid,atttypmod)) from pg_attribute where attrelid='{name}'::regclass and attnum>0 and not attisdropped"))
  dtype=coltypes[cols[attr]]
  mtype=coltypes[cols[measure]]
  check('physical type',table,(dtype.startswith(('text','character')) if role=='Dimension' else dtype=='date' and mtype.startswith(('numeric','bigint','integer','smallint'))),dtype+' / '+mtype)
  if net:
   where=f'where {column(attr)}=(select max({column(attr)}) from {name})' if op=='None' else ''
   total=sql(f'select sum({column(measure)}) from {name} {where}')
   r['net'][table]=[net[0],total,Decimal(total)==Decimal(net[0])]
  if table+'.'+attr in e['clean']:
   r.setdefault('untrimmed',{})[table]=int(sql(f'select count(*) from {name} where btrim({column(attr)})<>{column(attr)}'))
 print(case,'edges',len(expected&set(rs)),len(expected),'false',len(r['false']),'accepted errors',len(r['wrong_accepted']),'physical',r['physical'],'net',r['net'])
(folder/'score.json').write_text(json.dumps(score,indent=2))
groups=collections.defaultdict(list)
for r in score.values():
 for cat,table,ok,v in r['checks']:groups[cat].append(ok)
print({k:(sum(v),len(v)) for k,v in groups.items()})
