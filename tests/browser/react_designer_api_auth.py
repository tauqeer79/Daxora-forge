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
user_id=None
try:
 assert os.environ['PGHOST']=='127.0.0.1' and os.environ['PGDATABASE'].startswith('daxora_workflow_')
 draft=send("/designer/pipelines/prepare",{"connection":source,"objectPath":"public.holdout_venue","destination":source,"schema":"designer_access_"+run,"table":"venues","name":"Access control "+run})["design"]
 path="/designer/pipelines/"+send("/designer/pipelines",draft)["id"]
 username='designer_view_'+run;password='Aa2!'+secrets.token_urlsafe(22)
 user_id=send('/admin/users',{'userName':username,'displayName':'Isolated viewer '+run,'email':username+'@example.invalid','role':3,'password':password})['id']
 anonymous=browser.new_context()
 anonymous_api=anonymous.request.get(prefix+'/session',max_redirects=0)
 page_route='/admin/agent-package/unused-fixture'
 anonymous_page=anonymous.request.get(base2+page_route,max_redirects=0)
 ok('Anonymous API returns 401 before viewing data',anonymous_api.status==401)
 ok('Anonymous protected page redirects to sign in',anonymous_page.status in (302,303,307) and urlsplit(anonymous_page.headers['location']).path=='/login')
 anonymous.close()
 viewer=browser.new_context();v=viewer.new_page();v.goto(base2+'/login?returnUrl=/pipelines');v.locator('[name=userName]').fill(username);v.locator('[name=password]').fill(password);v.locator('button[type=submit]').click();v.wait_for_url(re.compile('/pipelines'))
 forbidden_page=viewer.request.get(base2+page_route,max_redirects=0)
 ok('Viewer protected page keeps access-denied redirect',forbidden_page.status in (302,303,307) and urlsplit(forbidden_page.headers['location']).path=='/access-denied')
 admin_api=viewer.request.get(prefix+'/admin/users',max_redirects=0)
 ok('Role-protected administrative API returns 403',admin_api.status==403)
 session=viewer.request.get(prefix+'/session').json();res=viewer.request.post(prefix+path+'/disabled',data={'disabled':True},headers={session['headerName']:session['requestToken']})
 ev['viewer_write_status']=res.status;ev['viewer_response_path']=urlsplit(res.url).path;ev['saved_disabled_after_attempt']=get(path)['design']['isDisabled']
 ok('Viewer mutation rejected by backend and saved pipeline remains enabled',res.status==403 and not get(path)['design']['isDisabled']);viewer.close()
 ev.update(status='passed')
finally:
 if user_id:send('/admin/users/'+user_id+'/disabled',{'value':True})
 (out/'designer-api-authentication.json').write_text(json.dumps(ev,indent=2));done()