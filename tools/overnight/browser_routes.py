"""Check HTML ownership and visible page results on a private, authenticated fixture."""
import argparse
import json
import re
import time
from pathlib import Path
from urllib.parse import urlparse
from playwright.sync_api import sync_playwright

GUID = r"[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}"
ROOT = Path(__file__).resolve().parents[2]

def run(args):
    if urlparse(args.base).hostname not in {"localhost","127.0.0.1","::1"}:
        raise ValueError("The browser fixture must run on loopback")
    templates=json.loads((ROOT/"frontend/src/screenRoutes.json").read_text(encoding="utf-8-sig"))
    pages=sorted(templates,key=lambda route: (":id" in route,route))
    evidence=[]
    ids={}
    with sync_playwright() as pw:
        browser=pw.chromium.launch(channel="chrome",headless=True)
        ctx=browser.new_context(storage_state=args.session)
        page=ctx.new_page()
        errors=[]
        page.on("pageerror",lambda error:errors.append(str(error)[:300]))
        for template in pages:
            section=template.split("/")[1]
            key="pipelines" if section=="prepare" else section
            if ":id" in template and key not in ids:
                evidence.append(dict(route=template,result="missing fixture object"))
                continue
            path=template.replace(":id",ids.get(key,""))
            errors.clear()
            start=time.monotonic()
            try:
                response=page.goto(args.base+path,wait_until="domcontentloaded",timeout=12000)
                page.wait_for_function("""()=>document.querySelector('h1,h2,[role=alert], .react-flow') && !document.querySelector('main')?.innerText?.match(/^Loading/)""",timeout=5500)
                try:
                    page.wait_for_load_state("networkidle",timeout=3500)
                except Exception:
                    pass
                for href in page.locator("a[href]").evaluate_all("(els)=>els.map(e=>e.getAttribute('href'))"):
                    match=re.match(r"^/([^/]+)/("+GUID+r")(?:$|[?#/])",href or "")
                    if match:ids.setdefault(match[1],match[2])
                row=dict(route=template,path=path,http=response.status if response else None,landed=urlparse(page.url).path,
                         headings=page.locator("h1,h2").all_text_contents()[:4],alerts=page.locator("[role=alert]").all_text_contents()[:3],
                         blazorScripts=page.locator('script[src*="blazor"]').count(),reactRoot=page.locator("#root").count(),errors=list(errors))
                row["result"]="React rendered" if row["reactRoot"] and not row["blazorScripts"] and row["headings"] and not row["errors"] else "needs review"
            except Exception as error:
                row=dict(route=template,path=path,result="needs review",reason=str(error).splitlines()[0][:300],errors=list(errors))
            row["elapsedMs"]=round(1000*(time.monotonic()-start))
            evidence.append(row)
            Path(args.output).write_text(json.dumps(evidence,indent=2,ensure_ascii=False),encoding="utf-8")
        browser.close()
    Path(args.output).write_text(json.dumps(evidence,indent=2,ensure_ascii=False),encoding="utf-8")

if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--base",required=True)
    parser.add_argument("--session",required=True)
    parser.add_argument("--output",required=True)
    run(parser.parse_args())
