"""Independent fixed-source truth for this exercise only. Run with PGPORT and PGPASSWORD set for the private cluster."""
import os,subprocess,collections,json
from decimal import Decimal as D
def query(db,sql):
 r=subprocess.run(['psql','-X','-h','127.0.0.1','-p',os.environ['PG_TEST_PORT'],'-U','postgres','-d',db,'-v','ON_ERROR_STOP=1','-Atc',sql],check=True,encoding='utf8',capture_output=True)
 return r.stdout.strip()
assert os.path.normcase(os.path.abspath(query('postgres','show data_directory')))==os.path.normcase(os.path.abspath(os.environ['PG_LAB_DIRECTORY']))
def rows(db,table):
 return json.loads(query(db,f"""select json_agg(t) from (select * from {table}) t"""),parse_float=D)
def bag(data):return collections.Counter(tuple(r.values()) for r in data)
def check(db,table,truth):
 actual=rows('output_'+db,'warehouse."'+table+'"')
 assert bag(actual)==collections.Counter(truth),(db,table,bag(actual)-collections.Counter(truth),collections.Counter(truth)-bag(actual))
 print(db,table,len(actual),'match')
 return actual
for src,tgt,trim in [('properties','Dim_Properties','complex_label'),('statements','Fact_UtilityStatements',None),('charges','Fact_UtilityCharges',None),('meter_readings','Fact_MeterReadings',None),('notes','Ref_Notes','memo')]:
 source=rows('utility_private','heat.'+src)
 if trim:
  for r in source:r[trim]=r[trim].strip()
 data=check('thermal',tgt,[tuple(r.values()) for r in source])
 if src in ['statements','charges']:
  net=sum(list(r.values())[3] for r in data)
  assert net==D('188.80')
  print('  independent net',net)
check('museum','Dim_Galleries',[(381,'  Rare Maps '),(387,'Minerals'),(391,'Bronze')])
check('museum','Fact_Entries',[(420+i,c,'2025-10-'+str(10+i),D(v)) for i,(c,v) in enumerate([(381,'12.25'),(387,'12.25'),(391,'20'),(381,'10'),(387,'-5')])])
check('freight','Fact_Waybills',[('C0'+str(i),n,D(v),'2025-10-0'+str(min(i,3))) for i,(n,v) in enumerate([('Gulf Road','25.25'),('Delta','25.25'),('Delta','30.00'),('Gulf Road','-0.75')],1)])
check('avionics','Dim_Airframes',[('A',10,'  Coastal  '),('A',12,'Hills'),('B',10,'Plateau'),('B',12,'Dunes')])
check('avionics','Dim_Hangars',[(501,'West'),(503,'East'),(509,'North')])
check('avionics','Fact_ServicingEvents',[(k,c,t,b,'2025-10-'+day,D(m),i) for i,(k,c,t,b,day,m) in enumerate([(910,'A',10,501,'01','85.50'),(911,'B',10,501,'02','12.25'),(914,'A',12,503,'02','12.25'),(918,'B',12,509,'15','16.10'),(924,'A',10,503,'20','-5')],41)])
for db in ['thermal','museum','avionics','freight']:
 result=query('output_'+db,'select count(*),count(*) filter(where is_active),max(validated_at) from warehouse.daxora_warehouse_publications_v1')
 assert result.split('|')[1]=='1'
 print(db,result)

