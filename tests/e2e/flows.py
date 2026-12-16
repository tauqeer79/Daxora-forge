"""
Browser flows: what a new administrator does on day one, clicked through the real web app.
Usage: python3 flows.py <base url> <data folder of that app> <sample csv>
Started by the test suite ("browser flows" test) when Python Playwright is installed; exits non-zero on the first failed step.
"""
import os, sys, time, json, urllib.request, urllib.error, urllib.parse
from playwright.sync_api import sync_playwright

B, DATA, CSV = sys.argv[1].rstrip('/'), sys.argv[2], sys.argv[3]
SHOTS = os.environ.get('DAXORA_BROWSER_EVIDENCE') or DATA
os.makedirs(SHOTS, exist_ok=True)
STEP = ['start']
# Signing in lands on the start page: Projects since 1.62 (Overview before).
import re
HOME = re.compile(r'.*/(projects|overview)$')

def step(name):
    STEP[0] = name
    print('  step:', name, flush=True)

def check(ok, what):
    if not ok:
        raise AssertionError(what)

def go(pg, path):
    """Opens a page and waits until it is interactive (the server-rendered page is shown before the live connection is up)."""
    pg.goto(B + path)
    pg.wait_for_load_state('networkidle')
    pg.locator('#root main').wait_for(state='visible')

def choose(select, text):
    """Picks the option whose text contains `text` (Blazor selects are bound on change)."""
    value = select.evaluate("(s, t) => { const o = [...s.options].find(o => o.textContent.includes(t)); return o ? o.value : null; }", text)
    if value is None: raise AssertionError(f'no option "{text}" in ' + str(select.evaluate("s => [...s.options].map(o => o.textContent)")))
    select.select_option(value)

def put(locator, value):
    """Types into a field and leaves it, so fields bound on change are saved."""
    locator.fill(value); locator.press('Tab')

def sign_in(pg, user, password):
    pg.goto(B + '/login'); pg.fill('input[name=userName]', user); pg.fill('input[name=password]', password); pg.click('.ax-submit')
    pg.wait_for_load_state('networkidle')

def new_connection(pg, kind, fill):
    go(pg, '/data-sources')
    pg.get_by_role('button', name='+ Add connection', exact=True).click()
    pg.get_by_label('Connector', exact=True).select_option(label=kind)
    fill(pg)
    pg.click('button:has-text("Save connection")')
    pg.wait_for_selector('.notice:has-text("saved")', timeout=15000)

def scim(method, path, token, body=None):
    """Calls the SCIM endpoint as an identity provider would; returns (status, json or None)."""
    req = urllib.request.Request(B + '/scim/v2' + path, method=method, data=None if body is None else json.dumps(body).encode(),
                                 headers={'Authorization': 'Bearer ' + token, 'Content-Type': 'application/scim+json'})
    try:
        with urllib.request.urlopen(req, timeout=20) as r:
            raw = r.read(); return r.status, (json.loads(raw) if raw else None)
    except urllib.error.HTTPError as e:
        raw = e.read(); return e.code, (json.loads(raw) if raw else None)

def run_status(pg, url, timeout=90):
    end = time.time() + timeout
    while time.time() < end:
        pg.goto(url); pg.wait_for_load_state('networkidle'); pg.wait_for_timeout(1000)
        pill = pg.locator('.kpi').filter(has=pg.get_by_text('Status', exact=True)).locator('b').all_inner_texts()
        for s in ('Succeeded', 'Failed', 'Cancelled'):
            if s in pill: return s
        time.sleep(1)
    return 'timed out'

