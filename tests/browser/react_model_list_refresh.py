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
 existing=[j for j in get('/designer/catalog/models')['jobs'] if j['refreshable'] and re.fullmatch(r'designer_published_\d+',j['targetSchema'])]
 original=max(existing,key=lambda j:j['submitted']);jid=original['id'];schema=original['targetSchema']
 for classic in (True,False):
  p.goto(base2+'/models'+('?classic=1' if classic else ''));row=p.locator('tr[data-job-id="'+jid+'"]');row.wait_for()
  href=row.get_by_role('link',name='Warehouse manifest').get_attribute('href')
  ok(('Classic' if classic else 'React')+' links validated manifest and generated pipelines',href.endswith(jid) and all(row.locator('a[href="/pipelines/'+pid+'"]').count() for pid in original['generatedPipelines']))
  ok(('Classic' if classic else 'React')+' keeps approved destination on model review',schema in row.get_by_role('link',name='Review model',exact=True).get_attribute('href'))
 before=get('/publications/'+jid)
 def counts(manifest):
  return {entry['sourceObject']:int(sql('SELECT count(*) FROM '+quote(schema)+'.'+quote(entry['destinationTable']))) for entry in manifest['tables']}
 old=counts(before);ok('Independent physical row counts match the three fixture sources',sorted(old.values())==[2,4,4] and all(sql('SELECT count(*) FROM '+'.'.join(quote(part) for part in table.split('.')))==str(n) for table,n in old.items()))
 with p.expect_response(lambda r: r.request.method=='POST' and ('/publications/'+jid+'/refresh') in r.url) as ack:
  row.get_by_role('button',name='Refresh warehouse').click()
 response=ack.value;assert response.ok;nextid=response.json()['id']
 p.goto(base2+'/pipelines')
 end=time.monotonic()+300
 while time.monotonic()<end:
  job=next(j for j in get('/jobs') if j['id']==nextid)
  if job['status'] in ('Succeeded','Failed','Cancelled'):break
  time.sleep(.8)
 ok('Refresh continues after leaving model list and completes',job['status']=='Succeeded')
 after=get('/publications/'+nextid);ok('Active manifest identifies previous version and all three tables',after['previousPublicationId']==jid and len(after['tables'])==3 and after['publicationId']==nextid)
 ok('Refreshed physical warehouse still reconciles across all three tables',counts(after)==old and all(t['reconciled'] for t in after['tables']))
 ev.update(status='passed',original=jid,refreshed=nextid,schema=schema,counts=old)
finally:
 (out/'designer-model-refresh.json').write_text(json.dumps(ev,indent=2));done()