import os,subprocess,collections
import re,sys
if not __debug__: raise RuntimeError('Assertions required')
schema=sys.argv[1]
if not re.fullmatch('care_[a-f0-9]{10}',schema): raise ValueError('Expected isolated generated schema')
late='--late' in sys.argv
def data(db,q):
 return subprocess.check_output(['psql','-X','-h','127.0.0.1','-p','55638','-U','care_etl','-d','care_'+db,'-At','-v','ON_ERROR_STOP=1','-c',q],text=True).splitlines()
for target,q in [('Dim_Suppliers','select supplier_key,btrim(trading_name) from suppliers'),('Dim_Clinics','select * from clinics'),('Ref_Alerts','select * from alerts'),('Fact_DeliveryCosts','select * from deliveries'),('Agg_DeliveryCostsMonthly',"select receiving_office,fulfilled_by,date_trunc('month',received_on)::date,sum(net_cost_aed),count(*) from deliveries group by 1,2,3")]:
 source=data('supplies',q)
 actual=data('analytics',f'select * from {schema}."{target}"')
 assert collections.Counter(actual)==collections.Counter(source),(target,source,actual)
 print(target,len(actual),'match')
s=data('supplies','select count(*),count(distinct delivery_key),sum(net_cost_aed) from deliveries')
v=data('analytics',f'select count(*),count(distinct "Delivery_Key"),sum("Net_Cost_AED") from {schema}."Fact_DeliveryCosts" join {schema}."Dim_Clinics" on "Receiving_Clinic_Key"="Clinic_Key" join {schema}."Dim_Suppliers" on "Fulfilling_Supplier_Key"="Supplier_Key"')
a=data('analytics',f'select sum("Row_Count"),sum("Sum_Net_Cost_AED") from {schema}."Agg_DeliveryCostsMonthly"')
print(s,v,a)
assert s==v==(['9|9|484.79'] if late else ['8|8|479.00'])
assert a==(['9|484.79'] if late else ['8|479.00'])
