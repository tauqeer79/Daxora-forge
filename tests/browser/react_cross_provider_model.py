"""Exercise project engineering screens against the isolated PostgreSQL admissions fixture. Use DAXORA_DESIGNER_ORIGIN, DAXORA_DESIGNER_EVIDENCE, DAXORA_BROWSER_STATE and DAXORA_DESTINATION_ID."""
import re, time
import datetime
import decimal
import json
import os
from pathlib import Path
from urllib.parse import urlsplit
from uuid import UUID
from playwright.sync_api import sync_playwright

base = os.environ["DAXORA_DESIGNER_ORIGIN"].rstrip("/")
if urlsplit(base).hostname not in ("localhost", "127.0.0.1", "::1"):
    raise ValueError("Use an isolated local test project.")
prefix = "/api/warehouse/v1"
pw = sync_playwright().start()
browser = pw.chromium.launch(channel="chrome", headless=True)
ctx = browser.new_context(storage_state=os.environ["DAXORA_BROWSER_STATE"], viewport={"width":1440,"height":960})
p = ctx.new_page()
p.set_default_timeout(12000)
out = Path(os.environ["DAXORA_DESIGNER_EVIDENCE"])
out.mkdir(parents=True, exist_ok=True)
run = datetime.datetime.now(datetime.timezone.utc).strftime("%H%M%S")
target = str(UUID(os.environ["DAXORA_DESTINATION_ID"]))
source=target
base2=base;prefix=base+prefix
ev={'checks':[],'run':run}
def done(): browser.close();pw.stop()
def ok(label,result=True):assert result,label;ev['checks'].append(label)
def get(path):
 response=ctx.request.get(prefix+path);assert response.ok,(path,response.status);return response.json()
def send(path,data,method='POST'):
 token=get('/session');r=ctx.request.fetch(prefix+path,method=method,headers={token['headerName']:token['requestToken']},data=data);assert r.ok,(path,r.status,r.text()[:170]);return r.json() if r.status!=204 else None
def screen(path,heading):
 p.goto(base2+path);p.get_by_role('heading',name=heading,exact=True).first.wait_for();ok('Independent '+path.split('?')[0],p.locator('script[src*="_framework/blazor"]').count()==0)
def click(label):p.get_by_role('button',name=label,exact=True).first.click()
def wait(label):p.get_by_text(label,exact=False).first.wait_for()
import hashlib,subprocess,decimal,zipfile,io
def sql(q):return subprocess.check_output([os.environ['PSQL'],'-XAtq','-v','ON_ERROR_STOP=1','-c',q],text=True).strip()
def quote(s):return '"'+s.replace('"','""')+'"'
def execute(path):
 r=send(path+'/execute',{});deadline=time.monotonic()+120
 while time.monotonic()<deadline:
  row=next(s for s in get(path+'/history')['runs'] if s['id']==r['id'])
  if row['status'] in ('Succeeded','Failed','Cancelled'):return row
  time.sleep(.4)
 raise AssertionError('Worker timed out')
try:
 assert os.environ['PGHOST']=='127.0.0.1' and os.environ['PGDATABASE'].startswith('daxora_workflow_')
 csv='sequence_no,research_band\n801,indigo\n802,amber\n803,cyan\n';filename='research_register_'+run+'.csv';csvname='Research register '+run
 token=get('/session');up=ctx.request.post(prefix+'/connection-manager/csv/upload',headers={token['headerName']:token['requestToken']},multipart={'file':{'name':filename,'mimeType':'text/csv','buffer':csv.encode()}});assert up.ok
 file=up.json();ext=send('/connections',{'name':csvname,'connectorKey':'csv','role':1,'settings':{'file':file['token'],'originalName':file['originalName']}})
 csv_id=ext['id'];file_path=get('/connections/'+csv_id+'/objects')['objects'][0]['path']
 p.goto(base2+'/models/new?c='+source+'&o=public.holdout_venue');p.get_by_text('1 selected objects').wait_for()
 p.get_by_label('Source connection').select_option(csv_id);p.get_by_role('checkbox',name=re.compile(re.escape(file_path))).check()
 p.get_by_text('2 selected objects').wait_for();selected=p.locator('details').filter(has=p.get_by_text('2 selected objects'))
 ok('Model selection preserves the PostgreSQL object while adding a separate CSV connection',selected.get_by_text('public.holdout_venue',exact=True).count()==1 and csvname in selected.inner_text())
 row=selected.locator('li').filter(has_text=file_path);row.get_by_role('button',name='Remove').click()
 p.get_by_text('1 selected objects').wait_for();p.get_by_role('checkbox',name=re.compile(re.escape(file_path))).check()
 schema='designer_cross_'+run;p.get_by_label('Warehouse schema',exact=True).fill(schema);p.get_by_label('Destination connection').select_option(source);p.get_by_label('Reprofile selected objects').check()
 gov=p.get_by_label('Analyze with warehouse intelligence'); 
 if gov.is_enabled():gov.uncheck()
 p.get_by_label('Rows to read').select_option('');title='Independent cross-provider model '+run;p.get_by_label('Model name').fill(title)
 with p.expect_response(lambda r:r.request.method=='POST' and r.url.endswith('/discovery')) as ack:click('Start discovery')
 response=ack.value;assert response.ok;p.wait_for_url('**/models');p.goto(base2+'/pipelines');job=next(j['id'] for j in get('/jobs') if j['modelName']==title)
 end=time.monotonic()+180
 while time.monotonic()<end:
  j=next(j for j in get('/jobs') if j['id']==job)
  if j['status'] in ('Succeeded','Failed','Cancelled'):break
  time.sleep(.5)
 ok('Cross-provider discovery finishes after browser leaves the workbench',j['status']=='Succeeded' and j['targetConnectionId']==source and j['targetSchema']==schema)
 doc=get('/designer/models/'+j['modelId'])['model'];entities={(e['connectionId'],e['objectPath']):e for e in doc['entities']}
 ok('Result preserves both independent physical connector identities and no false join',set(entities)=={(source,'public.holdout_venue'),(csv_id,file_path)} and len(doc['relationships'])==0)
 counts={}
 for (cid,op),e in entities.items():
  physical=get('/designer/models/'+j['modelId']+'/entities/'+e['id']+'/physical');counts[op]=physical['rowsScanned']
 ok('Physical count matches each independently known dataset',counts=={file_path:3,'public.holdout_venue':2})
 ev.update(status='passed',job=job,model=j['modelId'],counts=counts,providers=['csv','postgresql'])
finally:
 (out/'designer-cross-provider-model.json').write_text(json.dumps(ev,indent=2));done()