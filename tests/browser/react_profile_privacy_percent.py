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
 schema='designer_profile_'+run;table=schema+'.subscriptions'
 mail='member'+run+'@example.invalid'
 sql('CREATE SCHEMA '+quote(schema));sql('CREATE TABLE '+table+' (email TEXT, category TEXT, fee NUMERIC(10,2))')
 sql("INSERT INTO "+table+" VALUES ('"+mail+"','A',3.25),('"+mail+"','A',3.25),('x@example.invalid',NULL,7),('y@example.invalid',NULL,8)")
 job=send('/designer/catalog/profiles',{'connection':source,'paths':[table],'maxRows':None});deadline=time.monotonic()+150
 while time.monotonic()<deadline:
  status=next(j for j in get('/designer/catalog/profiles')['jobs'] if j['id']==job['id'])
  if status['status'] in ('Succeeded','Cancelled','Failed'):break
  time.sleep(.5)
 assert status['status']=='Succeeded'
 prof=status['profileIds'][0];actual=get('/designer/catalog/profiles/'+prof);columns={c['name']:c for c in actual['columns']}
 ok('Profile counts agree with independent four-row fixture',actual['rowsScanned']==4 and actual['duplicateRows']==1 and actual['duplicatePct']==.25 and columns['category']['nullPct']==.50 and columns['email']['distinct']==3)
 ok('Administrator profile includes seeded email for this authorised disposable fixture',mail in [v['value'] for v in columns['email']['topValues']])
 def check(page,classic,viewer):
  page.goto(base2+'/profiling/'+prof+('?classic=1' if classic else ''));page.get_by_role('heading',name=table,exact=True).wait_for()
  cat=page.locator('tbody tr').filter(has_text='category').first;cat.wait_for();email=page.locator('tbody tr').filter(has_text='email').first
  ok(('Classic' if classic else 'React')+(' viewer' if viewer else ' administrator')+' shows independently labelled 50% null and 25% duplicates',re.search(r'50[.,]0\s*%',cat.inner_text()) and re.search(r'25[.,]00\s*%',page.locator('main').inner_text()))
  ok(('Classic' if classic else 'React')+(' viewer' if viewer else ' administrator')+' enforces sensitive data display policy',(mail in email.inner_text())!=viewer)
 for classic in (True,False):check(p,classic,False)
 username='designer_priv_'+run;password='Aa2!'+secrets.token_urlsafe(22)
 user_id=send('/admin/users',{'userName':username,'displayName':'Isolated profile viewer '+run,'email':username+'@example.invalid','role':3,'password':password})['id']
 viewer=browser.new_context();v=viewer.new_page();v.goto(base2+'/login?returnUrl=/profiling');v.locator('[name=userName]').fill(username);v.locator('[name=password]').fill(password);v.locator('button[type=submit]').click();v.wait_for_url(re.compile('/profiling'))
 for classic in (True,False):check(v,classic,True)
 result=viewer.request.get(prefix+'/designer/catalog/profiles/'+prof);ok('Viewer REST profile omits all raw sensitive values',result.ok and mail not in result.text() and 'x@example.invalid' not in result.text())
 viewer.close();ev.update(status='passed',profile=prof,job=job['id'],schema=schema)
finally:
 if user_id:send('/admin/users/'+user_id+'/disabled',{'value':True})
 (out/'designer-profile-mask-comparison.json').write_text(json.dumps(ev,indent=2));done()