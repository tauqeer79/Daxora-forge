# Read-only comparison of the isolated service databases using PostgreSQL 18.
from pathlib import Path
from collections import Counter
import subprocess,json,os,sys
from decimal import Decimal
u=Path(__file__).parent
def sql(db,s):
 return subprocess.check_output(['C:/Program Files/PostgreSQL/18/bin/psql.exe','-X','-h','127.0.0.1','-p','55487','-U','daxora','-d',db,'-v','ON_ERROR_STOP=1','-At','-c',s],text=True).strip()
def ident(s):return '"'+s.replace('"','""')+'"'
out=u
m=json.loads((out/'manifest.json').read_text())
checks={}
for t in m['tables']:
 source=t['sourceObject'].split('.')[-1]
 cols=sql('ux9_service',"select column_name from information_schema.columns where table_schema='public' and table_name='"+source+"' order by ordinal_position").splitlines()
 mapping={c['sources'][0].split('.')[-1]:c['name'] for c in t['outputColumns']}
 assert set(cols)==set(mapping)
 def scan(db,table,columns):
  return Counter(sql(db,'select json_build_array('+','.join(map(ident,columns))+') from '+table).splitlines())
 a=scan('ux9_service','public.'+ident(source),cols)
 b=scan('ux9_target','warehouse.'+ident(t['destinationTable']),[mapping[x] for x in cols])
 print(source,sum(a.values()),sum(b.values()),'missing',sum((a-b).values()),'extra',sum((b-a).values()))
 assert a==b,(a-b,b-a)
 checks[source]=sum(a.values())
assert sum(checks.values())==21
a=sql('ux9_service','select count(*),count(distinct entry_no),sum(charge_aed),sum(labor_mins::int),count(distinct change_seq) from repair_charges')
b=sql('ux9_target','''select count(*), count(distinct "Entry_Number"),sum("Charge_Amount_AED"),sum("Labor_Minutes"::int),count(distinct "Change_Sequence") from warehouse."Fact_RepairCharges" f join warehouse."Dim_Mechanics" m on f."Performed_By_Worker_Key"=m."Worker_Key" join warehouse."Dim_ServiceTypes" t using ("Task_Code") join warehouse."Dim_Workshops" w using ("Shop_Number")''')
assert a==b=='8|8|442.00|365|8',(a,b)
print('joined',b)
x=sql('ux9_service','select shop_no,btrim(branch_label) from workshops order by 1')
y=sql('ux9_target','select "Shop_Number","Branch_Label" from ux9_scratch."CleanWorkshops" order by 1')
assert x==y
print('scratch',y)
print('original padded',sql('ux9_target','select count(*) from warehouse."Dim_Workshops" where "Branch_Label"<>btrim("Branch_Label")'))
print('month',sql('ux9_target','''select date_trunc('month',"Charged_On_Date")::date,sum("Charge_Amount_AED") from warehouse."Fact_RepairCharges" group by 1 order by 1'''))
