"""
Project Intelligence, clicked through the real web app with its built-in agent: runs fail for real, the analysis finds it,
a typed fix is previewed, tested on sample rows, approved, deployed, verified on the next real run, and the finding resolves.
Usage: python3 intelligence.py <base url> <data folder> <screenshot folder> <project id> <clean pipeline id> <checked pipeline id>
Started by the test suite ("browser: Project Intelligence" test). Exits non-zero on the first failed step.
"""
import os, sys, time
from playwright.sync_api import sync_playwright

B, DATA, SHOTS, PROJECT, CLEAN, CHECKED = sys.argv[1].rstrip('/'), sys.argv[2], sys.argv[3], sys.argv[4], sys.argv[5], sys.argv[6]
INTEL = f'/projects/{PROJECT}/intelligence'
STEP = ['start']

def step(name):
    STEP[0] = name
    print('  step:', name, flush=True)

def check(ok, what):
    if not ok:
        raise AssertionError(what)

def go(pg, path):
    pg.goto(B + path)
    pg.wait_for_load_state('networkidle')
    pg.locator('#root main').wait_for(state='visible')

def shot(pg, name):
    pg.screenshot(path=os.path.join(SHOTS, name), full_page=True)
    print('  screenshot:', name, flush=True)

def run_status(pg, url, timeout=120):
    end = time.time() + timeout
    while time.time() < end:
        pg.goto(url); pg.wait_for_load_state('networkidle'); pg.wait_for_timeout(1000)
        pill = pg.locator('.kpi').filter(has=pg.get_by_text('Status', exact=True)).locator('b').all_inner_texts()
        for s in ('Succeeded', 'Failed', 'Cancelled'):
            if s in pill: return s
        time.sleep(1)
    return 'timed out'

def run_now(pg, pipeline_id):
    go(pg, f'/pipelines/{pipeline_id}')
    with pg.expect_response(lambda r: r.request.method == 'POST' and r.url.endswith('/execute')) as execution:
        pg.get_by_role('button', name='Run deployed version').click()
    response = execution.value
    check(response.ok, 'Run submission failed: ' + str(response.status))
    run_id = response.json()['id']
    pg.locator(f'a[href="/runs/{run_id}"]').click()
    pg.wait_for_url('**/runs/**', timeout=20000)
    return run_status(pg, pg.url.split('?')[0])

def card(pg, title_part):
    return pg.locator('.intel-card', has=pg.locator('.intel-title', has_text=title_part)).first

def axe_check(pg, axe, label):
    pg.add_script_tag(content=axe)
    found = pg.evaluate("async () => (await axe.run(document, {runOnly: {type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']}})).violations.map(v => v.id + ' (' + v.nodes.length + '): ' + v.nodes[0].target.join(' '))")
    check(not found, f'{label}: {len(found)} accessibility problem(s): ' + ' | '.join(found[:6]))

