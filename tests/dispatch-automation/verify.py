import os,subprocess,sys,json
from pathlib import Path
from collections import Counter
if not __debug__: raise RuntimeError("Assertions must be enabled")
u=Path.cwd()
def rows(db,q):
 return subprocess.check_output([os.environ.get('PSQL','psql'),'-X','-h','127.0.0.1','-p',os.environ['TEST_PGPORT'],'-U',os.environ['TEST_PGUSER'],'-At','-v','ON_ERROR_STOP=1','-d',db,'-c',q],text=True).splitlines()
def src(q):return rows('ua10_dispatch',q)
def dst(q):return rows('ua10_analytics',q)
pairs=[
('depots','select depot_id,btrim(depot_label),storage_capacity::bigint,opened_date::date from depots','select * from warehouse."Dim_Depots"'),
('carriers','select * from carriers','select * from warehouse."Dim_Carriers"'),
('notes','select * from handling_notes','select * from warehouse."Ref_HandlingNotes"'),
('fact','select * from shipments','select * from warehouse."Fact_Shipments"'),
('summary',"select depot_id,handled_by,date_trunc('month',shipped_on)::date,sum(freight_amount_aed),count(*) from shipments group by 1,2,3",'select * from warehouse."Agg_ShipmentsMonthly"')]
report={}
for key,q,w in pairs:
 a,b=Counter(src(q)),Counter(dst(w))
 assert a==b,(key,a-b,b-a)
 report[key]=sum(a.values())
totals=src('select count(*),sum(freight_amount_aed) from shipments')
assert totals==dst('select count(*),sum("Freight_Amount_AED") from warehouse."Fact_Shipments" f join warehouse."Dim_Carriers" c on f."Handled_By_Carrier_Key"=c."Carrier_Key" join warehouse."Dim_Depots" d using ("Depot_ID")')==dst('select sum("Row_Count"),sum("Sum_Freight_Amount_AED") from warehouse."Agg_ShipmentsMonthly"')
report['rows_and_amount']=totals[0]
report['types']=dst("select column_name,data_type,numeric_precision,numeric_scale from information_schema.columns where table_schema='warehouse' and table_name in ('Dim_Depots','Fact_Shipments','Agg_ShipmentsMonthly') order by column_name")
report['active']=dst('select publication_id from warehouse.daxora_warehouse_publications_v1 where is_active')
print(report['active'],totals,report['summary'])
print(json.dumps(report,indent=2))

