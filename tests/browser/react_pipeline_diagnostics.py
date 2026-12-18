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
try:
 schema='designer_diagnostics_'+run
 doc=send('/designer/pipelines/prepare',{'connection':source,'objectPath':'public.holdout_venue','destination':source,'schema':schema,'table':'venue','name':'Diagnostics '+run})['design'];pid=send('/designer/pipelines',doc)['id'];path='/designer/pipelines/'+pid
 p.goto(base2+'/pipelines/'+pid);p.locator('.react-flow__node').first.wait_for()
 p.get_by_label('Transformation toolbox').select_option(label='Limit')
 p.get_by_role('button',name='Add transformation',exact=True).drag_to(p.locator('.react-flow__node[data-id="source"]'))
 p.get_by_label('Maximum rows').fill('1')
 p.get_by_text('Data quality rules',exact=False).filter(has_not=p.locator('button')).last.click()
 click('Add quality rule');p.get_by_label('Rule name').fill('Native count guard');p.get_by_label('Rule type').select_option(label='RowCount')
 p.locator('label').filter(has_text=re.compile(r'^Minimum$')).locator('input').fill('2')
 p.get_by_text('Run form inputs',exact=False).last.click();click('Add run input')
 p.get_by_label('Input name',exact=True).fill('Cutoff');p.get_by_label('Input label',exact=True).fill('Cutoff date');p.get_by_label('Input type').select_option(label='Date');p.get_by_label('Required',exact=True).check()
 p.get_by_text('Destination reconciliation',exact=True).click();p.get_by_label('Roll back on a reconciliation mismatch').check()
 click('Validate');wait('passed compiler validation');click('Save pipeline');wait('Saved version 2')
 saved=get(path);d=saved['design'];ok('Drag creates a real native Limit of one',len(d['steps'])==1 and d['steps'][0]['limit']==1)
 ok('Quality rule, date run input and reconciliation policy persisted',saved['options']['qualityKind'][d['qualityRules'][0]['kind']]=='RowCount' and d['qualityRules'][0]['min']=='2' and d['inputs'][0]['type']==2 and d['inputs'][0]['required'] and d['target']['reconcileFailOnMismatch'])
 click('Estimate execution plan');p.get_by_role('heading',name='Estimated stages').wait_for();ok('Native planner returned real execution stages',len(get(path+'/plan')['stages'])>=2)
 click('Debug current steps on saved source');p.get_by_role('heading',name='Step trace',exact=True).wait_for();dbg=get(path+'/debug');ok('Streaming limit stops the read at one input and one output',dbg['sourceRowsRead']==1 and len(dbg['steps'])==1 and dbg['steps'][0]['in']==1 and dbg['steps'][0]['out']==1 and dbg['steps'][0]['status']=='Passed')
 # Check mobile localization and theme via the actual signed-in app controls.
 p.set_viewport_size({'width':390,'height':844});p.get_by_role('link',name='العربية').click();p.wait_for_function("()=>document.documentElement.dir==='rtl'")
 p.get_by_role('button',name='حفظ خط البيانات',exact=True).wait_for();ok('Arabic labels and right-to-left document',p.get_by_role('button',name='حفظ خط البيانات',exact=True).count()==1 and p.get_by_label('اتصال المصدر',exact=True).count()>0)
 p.screenshot(path=out/'pipeline-arabic-mobile.png')
 p.get_by_role('link',name='English').click();p.wait_for_function("()=>document.documentElement.dir==='ltr'")
 p.set_viewport_size({'width':1440,'height':960});theme=p.get_by_role('button',name='Switch theme');theme.click();theme.click()
 p.screenshot(path=out/'pipeline-designer-theme.png')
 ev['pipeline']=pid;ev['status']='passed'
finally:
 (out/'designer-diagnostics-browser.json').write_text(json.dumps(ev,indent=2));print(ev);done()