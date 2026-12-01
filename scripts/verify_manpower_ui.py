"""Playwright UI acceptance tests against isolated SQL-backed Cytech Manpower."""
import os
from playwright.sync_api import sync_playwright, expect

BASE=os.getenv("MANPOWER_SMOKE_URL","http://localhost:8105").rstrip("/")
PASSWORD=os.environ["MANPOWER_SMOKE_PASSWORD"]

with sync_playwright() as pw:
    browser=pw.chromium.launch(channel="chrome")
    page=browser.new_page(viewport={"width":1440,"height":900},
                         extra_http_headers={"X-Forwarded-Proto":"https"})
    errors=[]
    page.on("pageerror",lambda e: errors.append(str(e)))
    # Simulates the host-only Cloudflare HTTPS terminating proxy.
    page.route("**/*",lambda route: route.continue_()
       if route.request.url.startswith(BASE+"/") else route.abort())
    resp=page.goto(BASE+"/manpower")
    assert resp.ok,(resp.status,resp.url)
    expect(page.locator("form[data-form=auth]")).to_be_visible()
    page.locator('input[name="username"]').fill("qa-manpower")
    page.locator('input[name="password"]').fill(PASSWORD)
    page.locator('form[data-form=auth] button[type=submit]').click()
    expect(page.locator(".mp-shell")).to_be_visible(timeout=10000)
    expect(page.get_by_role("heading",name="Hello, QA")).to_be_visible()
    for section in ["Teams","Groups","Notices","Accounts","Records"]:
        page.locator(".mp-sidebar .mp-nav button",has_text=section).click()
        expect(page.locator(".mp-shell")).to_be_visible()
        assert page.locator(".mp-main").count()==1
    page.locator(".mp-sidebar .mp-nav button",has_text="Teams").click()
    page.get_by_role("button",name="+ Create team").click()
    expect(page.locator("dialog.mp-dialog")).to_be_visible()
    page.locator('dialog.mp-dialog input[name="name"]').fill("Web QA Team")
    page.locator('dialog.mp-dialog textarea[name="description"]').fill("Browser end-to-end regression")
    page.get_by_role("button",name="CREATE TEAM").click()
    expect(page.get_by_role("heading",name="Web QA Team")).to_be_visible(timeout=8000)

    for width in [360,390,768,1024,1440]:
        page.set_viewport_size({"width":width,"height":900})
        for section in ["Home","Groups","Accounts","Records"]:
            if width<=820:
                page.locator(".mp-bottomnav button",has_text=section).click()
            else:
                page.locator(".mp-sidebar .mp-nav button",has_text=section).click()
            expect(page.locator(".mp-shell")).to_be_visible()
            assert page.evaluate("document.documentElement.scrollWidth <= innerWidth"),(width,section)
        if width in [360,768,1440]:
            page.screenshot(path=f"/tmp/cy-previews/manpower-{width}.png")
    assert not errors,errors
    browser.close()
print("CYTECH MANPOWER UI E2E PASS: login, desktop/mobile navigation, team create, 5 responsive widths")
