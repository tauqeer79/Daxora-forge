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
def wait_job(id, states):
 end=time.monotonic()+120
 while time.monotonic()<end:
  row=next(j for j in get('/jobs') if j['id']==id)
  if row['status'] in states:return row
  time.sleep(.5)
 raise AssertionError('Expected worker state '+str(states))
try:
 assert os.environ['PGHOST']=='127.0.0.1' and os.environ['PGDATABASE'].startswith('daxora_workflow_')
 schema='designer_cancel_'+run;table=schema+'.events'
 sql('CREATE SCHEMA '+quote(schema));sql('CREATE TABLE '+table+' (id INTEGER PRIMARY KEY, amount NUMERIC(12,2))');sql('INSERT INTO '+table+' VALUES (1,4.25),(2,6.75)')
 for route in ('/profiling','/models'):
  # Hold only the disposable source table. An in-flight source read must await this transaction.
  proc=subprocess.Popen([os.environ['PSQL'],'-XAtq','-v','ON_ERROR_STOP=1'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
  try:
   proc.stdin.write('BEGIN; LOCK TABLE '+table+' IN ACCESS EXCLUSIVE MODE;\n\\echo READY\n');proc.stdin.flush();assert proc.stdout.readline().strip()=='READY'
   if route=='/profiling':job=send('/designer/catalog/profiles',{'connection':source,'paths':[table],'maxRows':None})
   else:job=send('/discovery',{'name':'Cancel model '+run,'description':'Controlled cancellation','objects':[{'connectionId':source,'connectionName':'Independent source','path':table}],'maxRows':None,'reprofile':True,'analyze':False,'destination':source,'schema':schema+'_unused'})
   jid=job['id'];wait_job(jid,{'Running'})
   p.goto(base2+route);row=p.locator('tr[data-job-id="'+jid+'"]');row.get_by_role('button',name='Cancel',exact=True).click();wait_job(jid,{'Cancelled'})
   ok(route+' accepted cancellation of a running job via authenticated React',True)
  finally:
   proc.stdin.write('ROLLBACK;\n\\q\n');proc.stdin.flush();proc.communicate(timeout=10)
  p.reload();row=p.locator('tr[data-job-id="'+jid+'"]');row.get_by_text('Cancelled',exact=True).wait_for()
  ok(route+' persisted cancelled state and removed cancel action',not row.get_by_role('button',name='Cancel',exact=True).count())
  ev[route]=jid
 ok('Cancelled discovery did not publish a destination',sql("SELECT count(*) FROM pg_namespace WHERE nspname='"+schema+"_unused'")=='0')
 ok('Original source survived both cancellations unchanged',sql('SELECT count(*)::text||\'|\'||sum(amount)::text FROM '+table)=='2|11.00')
 ev.update(status='passed',schema=schema)
finally:
 (out/'designer-job-cancellation.json').write_text(json.dumps(ev,indent=2));done()