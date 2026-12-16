# Read-only check for the isolated local QA databases. Requires psql and PGPASSWORD.
from pathlib import Path
from collections import Counter
import subprocess,json,os,sys
from decimal import Decimal
u=Path(__file__).parent
def sql(db,s):
 return subprocess.check_output(['C:/Program Files/PostgreSQL/18/bin/psql.exe','-X','-h','127.0.0.1','-p','55487','-U','daxora','-d',db,'-v','ON_ERROR_STOP=1','-At','-c',s],text=True).strip()
def ident(s):return '"'+s.replace('"','""')+'"'
for case,dest,fact,amount,expect,expected in [('print','ux8_review','invoices','amount_aed','115.45',{'studios':2,'invoices':3}),('supply','ux8_supply_dest','receipts','cost_aed','73.60',{'receipts':4,'products':2,'suppliers':2,'depots':2})]:
 out=u
 m=json.loads((out/(case+'-columns.json')).read_text())
 assert len(m['tables'])==len(expected)
 report={}
 for table in m['tables']:
  src=table['sourceObject'].split('.')[-1]
  target=ident(table['destinationSchema'])+'.'+ident(table['destinationTable'])
  columns=sql('ux8_'+case,"select column_name from information_schema.columns where table_schema='public' and table_name='"+src+"' order by ordinal_position").splitlines()
  names={c['sources'][0].split('.')[-1]:c['name'] for c in table['outputColumns']}
  assert set(names)==set(columns),(names,columns)
  def rows(db,tab,cols):
   return Counter(sql(db,'select json_build_array('+','.join(map(ident,cols))+') from '+tab).splitlines())
  a=rows('ux8_'+case,'public.'+ident(src),columns)
  b=rows(dest,target,[names[c] for c in columns])
  assert sum(a.values())==expected[src] and a==b,(src,a,b)
  assert table['rowsRejected']==0 and table['reconciled']
  report[src]=dict(table=target,rows=sum(a.values()),columns=names,missing=sum((a-b).values()),extra=sum((b-a).values()))
  if src==fact:
   for db,t,c in [('ux8_'+case,'public.'+ident(src),amount),(dest,target,names[amount])]:
    assert Decimal(sql(db,'select sum('+ident(c)+') from '+t))==Decimal(expect)
   report[src]['total']=expect
 for src in expected:
  if src==fact:continue
  key=next(c for c in report[src]['columns'] if c.endswith('_id'))
  f=report[fact];d=report[src]
  join=' from '+f['table']+' f left join '+d['table']+' d on f.'+ident(f['columns'][key])+'=d.'+ident(d['columns'][key])
  count,matched,total=sql(dest,'select count(*),count(d.'+ident(d['columns'][key])+'),sum(f.'+ident(f['columns'][amount])+')'+join).split('|')
  assert int(count)==int(matched)==expected[fact] and Decimal(total)==Decimal(expect)
  d['matchedFacts']=int(matched)
 assert report==json.loads((out/(case+'-rows.json')).read_text())
 print(case,expect,'PASS')
