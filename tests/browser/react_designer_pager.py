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
from uuid import uuid4
try:
 assert os.environ['PGHOST']=='127.0.0.1' and os.environ['PGDATABASE'].startswith('daxora_workflow_')
 prefix_name='Page boundary '+run+' ';schema='designer_page_'+run
 d=send('/designer/pipelines/prepare',{'connection':source,'objectPath':'public.holdout_venue','destination':source,'schema':schema,'table':'venues','name':prefix_name+'pipeline'})['design']
 d['steps']=[{'id':str(uuid4()),'kind':19,'name':'Cap','enabled':True,'limit':2}]
 pid=send('/designer/pipelines',d)['id'];saved=get('/designer/pipelines/'+pid)['design']
 expected=[prefix_name+format(i,'02d') for i in range(1,27)]
 for title in expected:
  send('/engineering/groups',{'pipelineId':pid,'steps':[saved['steps'][0]['id']],'revision':saved['updatedAt'],'name':title,'description':'Disposable boundary fixture'})
 for classic in (True,False):
  label='Classic' if classic else 'React';p.goto(base2+'/step-groups'+('?classic=1' if classic else ''))
  p.locator('tbody tr').first.wait_for();search=p.get_by_placeholder('Search groups',exact=True) if classic else p.get_by_label('Search groups',exact=True)
  if classic:p.wait_for_function("() => performance.getEntriesByType('resource').some(r=>r.name.includes('_blazor/negotiate'))");p.wait_for_timeout(1200)
  search.fill(prefix_name);rows=p.locator('table.data tbody tr')
  p.wait_for_function('(key)=>document.querySelector("table.data tbody tr")?.innerText.includes(key)',arg=prefix_name)
  ok(label+' first page contains expected 25 numbered records',rows.count()==25 and expected[0] in rows.first.inner_text() and expected[24] in rows.last.inner_text())
  pager=p.get_by_role('navigation',name='Pages',exact=True);pager.get_by_role('button',name='Next page',exact=True).click();p.wait_for_function('()=>document.querySelectorAll("table.data tbody tr").length===1')
  ok(label+' last record reached without omissions or repeats',expected[-1] in rows.first.inner_text() and pager.get_by_role('button',name='Last page').is_disabled())
  pager.get_by_role('button',name='1',exact=True).click();p.wait_for_function('()=>document.querySelectorAll("table.data tbody tr").length===25')
  pager.get_by_label('Rows per page').select_option('50');p.wait_for_function('()=>document.querySelectorAll("table.data tbody tr").length===26')
  ok(label+' size change retains all 26 records',all(expected[i] in row.inner_text() for i,row in enumerate(rows.all())))
 ev.update(status='passed',scope=prefix_name,pipeline=pid)
finally:
 (out/'designer-pager-comparison.json').write_text(json.dumps(ev,indent=2));done()