with sync_playwright() as p:
    browser = p.chromium.launch(executable_path=os.environ.get('PLAYWRIGHT_CHROMIUM_EXECUTABLE') or None)
    ctx = browser.new_context(bypass_csp=True, viewport={'width': 1440, 'height': 1000}, reduced_motion='reduce')
    pg = ctx.new_page()
    errors = []
    pg.on('pageerror', lambda e: errors.append(str(e)))
    here = os.path.dirname(os.path.abspath(__file__))
    axe = open(os.path.join(here, 'vendor', 'axe.min.js'), encoding='utf-8').read()
    try:
        step('sign in')
        pg.goto(B + '/login'); pg.fill('input[name=userName]', 'admin'); pg.fill('input[name=password]', 'Adm1n-Password'); pg.click('.ax-submit')
        pg.wait_for_load_state('networkidle'); pg.wait_for_timeout(1000)
        check('/login' not in pg.url, 'sign-in failed: ' + pg.url)

        step('real runs: the clean pipeline loads; the checked one fails twice on its quality rule')
        check(run_now(pg, CLEAN) == 'Succeeded', 'clean run did not succeed')
        for i in range(2):
            s = run_now(pg, CHECKED)
            check(s == 'Failed', f'checked run {i + 1} ended as {s}')
        check('Quality rule(s) failed' in pg.inner_text('main'), 'the failure is not the quality rule')

        step('the project workspace links to Project Intelligence')
        go(pg, f'/projects/{PROJECT}')
        pg.click('.tabs a:has-text("Project Intelligence")'); pg.wait_for_url('**/intelligence', timeout=15000)
        pg.wait_for_load_state('networkidle'); pg.wait_for_timeout(800)
        # The scheduler may already have run its first daily check when the app started; either way the failures are not in it yet
        # or are found by the next pass. The button analyses now.
        before = pg.inner_text('.intel-summary')
        check('has not been analysed yet' in before or 'Daily check' in pg.inner_text('body') or ('confirmed problem(s)' in before and 'possible issue(s)' in before and 'improvement(s)' in before), 'summary: ' + before)
        shot(pg, 'intel-0-before-analysis.png')

        step('analyze: findings appear as prioritised cards with a summary sentence')
        pg.click('button:has-text("Analyze project")')
        pg.wait_for_selector('.notice:has-text("Analysis finished")', timeout=60000)
        summary = pg.inner_text('.intel-summary')
        check('confirmed problem(s)' in summary, 'summary: ' + summary)
        titles = pg.locator('.intel-card .intel-title').all_inner_texts()
        check(any('Priced listings keeps failing' in t for t in titles), 'no repeated-failure card: ' + ' | '.join(titles))
        check(any('has empty or repeated values in the source' in t for t in titles), 'no key card: ' + ' | '.join(titles))
        first = pg.locator('.intel-card').first.inner_text()
        check('Problem' in first, 'the first card is not a problem: ' + first[:200])
        check('{"' not in pg.inner_text('main'), 'raw JSON on the page')
        shot(pg, 'intel-1-overview.png')

        step('details: evidence, impact, recommendation, outcome, confidence, the pipeline drawn, history; advanced details folded')
        c = card(pg, 'Priced listings keeps failing')
        c.locator('button:has-text("Review evidence")').click(); pg.wait_for_timeout(1500)
        d = c.inner_text()
        for part in ('Evidence', 'Failed runs in a row', 'Business impact', 'Recommended solution', 'Quarantine rows failing', 'Expected outcome', 'Confidence', 'Dealer listings', 'Curated exports', 'History'):
            check(part in d, f'"{part}" missing in the details')
        check(c.locator('details.intel-advanced').get_attribute('open') is None, 'advanced details are open by default')
        check(c.locator('.intel-flow .node').count() >= 2, 'no pipeline drawing')
        shot(pg, 'intel-2-details.png')
        axe_check(pg, axe, 'English, details open')

        step('preview the typed change: a plan on a copy; the pipeline is unchanged')
        c.locator('button:has-text("Preview improvement")').click(); pg.wait_for_timeout(2000)
        c = card(pg, 'Priced listings keeps failing')
        plan = c.locator('.intel-plan').inner_text()
        check('Previewed' in plan and 'Built on a copy of version 1' in plan, 'plan: ' + plan[:400])

        step('test on sample rows (in memory), then approve: saved as version 2 and deployed (Development)')
        c.locator('button:has-text("Test on sample rows")').click(); pg.wait_for_timeout(4000)
        c = card(pg, 'Priced listings keeps failing')
        plan = c.locator('.intel-plan').inner_text()
        check('Tested' in plan and 'Nothing was written' in plan, 'test: ' + plan[:600])
        shot(pg, 'intel-3-plan-tested.png')
        c.locator('button:has-text("Approve: save and deploy")').click()
        pg.wait_for_selector('.notice:has-text("Saved as version 2 and deployed")', timeout=30000)

        step('a real run of version 2 succeeds; the plan is verified with before and actual values')
        check(run_now(pg, CHECKED) == 'Succeeded', 'the changed pipeline did not succeed')
        check('Version 2' in pg.inner_text('main') or 'v2' in pg.inner_text('main'), 'the run is not version 2')
        go(pg, INTEL)
        c = card(pg, 'Priced listings keeps failing')
        c.locator('button:has-text("Review evidence")').click(); pg.wait_for_timeout(1500)
        plan = c.locator('.intel-plan').inner_text()
        check('Verified' in plan and 'Succeeded' in plan, 'not verified: ' + plan[:800])
        shot(pg, 'intel-4-verified.png')

        step('the next analysis resolves the finding; it moves to History')
        pg.click('button:has-text("Analyze project")')
        pg.wait_for_selector('.notice:has-text("Analysis finished")', timeout=60000)
        check(not any('Priced listings keeps failing' in t for t in pg.locator('.intel-card .intel-title').all_inner_texts()), 'still open')
        go(pg, INTEL + '?tab=closed')
        closed = pg.inner_text('.intel-cards')
        check('Priced listings keeps failing' in closed and 'Resolved' in closed, 'not in history: ' + closed[:400])

        step('acknowledge changes nothing; dismiss needs a reason')
        go(pg, INTEL)
        k = card(pg, 'Key Id of Priced listings')
        k.get_by_role("button", name="Review evidence").click()
        k.locator('button:has-text("Acknowledge")').click()
        pg.wait_for_selector('.notice:has-text("Acknowledged. The pipeline was not changed.")', timeout=15000)
        k = card(pg, 'Key Id of Priced listings')
        dismiss = k.get_by_role("button", name="Dismiss", exact=True)
        check(dismiss.is_disabled(), 'dismiss without a reason is possible')
        reason = k.get_by_label("Dismissal reason")
        reason.fill("   ")
        check(dismiss.is_disabled(), 'dismiss with whitespace is possible')
        reason.fill('Legacy ids, fixed in the dealer system next month')
        dismiss.click()
        pg.wait_for_selector('.notice:has-text("Dismissed.")', timeout=15000)

        step('the analyses tab lists why each analysis ran and what it found')
        go(pg, INTEL + '?tab=analyses')
        a = pg.inner_text('main table')
        check('Analysis requested by admin' in a, 'analyses: ' + a[:300])
        shot(pg, 'intel-5-analyses.png')

        step('Arabic: right-to-left, labels and finding sentences in Arabic')
        pg.goto(B + f'/culture?c=ar&r={INTEL}'); pg.wait_for_load_state('networkidle'); pg.wait_for_timeout(1500)
        check(pg.get_attribute('html', 'dir') == 'rtl', 'not right-to-left')
        main = pg.inner_text('main')
        for part in ('ذكاء المشروع', 'تحليل المشروع', 'يحتاج إلى نظرة', 'له قيم فارغة أو مكررة في المصدر'):
            check(part in main, f'"{part}" not shown in Arabic')
        pg.locator('.intel-card button:has-text("التفاصيل")').first.click(); pg.wait_for_timeout(1500)
        check('الأدلة' in pg.inner_text('main'), 'details not in Arabic')
        shot(pg, 'intel-6-arabic.png')
        axe_check(pg, axe, 'Arabic, details open')
        pg.goto(B + f'/culture?c=en&r={INTEL}'); pg.wait_for_timeout(800)

        check(not errors, 'browser errors: ' + ' | '.join(errors[:3]))
        print('OK: Project Intelligence demo passed')
    except Exception as e:
        f = os.path.join(SHOTS, 'intel-failure.png')
        try: pg.screenshot(path=f, full_page=True)
        except Exception: pass
        print(f'FAILED at step "{STEP[0]}": {e}\nScreenshot: {f}')
        sys.exit(1)
    finally:
        browser.close()
