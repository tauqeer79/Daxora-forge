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
 schema='designer_currency_'+run
 assert os.environ['PGHOST']=='127.0.0.1' and os.environ['PGDATABASE'].startswith('daxora_workflow_') and re.fullmatch('designer_currency_[0-9]+',schema)
 doc=send('/designer/pipelines/prepare',{'connection':source,'objectPath':'public.holdout_admission','destination':source,'schema':schema,'table':'admissions','name':'Currency precision '+run})['design']
 def col(name):return next(c for c in doc['columns'] if c['sourceName']==name)
 col('ticket_no')['isKey']=True;col('ticket_no')['nullable']=False;doc['loadMode']=1;doc['target']['writeMode']=3;doc['watermarkColumn']='ticket_no'
 pid=send('/designer/pipelines',doc)['id'];path='/designer/pipelines/'+pid
 p.goto(base2+'/pipelines/'+pid);p.get_by_text('Column mapping options',exact=True).click()
 idx=next(i for i,c in enumerate(doc['columns']) if c['sourceName']=='paid');p.get_by_label('Mapping to edit').select_option(str(idx))
 p.get_by_label('Destination column type').select_option(label='Decimal');p.get_by_label('precision',exact=True).fill('22');p.get_by_label('scale',exact=True).fill('4')
 click('Validate');wait('passed compiler validation');click('Save pipeline');wait('Saved version')
 saved=get(path);ev['pipeline']=pid;actual=next(c for c in saved['design']['columns'] if c['sourceName']=='paid')
 ok('Precision and scale persist in compiled mapping',actual['targetType']['precision']==22 and actual['targetType']['scale']==4)
 p.get_by_text('Database execution',exact=True).click();click('Check database compatibility');p.get_by_text(re.compile(r'Database execution is (supported|unavailable)')).first.wait_for()
 first=execute(path);ok('Initial incremental publication writes all four transactions',first['status']=='Succeeded' and first['rowsWritten']==4)
 target=quote(schema)+'.'+quote('admissions');currency=quote(col('currency_code')['targetName']);amount=quote(actual['targetName'])
 totals=dict(row.split('|') for row in sql('SELECT '+currency+', SUM('+amount+') FROM '+target+' GROUP BY 1').splitlines());ok('Physical destination preserves independently labelled currency totals',decimal.Decimal(totals['EUR'])==30 and decimal.Decimal(totals['USD'])==40)
 props=sql("SELECT numeric_precision,numeric_scale FROM information_schema.columns WHERE table_schema='"+schema+"' AND table_name='admissions' AND column_name='"+actual['targetName']+"'")
 ok('Actual PostgreSQL decimal type matches compiled design',props=='22|4')
 wm=get(path+'/watermark')['watermark'];ok('Checkpoint matches greatest independent source key',wm['value']==sql('SELECT MAX(ticket_no) FROM public.holdout_admission'))
 second=execute(path);ok('Repeated incremental execution writes zero additional rows',second['status']=='Succeeded' and second['rowsWritten']==0 and sql('SELECT COUNT(*) FROM '+target)=='4')
 p.get_by_text('Watermark checkpoint',exact=True).click();click('Reset watermark');click('Confirm checkpoint reset');wait('Watermark cleared.')
 ok('Confirmed reset clears the published checkpoint',get(path+'/watermark')['watermark'] is None)
 third=execute(path);ok('Replaying after reset upserts the same four business keys',third['status']=='Succeeded' and third['rowsWritten']==4 and sql('SELECT COUNT(*) FROM '+target)=='4')
 click('Version and run history');link=p.get_by_role('link',name='Download package').first;href=link.get_attribute('href');r=ctx.request.get(base2+href);pkg=r.body();ver=int(href.split('/')[-2]);expected=next(v for v in get(path+'/history')['versions'] if v['version']==ver)
 ok('Downloaded compiled ZIP matches saved version SHA-256',r.ok and zipfile.is_zipfile(io.BytesIO(pkg)) and hashlib.sha256(pkg).hexdigest().lower()==expected['sha256'].lower())
 p.get_by_text('Schedule this pipeline',exact=True).click();block=p.locator('details').filter(has=p.get_by_text('Schedule this pipeline',exact=True)).last;block.get_by_label('Enabled').uncheck();click('Create schedule');wait('Schedule saved.')
 sch=get('/operations/schedules');ok('Created schedule explicitly disabled on disposable pipeline',any(s['pipelineId']==pid and not s['enabled'] and s['cron']=='0 2 * * *' for s in sch['items']))
 ev.update({'destination':schema+'.admissions','physical_type':'NUMERIC(22,4)','totals':totals,'checkpoint':wm['value'],'first_run':first['id'],'second_run':second['id'],'replay_run':third['id'],'checksum':expected['sha256'],'status':'passed'})
finally:
 (out/'designer-runtime-browser.json').write_text(json.dumps(ev,indent=2));print(ev);done()