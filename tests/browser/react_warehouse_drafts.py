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
model=str(UUID(os.environ["DAXORA_MODEL_ID"]))
import subprocess
def sql(q): return subprocess.check_output([os.environ["PSQL"],"-XAtq","-v","ON_ERROR_STOP=1","-c",q],text=True).strip()
try:
 assert os.environ["PGHOST"]=="127.0.0.1" and os.environ["PGDATABASE"].startswith("daxora_workflow_")
 schema="designer_draft_"+run
 p.goto(base2+'/models/'+model+'?target='+source+'&schema='+schema);p.locator('.react-flow__node').first.wait_for()
 click('Generate design preview');wait('Queue editable drafts')
 review=get('/models/'+model+'/review?target='+source+'&schema='+schema+'&aggregates=false')
 for load in review['loads']:
  element=p.locator('details').filter(has=p.locator('summary',has_text=schema+'.'+load['table'])).first
  element.locator('summary').click()
  text=element.inner_text()
  for rule in load['checks']+load['transformations']:
   assert rule in text,rule
 ok('Every reviewed physical load displays canonical transformations and checks',len(review['loads'])==3)
 click('Queue editable drafts');p.wait_for_url(re.compile(r'#/job/[0-9a-f-]+'));job_id=p.url.split('/')[-1]
 deadline=time.monotonic()+150
 while time.monotonic()<deadline:
  job=next(j for j in get('/jobs') if j['id']==job_id)
  if job['status'] in ('Succeeded','Failed','Cancelled'):break
  time.sleep(1)
 ok('Draft-only generation succeeded',job['status']=='Succeeded')
 ok('Three permanent editable draft pipelines returned',len(job['generatedPipelines'])==3)
 ok('Draft generation did not create a physical destination schema',sql("select count(*) from pg_namespace where nspname='"+schema+"'")=='0')
 ev.update(status='passed',job=job_id,schema=schema,pipelines=job['generatedPipelines'])
finally:
 (out/'designer-draft-generation.json').write_text(json.dumps(ev,indent=2));done()