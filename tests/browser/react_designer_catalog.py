"""Authenticated end-to-end checks using the independently labelled admissions data.

In addition to the local session and fixture variables used by react_designer_admissions,
set PSQL, PGHOST=127.0.0.1, PGPASSWORD, PGPORT, PGUSER and PGDATABASE=daxora_workflow_... .
This creates a new disposable schema and pipelines, runs the worker, and reconciles rows.
"""
import re
import time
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
source = str(UUID(os.environ["DAXORA_DESTINATION_ID"]))
base2=base
apiurl=base+prefix
name='Designer ledger check '+run;schema='designer_checks_'+run
out=Path(os.environ['DAXORA_DESIGNER_EVIDENCE']);out.mkdir(parents=True,exist_ok=True)
evidence={'checks':[],'checks_run_utc':run}
def ok(text,condition=True):assert condition,text;evidence['checks'].append(text)
def get(path):return ctx.request.get(apiurl+path).json()
def click(label):p.get_by_role('button',name=label,exact=True).first.click()
def wait(label):p.get_by_text(label,exact=False).first.wait_for()
def screen(path,heading):p.goto(base2+path);p.get_by_role('heading',name=heading,exact=True).first.wait_for();ok('Independent rendering '+path,p.locator('script[src*="_framework/blazor"]').count()==0)
try:
 screen('/pipelines','Pipelines')
 screen('/pipelines/new','New pipeline')
 p.get_by_label('Source connection').select_option(source)
 p.get_by_label('Find tables').fill('holdout_admission');p.get_by_role('radio',name='public.holdout_admission',exact=False).first.check()
 p.get_by_label('Pipeline name',exact=True).fill(name);p.get_by_label('Destination connection').select_option(source)
 p.get_by_label('Destination schema',exact=True).fill(schema);p.get_by_label('Destination table',exact=True).fill('ticket_events')
 click('Map source columns');p.get_by_role('heading',name=name,exact=True).wait_for()
 click('Validate');wait('passed compiler validation')
 click('Save pipeline');p.wait_for_url(re.compile(r'/pipelines/[0-9a-f-]{36}$'),timeout=12000)
 pid=p.url.split('/')[-1];doc=get('/designer/pipelines/'+pid)['design']
 ok('New pipeline persisted with inferred source mappings',doc['target']['schema']==schema and len(doc['columns'])==5)
 evidence['pipeline_id']=pid;evidence['source']=doc['source']['objectPath'];evidence['destination']=schema+'.ticket_events'
 assert doc['target']['connectionId']==source and schema.startswith('designer_checks_')
 if doc['deployedVersion']!=doc['currentVersion']:
  click('Request deployment');wait('deployed')
 click('Run deployed version');wait('queued.')
 started=time.monotonic()
 while time.monotonic()-started<80:
  h=get('/designer/pipelines/'+pid+'/history')
  if h['runs'] and h['runs'][0]['status'] in ['Failed','Succeeded','Cancelled']: break
  time.sleep(1)
 state=h['runs'][0]
 ok('Background runtime successfully loaded newly designed pipeline',state['status']=='Succeeded')
 ok('Destination row count matches four independently labelled admission transactions',state['rowsWritten']==4)
 evidence['run']={k:state[k] for k in ('id','status','queuedAt','startedAt','endedAt','rowsWritten')}
 import subprocess
 assert os.environ['PGDATABASE'].startswith('daxora_workflow_') and os.environ['PGHOST']=='127.0.0.1'
 def sql(q):return subprocess.check_output([os.environ['PSQL'],'-XAtq','-v','ON_ERROR_STOP=1','-c',q],text=True).strip()
 def quote(s):return '"'+s.replace('"','""')+'"'
 target_table=quote(schema)+'.'+quote('ticket_events')
 cols=[c for c in doc['columns'] if c['include']]
 src_cols=','.join(quote(c['sourceName']) for c in cols)
 dst_cols=','.join(quote(c['targetName']) for c in cols)
 src='select '+src_cols+' from public.holdout_admission';dst='select '+dst_cols+' from '+target_table
 diff=sql('select count(*) from (('+src+' except all '+dst+') union all ('+dst+' except all '+src+')) differences')
 ok('Independent database reconciliation of all mapped values in both directions',diff=='0')
 names={c['sourceName']:quote(c['targetName']) for c in cols}
 sums=sql('select '+names['currency_code']+',sum('+names['paid']+') from '+target_table+' group by 1 order by 1')
 from decimal import Decimal
 amounts={s.split('|')[0]:Decimal(s.split('|')[1]) for s in sums.splitlines()}
 ok('Independently verified physical destination financial totals',amounts=={'EUR':Decimal(30),'USD':Decimal(40)})
 evidence['destination_totals']={k:str(v) for k,v in amounts.items()};evidence['differing_rows']=int(diff)
 screen('/pipelines','Pipelines');p.get_by_label('Search pipelines').fill(name)
 click('Disable');wait(name+' · Disabled');click('Enable');wait(name+' · Enabled');ok('Enable and disable through project pipeline list',not get('/designer/pipelines/'+pid)['design']['isDisabled'])
 screen('/models','Models');wait('Phase 5 admissions browser validation')
 screen('/models/new','New model');p.get_by_label('Source connection').select_option(source);p.get_by_label('Find tables').fill('holdout_probe');p.get_by_role('checkbox',name='public.holdout_probe',exact=False).check()
 model='Designer profile QA '+run
 p.get_by_label('Model name').fill(model);p.get_by_label('Analyze with warehouse intelligence').uncheck()
 click('Start discovery');p.wait_for_url('**/models')
 started=time.monotonic()
 while time.monotonic()-started<65:
  mods=get('/designer/catalog/models');row=next((m for m in mods['models'] if m['name']==model),None)
  if row: break
  time.sleep(1)
 ok('Durable model discovery builds selected source entity',row and row['objects']==1)
 screen('/profiling','Data profiling');p.get_by_label('Source connection').select_option(source);p.get_by_label('Find tables').fill('holdout_venue');p.get_by_role('checkbox',name='public.holdout_venue',exact=False).check();p.get_by_role('button',name='Profile selected objects',exact=False).click();wait('Profiling queued')
 started=time.monotonic()
 while time.monotonic()-started<65:
  prof=get('/designer/catalog/profiles');j=next((j for j in prof['jobs'] if j['paths']==['public.holdout_venue'] and j['status']=='Succeeded' and j['profileIds']),None)
  if j: break
  time.sleep(1)
 ok('Profile submitted to background worker',j is not None)
 profile=j['profileIds'][0];screen('/profiling/'+profile,'public.holdout_venue');p.get_by_text('Column profiles',exact=True).wait_for()
 profile_doc=get('/designer/catalog/profiles/'+profile);ok('Measured profile matches independent venue fixture',profile_doc['rowsScanned']==2)
 evidence['profile_rows']=profile_doc['rowsScanned'];p.screenshot(path=out/'data-profiling.png')
 screen('/transformations','Transformations');p.get_by_label('Search steps').fill('nonexistent_qacontrol');wait('No matching steps.')
 screen('/aggregations','Aggregations');p.get_by_label('Search steps').fill('nonexistent_qacontrol');wait('No matching steps.')
 screen('/relationships','Relationships');p.get_by_label('Status',exact=True).select_option('Proposed');ok('Relationship status filter matches rendered rows',all(v=='Proposed' for v in p.locator('table tbody tr td:nth-child(5)').all_text_contents()))
 screen('/pipelines','Pipelines');p.get_by_label('Search pipelines').fill(name)
 click('Delete');click('Confirm delete');wait('Pipeline deleted');ok('Deleted disposable pipeline disappears from list',all(i['id']!=pid for i in get('/designer/catalog/pipelines')['items']))
 evidence['status']='passed'
finally:
 (out/'designer-catalog-browser.json').write_text(json.dumps(evidence,indent=2),encoding='utf-8')
 print(evidence);browser.close();pw.stop()




