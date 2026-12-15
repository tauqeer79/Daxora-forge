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
from uuid import uuid4
def shape(row):
 cells=[s.strip() for s in row.locator('td').all_text_contents()]
 href=row.locator('a').first.get_attribute('href').split('?')[0]
 return (href,cells[1],cells[2],cells[3],cells[4],cells[5].lower() in ('on','enabled','active'))
def table():
 return sorted(shape(r) for r in p.locator('table.data tbody tr').all())
try:
 schema='designer_catalog_compare_'+run
 label='Isolated route parity '+run
 doc=send('/designer/pipelines/prepare',{'connection':source,'objectPath':'public.holdout_venue','destination':source,'schema':schema,'table':'venue','name':label})['design']
 def step(kind,name,**v):return {'id':str(uuid4()),'kind':kind,'name':name,'enabled':True,**v}
 doc['steps']=[step(19,'Route cap '+run,limit=2),step(12,'Route count '+run,aggregates=[{'output':'NumberOfVenues','function':1,'column':None}]),step(16,'Disabled pivot '+run,enabled=False)]
 pid=send('/designer/pipelines',doc)['id'];ev['fixture_pipeline']=pid;rows=get('/designer/catalog/steps')
 for path,heading,n in [('/transformations','Transformations',1),('/aggregations','Aggregations',2)]:
  p.goto(base2+path+'?classic=1');p.get_by_role('heading',name=heading,exact=True).wait_for();p.get_by_role('link',name=label,exact=True).first.wait_for();p.wait_for_timeout(750);p.get_by_role('searchbox').fill(label);p.wait_for_function('(n)=>document.querySelectorAll("table.data tbody tr").length===n',arg=n);expected=table()
  p.get_by_role('searchbox').fill('zero-such-route-entry');p.get_by_text('No steps of this kind yet.',exact=False).wait_for()
  p.goto(base2+path);p.get_by_role('heading',name=heading,exact=True).wait_for();p.get_by_label('Search steps').fill(label);p.wait_for_function('(n)=>document.querySelectorAll("table.data tbody tr").length===n',arg=n)
  actual=table();ok(heading+' original and React match each pipeline, ordinal, name, type, description and state',expected==actual)
  p.get_by_label('Search steps').fill('zero-such-route-entry');p.get_by_text('No matching steps.').wait_for()
  p.get_by_label('Search steps').fill(label);p.get_by_role('link',name=label,exact=True).first.click();p.get_by_role('heading',name=label,exact=True).wait_for()
  s=next(v for v in rows if v['pipelineId']==pid and v['index']==int(expected[0][1]))
  ok(heading+' opens the actual saved pipeline and specific transformation',p.url.split('?')[0].endswith('/pipelines/'+pid) and p.get_by_label('Step name',exact=True).input_value()==s['name'])
  p.goto(base2+path);p.get_by_role('link',name=re.compile('New.*pipeline',re.I)).first.click();p.wait_for_url('**/pipelines/new');ok(heading+' creation action opens working pipeline designer',p.get_by_role('heading',name='New pipeline',exact=True).count()>0)
  ev[path]={'expected':expected,'actual':actual}
 ev['status']='passed'
finally:
 (out/'catalog-parity-browser.json').write_text(json.dumps(ev,indent=2));print(ev);done()