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
from uuid import uuid4
from urllib.parse import urlsplit,parse_qs
def latest(path,check):
 deadline=time.monotonic()+25
 while time.monotonic()<deadline:
  val=get(path)
  if check(val):return val
  time.sleep(.25)
 raise AssertionError('Timed out on '+path)
try:
 # Validate both views of one immutable profile independently of page code.
 pr=next(row for row in get('/designer/catalog/profiles')['profiles'] if row['objectPath']=='public.holdout_venue')
 detail='/profiling/'+pr['id'];data=get('/designer/catalog/profiles/'+pr['id'])
 p.goto(base2+detail+'?classic=1');p.get_by_role('heading',name='public.holdout_venue',exact=True).wait_for()
 original={urlsplit(a.get_attribute('href')).path:a.get_attribute('href') for a in p.locator('.page-actions a').all()}
 p.goto(base2+detail);p.get_by_role('heading',name='public.holdout_venue',exact=True).wait_for()
 actual={urlsplit(a.get_attribute('href')).path:a.get_attribute('href') for a in p.locator('.page-actions a').all()}
 ok('Profile detail offers all four original destinations',set(original)==set(actual)=={'/profiling','/catalog/item','/models/new','/pipelines/new'})
 ok('Profile links pass same object, connection and measured goal',all(parse_qs(urlsplit(original[k]).query)==parse_qs(urlsplit(actual[k]).query) for k in original) and parse_qs(urlsplit(actual['/pipelines/new']).query)['goal']==[data['goal']])
 ok('Profile detail source and canonical columns match measured venue fixture',data['rowsScanned']==2 and len(data['columns'])==2 and {c['name'] for c in data['columns']}=={'house_code','auditorium'} and p.locator('table.data tbody tr').count()==2)
 p.get_by_role('link',name='Build pipeline with AI',exact=True).click();p.get_by_label('Transformation goal').wait_for();ok('New pipeline receives editable profile-specific goal',p.get_by_label('Transformation goal').input_value()==data['goal'])
 # Prepare an isolated pipeline and two group versions. Keep all destination operations in a new schema.
 schema='designer_forms_replay_'+run;name='Run input forms '+run
 doc=send('/designer/pipelines/prepare',{'connection':source,'objectPath':'public.holdout_venue','destination':source,'schema':schema,'table':'venues','name':name})['design']
 doc['inputs']=[{'name':'Reviewer','label':'Reviewer label','type':0,'required':True,'help':'Who approved this run?'},{'name':'Quantity','label':'Count value','type':1,'required':True,'default':'2'},{'name':'OnDate','label':'Service date','type':2,'required':True},{'name':'Code','label':'Currency choice','type':3,'required':True,'choices':['EUR','USD'],'default':'EUR'}]
 doc['steps']=[{'id':str(uuid4()),'kind':19,'name':'Two seats','enabled':True,'limit':2}];pid=send('/designer/pipelines',doc)['id'];path='/designer/pipelines/'+pid;ev['pipeline']=pid
 p.goto(base2+'/run-forms?classic=1');p.get_by_role('heading',name='Run forms',exact=True).wait_for();p.get_by_text(name,exact=True).wait_for()
 p.goto(base2+'/run-forms');p.get_by_label('Search run forms').fill(name);p.get_by_role('button',name='Open form').first.click()
 ok('Native form exposes required inputs, defaults, text, decimal, date and choice',p.get_by_label('Count value',exact=False).input_value()=='2' and p.get_by_label('Service date').get_attribute('type')=='date' and p.get_by_label('Currency choice').input_value()=='EUR' and p.get_by_text('Who approved this run?').count()>0)
 click('Run');ok('Empty required fields prevent queue mutation',len(get(path+'/history')['runs'])==0)
 p.get_by_label('Reviewer label').fill('Independent reviewer');p.get_by_label('Count value').fill('3.5');p.get_by_label('Service date').fill('2026-12-03');p.get_by_label('Currency choice').select_option('USD');click('Run');p.wait_for_url(re.compile('/runs/[a-f0-9-]{36}'))
 runrow=latest(path+'/history',lambda h:h['runs'] and h['runs'][0]['status'] in ('Failed','Succeeded','Cancelled'))['runs'][0]
 ok('Typed form submits real successful two-row load',runrow['status']=='Succeeded' and runrow['rowsWritten']==2);ev['run_id']=runrow['id']
 # Reuse selected saved transformation and update 1 consumer through Step groups.
 d=get(path)['design'];gn='Two venue group '+run
 group=send('/engineering/groups',{'pipelineId':pid,'steps':[d['steps'][0]['id']],'revision':d['updatedAt'],'name':gn,'description':'Original version'})
 copy= get('/engineering/groups/'+group['id']+'/instantiate')[0];d['steps'].append(copy)
 send(path,{'revision':d['updatedAt'],'design':d},'PUT')
 d=get(path)['design'];d['steps'][0]['limit']=1;d['steps'][0]['name']='One seat';send(path,{'revision':d['updatedAt'],'design':d},'PUT')
 d=get(path)['design'];g=next(g for g in get('/engineering/groups')['items'] if g['id']==group['id'])
 send('/engineering/groups',{'pipelineId':pid,'steps':[d['steps'][0]['id']],'revision':d['updatedAt'],'name':gn,'description':g['description'],'groupId':g['id'],'groupRevision':g['updatedAt']})
 p.goto(base2+'/step-groups?classic=1');p.get_by_text(gn,exact=True).first.wait_for()
 p.goto(base2+'/step-groups');p.get_by_label('Search groups').fill(gn);click(gn);p.get_by_label('Group name').fill(gn+' reviewed');click('Save details');wait('Saved.')
 click('Update pipelines');latest(path,lambda x:x['design']['steps'][1]['groupVersion']==2)
 saved=get(path)['design'];ok('Group usage and update service promote downstream copy to version 2',saved['steps'][1]['limit']==1 and saved['steps'][1]['name']=='One seat' and saved['steps'][1]['groupId']==g['id'])
 click('Delete group');click('Confirm delete');latest('/engineering/groups',lambda x:all(item['id']!=g['id'] for item in x['items']))
 ok('Deleting group preserves executable versioned pipeline copy',get(path)['design']['steps'][1]['limit']==1)
 ev['status']='passed'
finally:
 (out/'designer-profile-forms-groups.json').write_text(json.dumps(ev,indent=2));print(ev);done()