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
 schema="designer_tools_"+run
 doc=send('/designer/pipelines/prepare',{'connection':source,'objectPath':'public.holdout_venue','destination':source,'schema':schema,'table':'venue','name':'Editor controls '+run})['design']
 pid=send('/designer/pipelines',doc)['id'];path='/designer/pipelines/'+pid
 p.goto(base2+'/pipelines/'+pid);p.locator('.react-flow__node').first.wait_for()
 p.get_by_label('Transformation toolbox').select_option(label='Limit');click('Add transformation');p.get_by_label('Maximum rows').fill('1');click('Validate');wait('passed compiler validation');click('Save pipeline');wait('Saved version 2')
 ok('Typed limit saved as native integer',get(path)['design']['steps'][0]['limit']==1)
 p.get_by_text('Reusable step groups',exact=True).click();group=p.get_by_role('group',name='Create group from saved steps')
 group.get_by_role('checkbox').check();group.get_by_label('Group name').fill('Limit fixture '+run);click('Save step group');wait('Group saved.')
 click('Insert group');wait('Group inserted.');click('Validate');wait('passed compiler validation');click('Save pipeline');wait('Saved version 3')
 saved=get(path)['design'];ok('Instantiated group receives new step identity and source group reference',saved['steps'][1]['groupId'] is not None and saved['steps'][0]['id']!=saved['steps'][1]['id'])
 click('Version and run history');p.get_by_label('Earlier version',exact=True).select_option('1');p.get_by_label('Later version',exact=True).select_option('2');click('Compare outputs');wait('The sampled outputs differ.')
 cmp=get(path+'/comparison?before=1&after=2');ok('Row multiset comparison matches independent fixture expectations',cmp['sourceRows']==2 and cmp['beforeRows']==2 and cmp['afterRows']==1 and cmp['onlyBefore']==1 and cmp['onlyAfter']==0)
 click('Restore earlier version');click('Confirm restore');p.locator('.react-flow__node').first.wait_for();p.wait_for_timeout(500)
 saved=get(path)['design'];ok('Restore creates version 4 and preserves history',saved['currentVersion']==4 and len(saved['steps'])==0 and len(get(path+'/history')['versions'])==4)
 click('Add branch here');p.get_by_label('Branch name').fill('Access branch');click('Configure branch destination');p.get_by_label('Destination table',exact=True).fill('venue_check');click('Validate');wait('passed compiler validation');click('Save pipeline');wait('Saved version 5')
 saved=get(path)['design'];ok('Saved branch records distinct staging target and disabled state',len(saved['branches'])==1 and saved['branches'][0]['target']['table']=='venue_check' and not saved['branches'][0]['enabled'])
 ev['pipeline']=pid;ev['status']='passed'
finally:
 (out/'pipeline-version-browser.json').write_text(json.dumps(ev,indent=2));print(ev);done()