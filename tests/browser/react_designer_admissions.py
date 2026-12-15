"""Exercise both React designers against the isolated admissions fixture and its independent expected totals.

Set DAXORA_DESIGNER_ORIGIN, DAXORA_BROWSER_STATE, DAXORA_MODEL_ID, DAXORA_PIPELINE_ID,
DAXORA_DESTINATION_ID and DAXORA_DESIGNER_EVIDENCE. The stored project must be a disposable
copy. Edits change the saved model and pipeline versions. This test does not execute a load.
"""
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
evidence={'run':run,'browser':'Chrome headless','checks':[]}
def ok(test,result=True): 
 assert result,test
 evidence['checks'].append(test)
def hit(path,method='GET',body=None):
 if method=='GET': return ctx.request.get(base+prefix+path)
 session=ctx.request.get(base+prefix+'/session').json()
 return ctx.request.fetch(base+prefix+path,method=method,data=body,headers={session['headerName']:session['requestToken']})
def click(text):p.get_by_role('button',name=text,exact=True).click()
def wait_text(text):p.get_by_text(text,exact=False).first.wait_for()
pid = str(UUID(os.environ["DAXORA_PIPELINE_ID"]))
mid = str(UUID(os.environ["DAXORA_MODEL_ID"]))
try:
 p.goto(base+'/models/'+mid)
 p.locator('.react-flow__node').first.wait_for()
 detail=hit('/designer/models/'+mid).json()
 assert len(detail['model']['entities'])==3
 ok('Three source model nodes, including disconnected weather domain',p.locator('.react-flow__node').count()==3)
 old=detail['model']['entities'][0];orig=old['friendlyName'];revision=detail['model']['updatedAt']
 reviewer='Admissions Reviewed '+run
 p.get_by_label('Business name',exact=True).fill(reviewer)
 click('Save business definition');wait_text('Business definition saved.')
 p.reload()
 p.get_by_label('Business name',exact=True).wait_for()
 ok('Saved semantic name survives browser reload',p.get_by_label('Business name',exact=True).input_value()==reviewer)
 stale=hit('/designer/models/'+mid+'/entities/'+old['id'],'PUT',{'revision':revision,'name':'Stale value','description':old['description'],'role':old['role'],'grain':old['grain']})
 ok('Stale model editor receives HTTP 409',stale.status==409)
 p.get_by_label('Destination connection').select_option(target)
 p.get_by_label('Destination schema').fill('designer_'+run)
 click('Generate design preview');p.get_by_role('button',name='Destination design',exact=True).wait_for()
 plan=hit('/models/'+mid+'/review?target='+target+'&schema=designer_'+run).json()
 evidence['generated_tables']=[l['table'] for l in plan['loads']]
 admission=next(l for l in plan['loads'] if l['source']=='public.holdout_admission')
 ok('Saved human name affects generated destination table after AI application','reviewed' in admission['table'].lower())
 p.screenshot(path=out/'warehouse-designer.png')
 click('Business model')
 picker=p.get_by_label('Select a relationship');picker.select_option(index=1)
 click('Reject relationship');wait_text('Rejected ')
 result=hit('/designer/models/'+mid).json()
 rel=result['model']['relationships'][0]
 ok('Rejected measured relationship is persisted',result['statuses'][rel['status']]=='Rejected')
 click('Accept relationship');wait_text('Accepted ')
 result=hit('/designer/models/'+mid).json();rel=result['model']['relationships'][0]
 ok('Measured relationship acceptance through data evidence',result['statuses'][rel['status']]=='Accepted')
 # Validate step-level source preview against independent fixture financial totals.
 p.goto(base+'/pipelines/'+pid);p.locator('.react-flow__node').first.wait_for()
 initial=hit('/designer/pipelines/'+pid).json()['design']
 click('Preview saved output');wait_text('source rows read')
 pv=hit('/designer/pipelines/'+pid+'/preview?steps=0','POST').json()
 idx={n:i for i,n in enumerate(pv['columns'])};tot={}
 for row in pv['rows']:
  key=row[idx['Currency_Code']];tot[key]=tot.get(key,decimal.Decimal(0))+decimal.Decimal(str(row[idx['Paid_Amount']]))
 evidence['preview_totals']={k:str(v) for k,v in tot.items()}
 ok('Independent ticket financial totals by currency',tot=={'EUR':decimal.Decimal('30'),'USD':decimal.Decimal('40')})
 p.get_by_label('Transformation toolbox').select_option(label='Limit')
 click('Add transformation');click('Validate');wait_text('keep at least 1 row')
 ok('Compiler rejects incomplete transformation')
 p.get_by_text('All transformation settings',exact=True).click();box=p.get_by_label('Transformation settings JSON');state=json.loads(box.input_value());state['limit']=2;state['name']='Sample two admissions '+run;box.fill(json.dumps(state));click('Apply settings')
 click('Validate');wait_text('passed compiler validation')
 click('Undo');click('Redo');click('Save pipeline');wait_text('Saved version')
 saved=hit('/designer/pipelines/'+pid).json()['design']
 ok('New compiled version created and saved after undo/redo',saved['currentVersion']>initial['currentVersion'] and saved['steps'][-1]['limit']==2)
 stale=hit('/designer/pipelines/'+pid,'PUT',{'revision':initial['updatedAt'],'design':initial})
 ok('Stale pipeline save returns HTTP 409',stale.status==409)
 p.reload();p.get_by_text(state['name'],exact=True).first.click()
 click('Preview saved output');wait_text('2 preview rows')
 ok('Saved step preview reads at most two admissions')
 click('Version and run history');p.get_by_role('heading',name='Versions',exact=True).wait_for()
 ok('Compiled version history displayed')
 p.screenshot(path=out/'pipeline-designer.png')
 click('Remove transformation');click('Save pipeline');wait_text('Saved version')
 recovered=hit('/designer/pipelines/'+pid).json()['design']
 ok('Removing a step restores original ordered transform definitions',recovered['steps']==initial['steps'])
 ok('Independent React pages have no Blazor runtime',not p.locator('script[src*="_framework/blazor"]').count())
 evidence['status']='passed'
finally:
 (out/'designer-browser.json').write_text(json.dumps(evidence,indent=2),encoding='utf-8')
 print(json.dumps(evidence['checks']));browser.close();pw.stop()
