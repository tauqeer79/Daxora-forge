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
 schema='designer_rel_'+run
 refs=[{'connectionId':source,'connectionName':'Local PostgreSQL','path':n} for n in ['public.holdout_admission','public.holdout_venue']]
 job=send('/discovery',{'name':'Relationship review '+run,'description':'Independent join review','objects':refs,'maxRows':None,'reprofile':False,'analyze':False,'destination':source,'schema':schema})
 end=time.monotonic()+180
 while time.monotonic()<end:
  entry=next(j for j in get('/jobs') if j['id']==job['id'])
  if entry['status'] in ('Succeeded','Cancelled','Failed'):break
  time.sleep(.5)
 assert entry['status']=='Succeeded';mid=entry['modelId'];path='/designer/models/'+mid
 doc=get(path)['model'];baseline={r['id'] for r in doc['relationships']};a=next(e for e in doc['entities'] if e['objectPath']==refs[0]['path']);b=next(e for e in doc['entities'] if e['objectPath']==refs[1]['path']);assert len(baseline)>0
 left='ticket_no';right=next(c['sourceName'] for c in b['columns'] if not any(r['fromColumn']==left and r['toColumn']==c['sourceName'] for r in doc['relationships']))
 weak=send(path+'/joins',{'source':a['id'],'target':b['id'],'sourceColumn':left,'targetColumn':right,'revision':doc['updatedAt']})['id']
 def row_for(page,edge):
  return page.locator('tr').filter(has=page.locator('a[href*="relationship='+edge+'"]')).first
 rows=get('/designer/catalog/relationships');expected=next(r for r in rows if r['id']==weak)
 p.goto(base2+'/relationships?classic=1');p.get_by_role('link',name=doc['name'],exact=True).first.wait_for()
 status_options=p.get_by_label('Status',exact=True).locator('option').all_text_contents();origin_options=p.get_by_label('Origin',exact=True).locator('option').all_text_contents()
 p.goto(base2+'/relationships');rw=row_for(p,weak);rw.wait_for()
 ok('Every relationship origin and status matches classic including empty categories',p.get_by_label('Status',exact=True).locator('option').all_text_contents()==status_options and p.get_by_label('Origin',exact=True).locator('option').all_text_contents()==origin_options)
 ok('Join direction, measured evidence and model link preserved',expected['join'] in rw.inner_text() and expected['evidence'] in rw.inner_text() and rw.get_by_role('link',name=doc['name'],exact=True).get_attribute('href').endswith(mid))
 p.get_by_label('Origin',exact=True).select_option('Manual');p.get_by_label('Status',exact=True).select_option('Proposed');rw.get_by_role('button',name='Accept',exact=True).click()
 p.get_by_role('alert').filter(has_text='Approval requires').wait_for()
 ok('Manual join with zero measured matches cannot be approved',next(r for r in get('/designer/catalog/relationships') if r['id']==weak)['status']=='Proposed')
 rw.get_by_role('button',name='Reject',exact=True).click();rw.wait_for(state='hidden')
 p.get_by_label('Status',exact=True).select_option('Rejected');rw.wait_for()
 rw.get_by_role('link',name='Open model').click();p.get_by_label('Select a relationship').wait_for()
 ok('Model link opens the selected rejected relationship',p.get_by_label('Select a relationship').input_value()==weak)
 p.goto(base2+'/relationships');strong=next(iter(baseline));rr=row_for(p,strong);rr.wait_for()
 if rr.get_by_role('button',name='Reject',exact=True).count():rr.get_by_role('button',name='Reject',exact=True).click()
 rr.get_by_role('button',name='Accept',exact=True).click();rr.get_by_role('button',name='Reject',exact=True).wait_for()
 ok('Measured join can be rejected and accepted from the project list',next(r for r in get('/designer/catalog/relationships') if r['id']==strong)['status']=='Accepted')
 p.get_by_label('Accepted by override only').check();ok('Override filter matches independently queried relationships',p.locator('tbody tr').count()==sum(bool(r['overrideReason']) for r in get('/designer/catalog/relationships')))
 ev.update(status='passed',model=mid,weak=weak,measured=strong)
finally:
 (out/'designer-relationship-catalog.json').write_text(json.dumps(ev,indent=2));done()