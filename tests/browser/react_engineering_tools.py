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
 screen('/discovery','Source discovery')
 p.get_by_label('Source connection').select_option(source);click('Discover objects')
 p.get_by_label('Search objects').fill('public.holdout_venue');click('public.holdout_venue');click('Preview data');p.get_by_role('heading',name='Preview',exact=True).wait_for()
 preview_section=p.locator('section').filter(has=p.get_by_role('heading',name='Preview',exact=True))
 ok('Live source preview renders exactly two venue rows',preview_section.last.locator('table').last.locator('tbody tr').count()==2)
 screen('/catalog','Data catalog');p.get_by_label('Search catalog').fill('public.holdout_venue');p.locator('table a').first.click()
 p.get_by_role('heading',name='Business definition',exact=True).wait_for()
 ok('Catalog item URL retains exact source identity','o=public.holdout_venue' in p.url)
 p.get_by_label('Owner',exact=True).fill('Fixture reviewer '+run);click('Save');wait('Saved.')
 p.reload();p.get_by_label('Owner',exact=True).wait_for()
 ok('Catalog owner persists after reload',p.get_by_label('Owner',exact=True).input_value()=='Fixture reviewer '+run)
 # Metadata setup creates a new pipeline with a required input and private destination schema.
 schema='designer_prepare_'+run
 doc=send('/designer/pipelines/prepare',{'connection':source,'objectPath':'public.holdout_venue','destination':source,'schema':schema,'table':'venue','name':'Prepare check '+run})['design']
 doc['inputs']=[{'name':'CheckLabel','label':'Check label','required':True,'type':0,'default':None,'choices':[]}];created=send('/designer/pipelines',doc);pid=created['id']
 screen('/prepare/'+pid,'Prepare data');wait('preview rows');preview=p.locator('table.data').first
 ok('Preparation preview contains independently expected source row count',preview.locator('tbody tr').count()==2)
 col=doc['columns'][1]['targetName'];click(col);p.get_by_label('Column name or text to find').fill('ReviewedVenue');click('Rename column');wait('Pending changes');click('Undo last action')
 p.get_by_role('button',name=col,exact=True).first.wait_for();click(col);p.get_by_label('Column name or text to find').fill('ReviewedVenue');click('Rename column')
 p.get_by_role('button',name='ReviewedVenue',exact=True).first.wait_for();click('Save preparation');wait('Preparation steps saved.')
 saved=get('/designer/pipelines/'+pid)['design'];ok('Undo and persisted preparation emit ordinary rename transformation',len(saved['steps'])==1 and saved['steps'][0]['renames'][0]['to']=='ReviewedVenue')
 screen('/run-forms','Run forms');p.get_by_role('combobox',name='Pipeline',exact=True).select_option(pid)
 p.get_by_label('Check label').fill('integration-check');click('Run');p.wait_for_url(re.compile(r'/runs/[a-f0-9-]{36}'))
 deadline=time.monotonic()+80
 while time.monotonic()<deadline:
  h=get('/designer/pipelines/'+pid+'/history')
  if h['runs'] and h['runs'][0]['status'] in ('Failed','Succeeded','Cancelled'):break
  time.sleep(.75)
 ok('Parameterized run executed saved prepared version',h['runs'][0]['status']=='Succeeded' and h['runs'][0]['rowsWritten']==2)
 ev['run_id']=h['runs'][0]['id'];ev['destination']=schema+'.venue'
 screen('/library','Code library');click('New Sql');name='Fixture SQL '+run
 p.get_by_label('Name',exact=True).fill(name);p.get_by_label('Snippet code').fill('SELECT * FROM input');click('Save snippet');wait('Snippet saved.')
 p.get_by_label('Search code library').fill(name);click(name);p.get_by_label('Description',exact=True).fill('Checked revision');click('Save snippet');wait('Snippet saved.')
 ok('Code library SQL create and update persisted',next(s for s in get('/engineering/library')['items'] if s['name']==name)['description']=='Checked revision')
 click(name);click('Delete snippet');click('Confirm delete');wait('Snippet deleted.')
 ok('Deleted SQL snippet disappears',all(s['name']!=name for s in get('/engineering/library')['items']))
 screen('/flow','Flow');p.locator('.react-flow__node').first.wait_for(timeout=18000)
 f=get('/engineering/flow');ok('Graph uses actual backend nodes and links',len(f['nodes'])>0 and len(f['links'])>0)
 p.get_by_label('Find a diagram node').fill('holdout_venue');matches=p.get_by_label('Matching nodes');matches.select_option(index=1);p.locator('dl').first.wait_for()
 ok('Node selection retrieves operational evidence',p.locator('dl dt').count()>0)
 if f['groups']:
  click('Collapse all');p.wait_for_function('()=>document.querySelectorAll(".react-flow__node").length>0')
  deadline=time.monotonic()+12
  while time.monotonic()<deadline and not get('/engineering/flow')['prefs']['collapsed']:time.sleep(.3)
  ok('Group collapse saved for current user',bool(get('/engineering/flow')['prefs']['collapsed']))
  click('Expand all')
 click('Presentation mode');p.get_by_role('button',name='Show controls').wait_for();ok('Flow presentation mode hides editing panel',p.get_by_label('Ask about this flow').count()==0)
 p.screenshot(path=out/'project-flow.png')
 screen('/step-groups','Step groups');ok('Step group catalog response is real',isinstance(get('/engineering/groups')['items'],list))
 ev['status']='passed'
finally:
 (out/'engineering-screen-browser.json').write_text(json.dumps(ev,indent=2),encoding='utf-8');print(ev);done()
