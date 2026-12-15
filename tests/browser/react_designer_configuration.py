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
 model=str(UUID(os.environ["DAXORA_MODEL_ID"]))
 p.goto(base2+'/models/'+model);p.locator('.react-flow__node').first.wait_for();click('Expand columns')
 ok('Graph expands metadata for actual source entities',p.locator('.designer-graph-column').count()>=10)
 p.get_by_text('Physical schema and key evidence',exact=False).first.click()
 tech=p.locator('details').filter(has=p.get_by_role('columnheader',name='Declared key',exact=True)).last
 ok('Real profile evidence and declared primary key shown',tech.get_by_role('cell',name='PK',exact=True).count()>=1)
 e=get('/designer/models/'+model)['model']['entities'][0];meta=get('/designer/models/'+model+'/entities/'+e['id']+'/physical');ok('Technical evidence omits source data values',meta['rowsScanned']==4 and any(c['primary'] for c in meta['columns']) and all('samples' not in c for c in meta['columns']))
 schema='designer_forms_'+run
 doc=send('/designer/pipelines/prepare',{'connection':source,'objectPath':'public.holdout_venue','destination':source,'schema':schema,'table':'venue','name':'Connection forms '+run})['design']
 pid=send('/designer/pipelines',doc)['id'];ev['pipeline']=pid;p.goto(base2+'/pipelines/'+pid);p.locator('.react-flow__node').first.wait_for()
 click('Preview source rows');p.locator('section.designer-source tbody tr').first.wait_for();ok('Native object preview displays two real rows',p.locator('section.designer-source tbody tr').count()==2)
 click('Close preview');p.get_by_label('Read from').select_option('query');query='SELECT house_code, auditorium FROM public.holdout_venue ORDER BY house_code'
 p.get_by_role('textbox',name='Read-only SQL query').fill(query);click('Use source and load columns');p.get_by_role('button',name='Refresh columns from source').wait_for()
 click('Validate');wait('passed compiler validation');click('Save pipeline');wait('Saved version 2')
 before=get('/designer/pipelines/'+pid)['design'];ok('Query mode persists actual SELECT source with native mappings',before['source']['query']==query and len(before['columns'])==2)
 p.get_by_label('Description',exact=True).fill('Native query replay');click('Refresh columns from source');wait('Source columns loaded.');click('Save pipeline');wait('Saved version')
 after=get('/designer/pipelines/'+pid)['design'];ok('Refreshing native schema preserves all saved mappings',after['columns']==before['columns'] and after['description']=='Native query replay')
 # Scope the draft to the instructions and fixture column names. No source rows are shared.
 p.get_by_label('Describe a transformation',exact=True).fill('Keep only the first row using a Limit transformation.');p.get_by_role('button',name='Draft steps for review').click()
 p.get_by_role('button',name='Apply reviewed steps').wait_for(timeout=180000)
 ok('On-premises suggestion leaves saved pipeline unchanged',len(get('/designer/pipelines/'+pid)['design']['steps'])==0)
 click('Apply reviewed steps');click('Validate');wait('passed compiler validation')
 click('Save pipeline');wait('Saved version');draft=get('/designer/pipelines/'+pid)['design']['steps']
 ok('Reviewed and compiled on-premises suggestion is an executable Limit of one',len(draft)==1 and draft[0]['kind']==19 and draft[0]['limit']==1)
 ev['status']='passed'
finally:
 (out/'designer-configuration-browser.json').write_text(json.dumps(ev,indent=2));print(ev);done()