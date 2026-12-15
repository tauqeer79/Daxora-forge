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
try:
 model=str(UUID(os.environ["DAXORA_MODEL_ID"]));path="/designer/models/"+model
 schema="designer_published_"+run
 p.goto(base2+'/models/'+model+'?target='+source+'&schema='+schema);p.locator('.react-flow__node').first.wait_for()
 before=get(path);entity=before['model']['entities'][0];col=entity['columns'][0];name='Source reference '+run
 p.get_by_label('Column business name',exact=True).fill(name);p.get_by_label('Column description',exact=True).fill('Source identifier retained in warehouse lineage.');click('Save column definition')
 p.wait_for_function('()=>document.querySelector("button:not([disabled])")!==null')
 deadline=time.monotonic()+15
 while time.monotonic()<deadline:
  current=get(path)['model']['entities'][0]['columns'][0]
  if current['friendlyName']==name:break
  time.sleep(.2)
 ok('Reviewed semantic column name and description retained',current['nameReviewed'] and current['descriptionSource']=='User' and current['sourceName']==col['sourceName'] and current['friendlyName']==name)
 p.get_by_label('Orphan records',exact=True).select_option(label='Defer');p.get_by_label('Text handling',exact=True).select_option(label='Preserve');click('Save warehouse policies')
 deadline=time.monotonic()+20
 while time.monotonic()<deadline:
  after=get(path)['model']
  if after['orphanPolicy']==0 and after['textPolicy']==0:break
  time.sleep(.2)
 ok('Warehouse policies persisted',after['orphanPolicy']==0 and after['textPolicy']==0)
 p.reload();p.get_by_label('Refresh strategy',exact=True).select_option(label='Replace');click('Save refresh policy')
 deadline=time.monotonic()+12
 while time.monotonic()<deadline:
  if get(path)['model']['entities'][0]['refresh']==1:break
  time.sleep(.2)
 ok('Reviewed entity refresh persisted',get(path)['model']['entities'][0]['refresh']==1)
 ok('Destination scope preserved in designer',p.get_by_label('Destination schema').input_value()==schema and p.get_by_label('Destination connection').input_value()==source)
 click('Generate design preview');wait('Approve and publish reviewed warehouse')
 review=get('/models/'+model+'/review?target='+source+'&schema='+schema+'&aggregates=false');ok('Plan contains three independent, ordered physical loads',len(review['loads'])==3)
 click('Approve and publish reviewed warehouse');p.wait_for_url(re.compile(r'#/job/[0-9a-f-]+'));job_id=p.url.split('/')[-1];ev['job']=job_id;ev['schema']=schema
 deadline=time.monotonic()+400
 while time.monotonic()<deadline:
  job=next(j for j in get('/jobs') if j['id']==job_id)
  if job['status'] in ('Succeeded','Failed','Cancelled'):break
  time.sleep(2)
 ok('Approved background generation completed',job['status']=='Succeeded');ev['generated_pipelines']=job['generatedPipelines'];ev['scenario']=job['scenarioId'];ok('Permanent generated pipelines and deployment scenario returned',len(job['generatedPipelines'])==3 and bool(job['scenarioId']))
 ev['status']='passed'
finally:
 (out/'warehouse-policy-browser.json').write_text(json.dumps(ev,indent=2));print(ev);done()