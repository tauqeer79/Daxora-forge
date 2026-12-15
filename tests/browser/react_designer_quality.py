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
 schema="designer_quality_"+run
 assert os.environ['PGHOST']=='127.0.0.1' and os.environ['PGDATABASE'].startswith('daxora_workflow_')
 doc=send('/designer/pipelines/prepare',{'connection':source,'objectPath':'public.holdout_admission','destination':source,'schema':schema,'table':'admissions','name':'Quality checks '+run})['design']
 doc['qualityRules']=[]
 pid=send('/designer/pipelines',doc)['id'];path='/designer/pipelines/'+pid
 p.goto(base2+'/pipelines/'+pid);p.locator('summary').filter(has_text='Data quality rules').click()
 def rule(kind):
  click('Add quality rule');p.get_by_label('Rule type',exact=True).select_option(label=kind);p.get_by_label('Rule name',exact=True).fill('Check '+kind)
 def val(label,v):p.get_by_label(label,exact=True).fill(str(v));p.get_by_label(label,exact=True).press('Tab')
 def mapping(k):return next(c['targetName'] for c in doc['columns'] if c['sourceName']==k)
 rule('DataType');val('Checked columns',mapping('paid'));p.get_by_label('Must convert to',exact=True).select_option(label='Decimal');val('precision',20);val('scale',4);val('Tolerance (%)',5)
 rule('RowCountVariance');val('Allowed change from previous successful run (%)',10)
 ok('Load-level checks offer only warn and fail',p.get_by_label('Rule severity').locator('option').all_text_contents()==['Warn','Fail'])
 rule('SqlCheck');p.get_by_label('SQL check connection').select_option(source);val('Read-only SELECT returning one number','SELECT COUNT(*) FROM public.holdout_admission');val('Minimum',4);val('Maximum',4)
 rule('AllowedValues');val('Checked columns',mapping('currency_code'));val('Allowed values','USD\nEUR')
 click('Validate');wait('passed compiler validation');click('Save pipeline');wait('Saved version')
 saved=get(path)['design']['qualityRules'];by={r['name']:r for r in saved};dt=by['Check DataType'];check=by['Check SqlCheck']
 ok('Physical type and threshold preserved',dt['expectedType']['precision']==20 and dt['expectedType']['scale']==4 and dt['tolerancePercent']==5)
 ok('Variance and allowed currency codes persisted',by['Check RowCountVariance']['tolerancePercent']==10 and by['Check AllowedValues']['values']==['USD','EUR'])
 ok('Authored SQL scalar check bound to intended connection',check['reference']['connectionId']==source and check['min']==check['max']=='4')
 run_result=execute(path);ok('Worker executed the four rules and loaded four transactions',run_result['status']=='Succeeded' and run_result['rowsWritten']==4)
 ok('PostgreSQL independent destination count matches source',sql('SELECT count(*) FROM '+quote(schema)+'.admissions')=='4')
 ev.update(status='passed',pipeline=pid,job=run_result['id'],schema=schema)
finally:
 (out/'designer-quality-fields.json').write_text(json.dumps(ev,indent=2));done()