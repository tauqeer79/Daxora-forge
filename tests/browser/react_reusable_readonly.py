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
import secrets
from uuid import uuid4
user_id=None
try:
 assert os.environ['PGHOST']=='127.0.0.1' and os.environ['PGDATABASE'].startswith('daxora_workflow_')
 schema='designer_roles_'+run;name='Access form '+run;gn='Access group '+run;sn='lib_review_'+run
 doc=send('/designer/pipelines/prepare',{'connection':source,'objectPath':'public.holdout_venue','destination':source,'schema':schema,'table':'venues','name':name})['design']
 doc['inputs']=[{'name':'Threshold','label':'Case threshold','type':1,'required':True,'default':'2','help':'Reviewed row limit'}];doc['steps']=[{'id':str(uuid4()),'kind':19,'name':'Two venues','enabled':True,'limit':2}]
 pid=send('/designer/pipelines',doc)['id'];path='/designer/pipelines/'+pid;saved=get(path)['design']
 group=send('/engineering/groups',{'pipelineId':pid,'steps':[saved['steps'][0]['id']],'revision':saved['updatedAt'],'name':gn,'description':'Viewer-readable group'})
 p.goto(base2+'/library');click('New Python');p.get_by_label('Name',exact=True).fill(sn);p.get_by_label('Description',exact=True).fill('Python module review');p.get_by_label('Snippet code').fill('def identity(value):\n    return value');click('Save snippet');wait('Snippet saved.')
 snippet=next(s for s in get('/engineering/library')['items'] if s['name']==sn)
 ok('Python module is persisted with exact executable body',snippet['code']=='def identity(value):\n    return value')
 username='designer_rules_'+run;password='Aa2!'+secrets.token_urlsafe(22)
 user_id=send('/admin/users',{'userName':username,'displayName':'Isolated read-only user '+run,'email':username+'@example.invalid','role':3,'password':password})['id']
 viewer=browser.new_context();v=viewer.new_page();v.goto(base2+'/login?returnUrl=/pipelines');v.locator('[name=userName]').fill(username);v.locator('[name=password]').fill(password);v.locator('button[type=submit]').click();v.wait_for_url(re.compile('/pipelines'))
 for classic in (True,False):
  suffix='?classic=1' if classic else '';tag='Classic' if classic else 'React'
  v.goto(base2+'/library'+suffix);link=v.get_by_role('link' if classic else 'button',name=sn,exact=True);link.wait_for();code=v.locator('textarea').first
  if classic:
   v.wait_for_function("() => performance.getEntriesByType('resource').some(r=>r.name.includes('_blazor/negotiate'))")
   v.wait_for_timeout(1800)
  link.click()
  code.wait_for()
  ok(tag+' library exposes exact Python code read-only and hides mutations',code.is_disabled() and code.input_value()==snippet['code'] and not v.get_by_role('button',name=re.compile('^(Save|New Python|Delete)',re.I)).count())
  v.goto(base2+'/run-forms'+suffix);v.locator('table tbody tr').first.wait_for();box=v.get_by_placeholder('Search',exact=True) if classic else v.get_by_label('Search run forms');v.wait_for_timeout(400);box.fill(name);row=v.locator('tr').filter(has_text=name).first;row.get_by_role('button',name='Open form').click()
  threshold=v.locator('input[type=number]').first;threshold.wait_for()
  ok(tag+' run form shows numeric default and denies execution for viewer',threshold.input_value()=='2' and not v.get_by_role('button',name=re.compile(r'^(▶ )?Run$')).count())
  if classic:v.locator('.run-form button').first.click()
  else:v.get_by_role('button',name='Close',exact=True).click()
  threshold.wait_for(state='hidden')
  v.goto(base2+'/step-groups'+suffix);v.locator('table tbody tr').first.wait_for();box=v.get_by_placeholder('Search groups',exact=True) if classic else v.get_by_label('Search groups');v.wait_for_timeout(400);box.fill(gn)
  row=v.locator('tr').filter(has_text=gn).first;row.wait_for();ok(tag+' searchable group exposes description, step name, version and author',all(s in row.inner_text() for s in ('Viewer-readable group','Two venues','v1')))
  row.get_by_role('button',name='Open' if classic else gn,exact=True).click();v.get_by_text('Two venues',exact=False).last.wait_for()
  ok(tag+' group detail hides edit, delete and downstream updates',not v.get_by_role('button',name=re.compile('^(Save|Delete|Update pipelines)')).count())
 viewer.close();ev.update(status='passed',pipeline=pid,group=group['id'],snippet=snippet['id'])
finally:
 if user_id:send('/admin/users/'+user_id+'/disabled',{'value':True})
 (out/'designer-readonly-parity.json').write_text(json.dumps(ev,indent=2));done()