with sync_playwright() as p:
    # PLAYWRIGHT_CHROMIUM_EXECUTABLE: a Chromium installed outside Playwright's own folder (for example on build servers).
    browser = p.chromium.launch(executable_path=os.environ.get('PLAYWRIGHT_CHROMIUM_EXECUTABLE') or None)
    pg = browser.new_page(viewport={'width': 1440, 'height': 1000})
    errors = []
    pg.on('pageerror', lambda e: errors.append(str(e)))
    try:
        step('first-time setup creates the administrator')
        pg.goto(B + '/setup')
        pg.fill('input[name=displayName]', 'Flow Admin'); pg.fill('input[name=userName]', 'flow'); pg.fill('input[name=email]', 'flow@x.ae')
        pg.fill('input[name=password]', 'Fl0w-Test-Pass!'); pg.fill('input[name=confirm]', 'Fl0w-Test-Pass!')
        pg.click('button:has-text("Create administrator")'); pg.wait_for_url(HOME, timeout=90000)

        step('sign out and sign in again')
        pg.click('button:has-text("Sign out"), a:has-text("Sign out")'); pg.wait_for_url('**/login**', timeout=15000)
        pg.fill('input[name=userName]', 'flow'); pg.fill('input[name=password]', 'Fl0w-Test-Pass!'); pg.click('.ax-submit'); pg.wait_for_url(HOME, timeout=15000)

        step('add a CSV source by uploading a file')
        new_connection(pg, 'CSV', lambda pg: (pg.get_by_label('Name', exact=True).fill('Cars'),
                                                                  pg.set_input_files('input[type=file]', CSV), pg.wait_for_timeout(1500)))

        step('add a file export destination')
        new_connection(pg, 'File export folder (CSV or Excel)', lambda pg: (pg.get_by_label('Name', exact=True).fill('Exports'),
                                                                pg.fill('input[placeholder="curated_exports"]', 'flow_out')))

        step('build a pipeline: source, object, destination, file name')
        go(pg, '/pipelines/new')
        pg.get_by_label('Pipeline name', exact=True).fill('Cars flow')
        pg.get_by_label('Source connection').select_option(label='Cars')
        pg.get_by_role('radio', name=re.compile('cars', re.I)).check()
        pg.get_by_label('Destination connection').select_option(label='Exports')
        pg.get_by_label('File name (without .csv)', exact=True).fill('cars_out')
        pg.get_by_role('button', name='Map source columns').click()
        pg.get_by_role('option', name='Price', exact=True, include_hidden=True).first.wait_for(state='attached')
        step('save and run: the built-in agent loads the file')
        with pg.expect_response(lambda r: r.request.method == 'POST' and r.url.endswith('/designer/pipelines')) as saved:
            pg.get_by_role('button', name='Save pipeline', exact=True).click()
        response = saved.value
        if not response.ok:
            raise AssertionError('Pipeline creation failed: ' + str(response.status) + ' ' + response.text()[:500])
        pg.wait_for_url(re.compile(r'.*/pipelines/[a-fA-F0-9-]{36}$'))
        saved_pipeline_url = pg.url
        # Saving auto-deploys in Development. Execute the deployed version below.
        with pg.expect_response(lambda r: r.request.method == 'POST' and r.url.endswith('/execute')) as execution:
            pg.get_by_role('button', name='Run deployed version').click()
        result = execution.value
        check(result.ok, 'Run submission failed: ' + str(result.status))
        run_id = result.json()['id']
        pg.locator(f'a[href="/runs/{run_id}"]').click()
        pg.wait_for_url('**/runs/' + run_id)
        run_url = pg.url
        status = run_status(pg, run_url)
        check(status == 'Succeeded', f'run ended as {status}')
        out = os.path.join(DATA, 'output', 'flow_out', 'cars_out.csv')
        check(os.path.exists(out), f'{out} was not written')
        lines = open(out, encoding='utf-8-sig').read().strip().splitlines()
        check(len(lines) == 4 and 'Make' in lines[0] and 'Patrol' in ''.join(lines), f'unexpected output: {lines}')

        step('the run page shows the measured execution plan')
        go(pg, run_url.replace(B, ''))
        pg.wait_for_selector('h2:has-text("Execution plan")', timeout=15000)
        plan = pg.inner_text('table.plan')
        check('Read from the source and map columns' in plan and 'Write batches to the destination' in plan and 'Commit the destination' in plan, f'plan stages missing: {plan}')
        check('Agent' in pg.inner_text('section:has(h2:has-text("Execution plan"))'), 'plan does not say where it ran')
        pg.screenshot(path=os.path.join(SHOTS, 'run-plan.png'), full_page=True)

        step('the designer estimates the plan before a run, with the last run measured')
        go(pg, '/pipelines'); pg.wait_for_timeout(1500)
        pg.click('main a:has-text("Cars flow") >> nth=0'); pg.wait_for_load_state('networkidle')
        diagnostics = pg.locator('section').filter(has=pg.get_by_role('heading', name='Execution plan and diagnostics')).last
        diagnostics.get_by_role('button', name='Estimate execution plan').click()
        diagnostics.locator('.plan-estimate tbody tr').first.wait_for()
        est = diagnostics.inner_text()
        check('Stream through the agent' in est and 'recommended' in est and 'do not expose statistics' in est, f'estimate incomplete: {est[:600]}')
        last_rows = pg.locator('.plan-estimate table.data tbody tr').first.locator('td').nth(6).inner_text()
        check(last_rows.strip() == '3', f'last measured read should be 3 rows, got {last_rows!r}')
        pg.screenshot(path=os.path.join(SHOTS, 'designer-plan.png'), full_page=True)

        step('the advisor checks the saved pipeline and finds nothing to change in a plain copy')
        pg.click('#advisor > summary'); pg.click('#advisor button:has-text("Check this pipeline")')
        pg.wait_for_selector('#advisor :text("Nothing to suggest")', timeout=30000)

        step('the step debugger traces an unsaved new step on the sample')
        pg.get_by_label('Transformation toolbox').select_option(label='Limit')
        pg.get_by_role('button',name='Add transformation',exact=True).click(); pg.wait_for_timeout(800)
        pg.click('#debug-steps'); pg.wait_for_selector('#debug-trace', timeout=30000)
        trace = pg.inner_text('#debug-trace')
        check('No problem found on the sample' in trace and '3 source row(s) read' in trace and 'Limit' in trace, f'debugger trace unexpected: {trace[:400]}')

        step('a data contract is drafted from the saved design and activated')
        go(pg, '/pipelines'); pg.wait_for_timeout(1500)
        pg.click('main a:has-text("Cars flow") >> nth=0'); pg.wait_for_load_state('networkidle')
        if pg.locator('#contract[open]').count() == 0: pg.click('#contract > summary')
        pg.click('#contract button:has-text("Draft a contract from the saved design")')
        pg.wait_for_selector('#contract button:has-text("Activate (enforce on save)")', timeout=15000)
        pg.click('#contract button:has-text("Activate (enforce on save)")'); pg.wait_for_timeout(1500)
        check('Active' in pg.inner_text('#contract'), 'contract not active: ' + pg.inner_text('#contract')[:300])

        step('a data product groups the output; its live view computes rows without writing')
        go(pg, '/data-products'); pg.click('button:has-text("New data product")')
        pg.wait_for_selector('#product-editor')
        put(pg.locator('#product-editor label:has-text("Name") input'), 'Cars product')
        put(pg.locator('#product-editor label:has-text("Owner") input'), 'Sales data team')
        pg.check('#product-editor label.check:has-text("Cars flow") input'); pg.click('#product-editor button:has-text("Save")')
        pg.wait_for_selector('#product-detail', timeout=15000)
        pg.click('#product-detail button:has-text("Live view")'); pg.wait_for_selector('#live-view', timeout=30000)
        live = pg.inner_text('#live-view')
        check('nothing was copied or written' in live and 'Patrol' in live, f'live view unexpected: {live[:400]}')
        put(pg.locator('#product-detail input[placeholder="What this version offers"]'), 'First release')
        pg.click('#product-detail button:has-text("Publish version 1")'); pg.wait_for_timeout(1500)
        check('Published' in pg.inner_text('#product-detail'), 'product not published: ' + pg.inner_text('#product-detail')[:300])

        step('the feature store refuses an output it cannot read back, and says why')
        go(pg, '/feature-store'); pg.click('button:has-text("Register a feature set")'); pg.wait_for_selector('main section:has(> h2:text-is("Register a feature set"))')
        put(pg.locator('main section:has(> h2:text-is("Register a feature set")) label:has-text("Name") input'), 'Car prices')
        sel = pg.locator('main section:has(> h2:text-is("Register a feature set")) select').first
        sel.select_option(label=[t for t in sel.locator('option').all_text_contents() if t.startswith('Cars flow')][0]); pg.wait_for_timeout(1500)
        pg.check('fieldset:has(legend:text-is("Entity keys")) label.check:has-text("Make") input')
        pg.check('fieldset:has(legend:text-is("Features")) label.check:has-text("Price") input')
        pg.click('main section:has(> h2:text-is("Register a feature set")) button:has-text("Save")'); pg.wait_for_timeout(1500)
        check('cannot be read' in pg.inner_text('main'), 'expected the refusal for a write-only destination: ' + pg.inner_text('main')[:300])

        step('the recommendations panel lists measured advice on Needs attention')
        go(pg, '/attention'); pg.wait_for_selector('#recommendations', timeout=15000)
        check('Recommendations' in pg.inner_text('#recommendations'), 'recommendations panel missing')

        step('the run is listed with its rows and the pipeline shows its version')
        go(pg, '/runs'); pg.wait_for_timeout(2000)
        check('Cars flow' in pg.inner_text('main'), 'run not listed on Runs (or the typed pipeline name was lost)')
        pills = [t for t in pg.locator('main table .pill').all_text_contents() if t in ('Succeeded', 'Failed', 'Queued', 'Running')]
        check(len(pills) == 1, f'one "Save and run" click should start one run, found {len(pills)}: {pills}')
        go(pg, '/pipelines'); pg.wait_for_timeout(2000)
        check('Cars flow' in pg.inner_text('main'), 'pipeline not listed')

        step('make a chart and put it on a new dashboard')
        go(pg, '/charts/edit'); pg.wait_for_timeout(2500)
        csel = pg.locator('select:has(option:has-text("Cars"))').first
        csel.select_option(label=[t for t in csel.locator('option').all_text_contents() if 'Cars' in t][0]); pg.wait_for_timeout(1500)
        osel = pg.locator('select:has(option:has-text("cars.csv"))').first
        if osel.count(): osel.select_option(label=[t for t in osel.locator('option').all_text_contents() if 'cars.csv' in t][0]); pg.wait_for_timeout(2000)
        pg.click('button:has-text("Save chart")'); pg.wait_for_timeout(2500)
        check(pg.locator('[role=status]:visible:has-text("Chart saved")').count() == 1, 'chart not saved: ' + ' '.join(pg.locator('.notice:visible').all_inner_texts()))
        check(pg.locator('main canvas, main svg').count() > 0, 'no chart drawn')
        pg.locator('select:has(option:has-text("New dashboard"))').select_option(label='New dashboard')
        pg.click('main button:text-is("Add to dashboard")'); pg.wait_for_timeout(2500)
        go(pg, '/dashboards'); pg.wait_for_timeout(1000)
        check('Sum of Price by Make' in pg.inner_text('main') or pg.locator('main a[href^="/dashboards/"]').count() > 0, 'no dashboard created')

        step('the saved version is deployed (Development deploys on save) and a schedule is added, then paused')
        go(pg, '/deployments'); pg.wait_for_timeout(1000)
        check('Cars flow' in pg.inner_text('main'), 'pipeline not on Deployments')
        go(pg, '/schedules'); pg.click('button:has-text("+ New schedule")')
        choose(pg.locator('label:has-text("Pipeline") select').first, 'Cars flow'); pg.wait_for_timeout(800)
        pg.click('button:has-text("Save schedule")'); pg.wait_for_timeout(2000)
        check(pg.locator('main table:has-text("Cars flow")').count() > 0, 'schedule not listed: ' + ' '.join(pg.locator('.notice:visible').all_inner_texts()))
        pg.locator('main tr:has-text("Cars flow") button:text-is("Disable")').click(); pg.wait_for_timeout(1500)
        check(pg.locator('main tr:has-text("Cars flow") button:text-is("Enable")').count() == 1, 'schedule not paused')

        step('a backup downloads with metadata, keys and the pipeline in it')
        with pg.expect_download() as dl:
            pg.evaluate("() => { const a = document.createElement('a'); a.href = '/admin/backup/download'; a.download = ''; document.body.appendChild(a); a.click(); }")
        path = dl.value.path()
        import zipfile
        with zipfile.ZipFile(path) as z:
            names = z.namelist()
            check('metadata/pipelines.json' in names and any(n.startswith('keys/') for n in names) and 'BACKUP-INFO.txt' in names, f'backup content: {names[:10]}')
            check('Cars flow' in z.read('metadata/pipelines.json').decode('utf-8'), 'pipeline missing from the backup')

        step('change capture slots page: check now on an install without PostgreSQL change capture')
        go(pg, '/admin/change-streams'); pg.click('button:has-text("Check now")'); pg.wait_for_timeout(1500)
        check('Nothing to watch yet' in pg.inner_text('main'), 'slots page: ' + pg.inner_text('main')[:200])
        go(pg, '/attention'); check(pg.locator('main').count() == 1, 'attention page')

        step('a viewer account: signs in, sees pipelines, cannot run them or open admin pages')
        go(pg, '/admin/users'); pg.click('button:has-text("+ Add user")')
        put(pg.locator('label:has-text("Username") input'), 'viewer1')
        put(pg.locator('label:has-text("Display name") input'), 'Viewer One')
        pg.locator('label:has-text("Role") select').select_option('Viewer'); pg.wait_for_timeout(300)
        put(pg.locator('label:has-text("Initial password") input'), 'V1ewer-Pass-2026!')
        pg.click('button:has-text("Create user")'); pg.wait_for_timeout(2000)
        check(pg.locator('main tr:has-text("viewer1")').count() == 1, 'user not created: ' + ' '.join(pg.locator('.notice:visible').all_inner_texts()))
        pg.click('button:has-text("Sign out"), a:has-text("Sign out")'); pg.wait_for_url('**/login**', timeout=15000)
        sign_in(pg, 'viewer1', 'V1ewer-Pass-2026!')
        if '/account' in pg.url or pg.locator('input[type=password]').count() >= 2:
            raise AssertionError('the viewer was asked to change the password first: ' + pg.url)
        go(pg, '/pipelines'); check('Cars flow' in pg.inner_text('main'), 'viewer cannot see pipelines')
        check(pg.locator('main button:has-text("Run")').count() == 0, 'viewer has a Run button')
        go(pg, '/admin/users'); check('/admin/users' not in pg.url or 'Access' in pg.inner_text('main') or 'denied' in pg.inner_text('main').lower(), 'viewer opened an admin page')
        pg.click('button:has-text("Sign out"), a:has-text("Sign out")'); pg.wait_for_url('**/login**', timeout=15000)
        sign_in(pg, 'flow', 'Fl0w-Test-Pass!')

        step('projects: create a project, then a new connection from the project page lands in it')
        go(pg, '/projects'); pg.click('button:has-text("Quick create")')
        put(pg.locator('label:has-text("Name") input').first, 'Sales DWH')
        pg.click('main .inline-form button:text-is("Create")'); pg.wait_for_url('**/projects/*-*', timeout=15000)
        project_url = pg.url
        pg.wait_for_load_state('networkidle'); pg.wait_for_timeout(500)
        go(pg, project_url.replace(B, ''))
        pg.click('main a:has-text("Add data") >> nth=0'); pg.wait_for_url('**/data-sources?new=1', timeout=15000)
        search = pg.get_by_label('Find connector')
        search.fill('zzqq'); pg.wait_for_selector('text=No connector matches')
        search.fill('export folder')
        connector = pg.get_by_label('Connector', exact=True)
        check(connector.locator('option:has-text("File export folder")').count() == 1 and connector.locator('option:has-text("Salesforce")').count() == 0, 'connector search must filter choices')
        connector.select_option(label='File export folder (CSV or Excel)')
        pg.get_by_label('Name', exact=True).fill('Project exports')
        pg.fill('input[placeholder="curated_exports"]', 'project_exports')
        pg.click('button:has-text("Save connection")'); pg.wait_for_selector('.notice:has-text("saved")', timeout=15000)
        go(pg, project_url.replace(B, '') + '?tab=items')
        check(pg.locator('main table a:has-text("Project exports")').count() == 1, 'the new connection is not in the project: ' + pg.inner_text('main')[:300])

        step('single sign-on: map a group to a role, create a SCIM token, and provision then deactivate a person through /scim/v2')
        go(pg, '/admin/users')
        pg.click('#sso button:has-text("+ Add mapping")'); pg.wait_for_timeout(300)
        put(pg.locator('#sso input[aria-label="Group"]').first, 'DF-Engineers')
        choose(pg.locator('#sso select').first, 'Data Engineer')
        pg.click('#sso button:has-text("Save mappings")'); pg.wait_for_selector('.notice:has-text("Group mappings saved")', timeout=10000)
        check(scim('GET', '/Users', 'dfscim_wrong')[0] == 401, 'SCIM accepted a wrong token')
        pg.click('#sso button:has-text("Create SCIM token")'); pg.wait_for_selector('.token-once', timeout=10000)
        token = pg.inner_text('.token-once').strip()
        check(token.startswith('dfscim_'), 'SCIM token missing or invalid')
        st, created = scim('POST', '/Users', token, {'schemas': ['urn:ietf:params:scim:schemas:core:2.0:User'], 'userName': 'mona@acme.ae', 'externalId': 'ok-77',
                                                     'displayName': 'Mona', 'active': True, 'emails': [{'value': 'mona@acme.ae', 'primary': True}], 'roles': [{'value': 'DF-Engineers'}]})
        check(st == 201 and created['roles'][0]['value'] == 'DataEngineer', f'create: {st} {created}')
        st, found = scim('GET', '/Users?filter=' + urllib.parse.quote('userName eq "mona@acme.ae"'), token)
        check(st == 200 and found['totalResults'] == 1, f'filter: {st} {found}')
        st, _ = scim('PATCH', '/Users/' + created['id'], token, {'schemas': ['urn:ietf:params:scim:api:messages:2.0:PatchOp'], 'Operations': [{'op': 'Replace', 'path': 'active', 'value': 'False'}]})
        check(st == 200, f'patch: {st}')
        go(pg, '/admin/users')
        row = pg.locator('main tr:has-text("mona@acme.ae")')
        check(row.count() == 1 and 'Disabled' in row.inner_text(), 'provisioned person not shown as disabled: ' + (row.inner_text() if row.count() else 'missing'))
        st, _ = scim('POST', '/Groups', token, {'displayName': 'x'})
        check(st == 501, f'groups should be refused with 501, got {st}')
        pg.click('#sso button:has-text("Revoke token")'); pg.wait_for_timeout(1500)
        check(scim('GET', '/Users', token)[0] == 401, 'revoked token still works')

        step('switch to Arabic: right-to-left, and the pipeline designer speaks Arabic')
        pg.goto(B + '/culture?c=ar&r=/pipelines'); pg.wait_for_timeout(2000)
        check(pg.get_attribute('html', 'dir') == 'rtl', 'not right-to-left')
        go(pg, '/pipelines/new'); pg.wait_for_timeout(2500)
        check('حفظ وتشغيل' in pg.inner_text('main'), '"Save and run" is not in Arabic')
        check('تعيين أعمدة المصدر' in pg.inner_text('main'), 'source mapping action is not translated')
        pg.goto(saved_pipeline_url)
        pg.get_by_role('button', name='حفظ خط البيانات', exact=True).wait_for()
        pg.get_by_role('button', name='تشغيل الإصدار المنشور', exact=True).wait_for()
        pg.goto(B + '/culture?c=en&r=/overview'); pg.wait_for_timeout(1000)

        step('accessibility: every page passes WCAG 2.1 A/AA checks (axe-core), in English and in Arabic, and in the dark theme')
        import glob, re as _re
        here = os.path.dirname(os.path.abspath(__file__))
        axe = open(os.path.join(here, 'vendor', 'axe.min.js'), encoding='utf-8').read()
        pages = sorted({m for f in glob.glob(os.path.join(here, '..', '..', 'src', 'DataEngineering.Web', 'Components', 'Pages', '**', '*.razor'), recursive=True)
                        for m in _re.findall(r'@page "(/[^"{]*)"', open(f, encoding='utf-8').read())} - {'/login', '/setup'})
        # A separate context that lets the test inject the checker past the app's Content Security Policy.
        ctx = browser.new_context(bypass_csp=True, reduced_motion='reduce', viewport={'width': 1440, 'height': 900})   # final state, not mid-animation
        ap = ctx.new_page()
        ap.goto(B + '/login'); ap.fill('input[name=userName]', 'flow'); ap.fill('input[name=password]', 'Fl0w-Test-Pass!'); ap.click('.ax-submit'); ap.wait_for_url(HOME, timeout=15000)
        problems = []
        public_pages = ['/', '/login']
        for lang, theme in (('en', 'light'), ('ar', 'light'), ('en', 'dark')):
            ap.goto(B + f'/culture?c={lang}&r=/overview'); ap.wait_for_load_state('networkidle')
            ap.evaluate(f"() => localStorage.setItem('df-theme', '{theme}')")
            for r in pages + (public_pages if theme == 'dark' else []):
                ap.goto(B + r); ap.wait_for_load_state('networkidle'); ap.wait_for_timeout(300)
                ap.add_script_tag(content=axe)
                found = ap.evaluate("async () => (await axe.run(document, {runOnly: {type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']}})).violations.map(v => v.id + ' (' + v.nodes.length + '): ' + v.nodes[0].target.join(' '))")
                problems += [f'{lang} {theme} {r}: {v}' for v in found]
        ap.evaluate("() => localStorage.setItem('df-theme', 'light')")
        ap.goto(B + '/culture?c=en&r=/overview')
        ctx.close()
        if os.environ.get('A11Y_DUMP'): open(os.environ['A11Y_DUMP'], 'w').write('\n'.join(problems))
        check(not problems, f'{len(problems)} accessibility problem(s): ' + ' | '.join(problems[:8]))

        check(not errors, 'browser errors: ' + ' | '.join(errors[:3]))
        print('OK: all flows passed')
    except Exception as e:
        shot = os.path.join(DATA, 'flow-failure.png')
        try: pg.screenshot(path=shot, full_page=True)
        except Exception: pass
        print(f'FAILED at step "{STEP[0]}": {e}\nScreenshot: {shot}')
        sys.exit(1)
    finally:
        browser.close()
