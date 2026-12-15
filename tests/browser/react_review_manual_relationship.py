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
 p.goto(base2+'/models/'+mid);click('Add relationship');join=p.locator('form').filter(has=p.get_by_role('button',name='Save join and measure evidence'))
 join.get_by_label(re.compile('^source table',re.I)).select_option(a['id']);join.get_by_label(re.compile('^target table',re.I)).select_option(b['id'])
 join.get_by_label(re.compile('^source column',re.I)).select_option(left);join.get_by_label(re.compile('^target column',re.I)).select_option(right)
 click('Save join and measure evidence');wait('Join saved. Review the recomputed relationship evidence.')
 modified=get(path);manual=next(r for r in modified['model']['relationships'] if r['id'] not in baseline)
 ok('Manual join persists with evidence and requires review',manual['evidence'] is not None and modified['statuses'][manual['status']]=='Proposed')
 p.get_by_label('Select a relationship').select_option(manual['id']);click('Delete manual relationship');click('Cancel')
 ok('Cancelling deletion preserves the measured manual join',manual['id'] in [r['id'] for r in get(path)['model']['relationships']])
 token=get('/session')
 stale=ctx.request.post(prefix+path+'/joins/'+manual['id']+'/delete',data={'expected':doc['updatedAt']},headers={token['headerName']:token['requestToken']})
 ok('Stale delete returns 409 and preserves the manual join',stale.status==409 and len(get(path)['model']['relationships'])==len(baseline)+1)
 click('Delete manual relationship');click('Confirm relationship deletion');wait('Manual relationship deleted.')
 p.reload();p.get_by_label('Select a relationship').wait_for();result=get(path)['model']
 ok('Confirmed deletion removes only the reviewed manual join',{r['id'] for r in result['relationships']}==baseline)
 intersect=next(iter(baseline));token=get('/session');guard=ctx.request.post(prefix+path+'/joins/'+intersect+'/delete',data={'expected':result['updatedAt']},headers={token['headerName']:token['requestToken']})
 ok('Measured source relationship remains protected',guard.status==400 and {r['id'] for r in get(path)['model']['relationships']}==baseline)
 ev.update(status='passed',model=mid,baseline_relationships=len(baseline),manual_relationship=manual['id'],evidence=manual['evidence']['summary'])
finally:
 (out/'designer-manual-relation.json').write_text(json.dumps(ev,indent=2));done()