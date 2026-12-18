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
 cat=get('/engineering/library');temps=cat['templates'];ok('Four SQL and four Python native library templates available',len(temps)==8 and {k:sum(x['lang']==k for x in temps) for k in (0,1)}=={0:4,1:4})
 p.goto(base2+'/library?classic=1');p.get_by_role('heading',name='Code library',exact=True).wait_for()
 # Template picker is rendered when creating a new snippet.
 for title in [r['title'] for r in temps[:1]]:
  if not p.get_by_role('button',name=re.compile(re.escape(title))).count():
   p.get_by_role('button',name=re.compile('Python',re.I)).first.click()
  p.get_by_role('button',name=re.compile(re.escape(title))).first.wait_for()
 for x in temps:p.locator('button.chip-btn').filter(has_text=x['title']).first.wait_for()
 expected={x['title'] for x in temps if p.get_by_role('button',name=re.compile(re.escape(x['title']))).count()}
 p.goto(base2+'/library');click('New Sql');p.get_by_text('Snippet templates',exact=True).click()
 for x in temps:p.get_by_role('button',name=x['title'],exact=True).wait_for(state='visible')
 observed={x['title'] for x in temps if p.get_by_role('button',name=x['title'],exact=True).count()};ok('Original and React offer the same named templates',expected==observed==set(x['title'] for x in temps))
 for temp in temps:
  click(temp['title'])
  ok('Exact original code and language for '+temp['title'],p.get_by_label('Snippet code').input_value()==temp['code'] and p.get_by_label('Name',exact=True).input_value()==temp['name'])
 click('Monthly totals');name='Notebook test '+run;p.get_by_label('Name',exact=True).fill(name);p.get_by_label('Snippet code').fill('SELECT * FROM input');click('Save snippet');wait('Snippet saved.');p.get_by_label('Search code library').fill(name);click(name)
 p.get_by_label('Source connection').select_option(source);p.get_by_label('Find tables').fill('public.holdout_venue');p.get_by_role('radio',name='public.holdout_venue').check()
 click('Open in a notebook');p.wait_for_url(re.compile('/notebooks/[0-9a-f-]{36}'));nid=p.url.split('/')[-1];n=get('/notebooks/'+nid)['notebook']
 ok('Notebook retains chosen source, code and declared sample size',n['connectionId']==source and n['objectPath']=='public.holdout_venue' and n['sampleRows']==1000 and n['cells'][1]['source']=='SELECT * FROM input')
 ev['notebook']=nid;ev['status']='passed'
finally:
 (out/'designer-library-templates.json').write_text(json.dumps(ev,indent=2));print(ev);done()