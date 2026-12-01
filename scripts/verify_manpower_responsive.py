"""Browser regression checks for the live-shaped Manpower web layouts.

Runs against disposable GitHub CI SQL data only. Do not run on production:
this test registers a worker account in the target database.
"""
import os
from pathlib import Path
from uuid import uuid4

from playwright.sync_api import sync_playwright

BASE = "http://127.0.0.1:" + os.environ.get("WEB_PORT", "8105")
OUT = Path("/tmp/cy-previews")
OUT.mkdir(parents=True, exist_ok=True)
WIDTHS = (360, 390, 768, 820, 1024, 1440)
WORKER_TABS = ("home", "groups", "teams", "notices", "profile")
ADMIN_TABS = ("home", "groups", "teams", "notices", "accounts", "records", "users", "profile")


def verify(page, role, tabs):
    for width in WIDTHS:
        page.set_viewport_size({"width": width, "height": 900})
        for tab in tabs:
            response = page.goto(BASE + "/manpower?tab=" + tab, wait_until="domcontentloaded")
            assert response is not None and response.status == 200, (
                role, tab, width, None if response is None else response.status
            )
            assert page.locator(".mm-shell").count() == 1, (role, tab, width)
            assert page.evaluate(
                "document.documentElement.scrollWidth <= window.innerWidth + 1"
            ), (role, tab, width, "horizontal overflow")
            assert page.locator(".mm-top h1").is_visible(), (role, tab, width)
            if width <= 820:
                assert page.locator(".mm-menu").evaluate(
                    "node => getComputedStyle(node).position === 'fixed'"
                ), (role, tab, width, "missing bottom mobile navigation")
            if role == "admin" and tab == "users":
                assert page.locator(".mm-users-directory").count() == 1
                assert page.locator("[data-mm-users-search]").is_visible()
                assert page.locator(".mm-user-card").count() >= 1
                create = page.locator('[data-mm-panel-target="mm-create-user"]')
                assert create.is_visible()
                create.click()
                assert page.locator("#mm-create-user").is_visible()
                assert create.get_attribute("aria-expanded") == "true"
                create.click()
                assert not page.locator("#mm-create-user").is_visible()
                edit = page.locator('[data-mm-panel-target^="mm-edit-"]').first
                edit.click()
                panel_id = edit.get_attribute("aria-controls")
                assert page.locator("#" + panel_id).is_visible()
                edit.click()
                assert not page.locator("#" + panel_id).is_visible()
                deletion = page.locator("[data-mm-delete]").first
                assert deletion.is_visible()
                deletion.click()
                dialog = page.locator("#mm-user-delete-dialog")
                assert dialog.is_visible()
                delete_submit = page.locator("[data-mm-delete-submit]")
                assert delete_submit.is_disabled()
                page.locator("[data-mm-delete-confirm]").fill(deletion.get_attribute("data-mm-user-name"))
                assert delete_submit.is_enabled()
                page.locator("[data-mm-delete-cancel]").click()
                assert not dialog.is_visible()
                assert page.evaluate(
                    "document.documentElement.scrollWidth <= window.innerWidth + 1"
                ), ("admin", "users", width, "overflow after panels")
            if tab == "groups":
                assert page.locator(".mm-groups-overview").is_visible()
                if role == "admin":
                    creator = page.locator("#mm-create-group")
                    assert creator.count() == 1
                    creator.evaluate("el => el.open = true")
                    assert page.locator(".mm-create-form input[name='name']").is_visible()
                    if width == 1440:
                        assert creator.evaluate(
                            "el => el.getBoundingClientRect().width < "
                            "document.querySelector('.mm-content').getBoundingClientRect().width * 0.85"
                        )
            if tab in ("home", "accounts", "groups", "users") and width in (360, 768, 1440):
                page.screenshot(path=str(OUT / f"manpower-{role}-{tab}-{width}.png"),
                                full_page=True, animations="disabled")
        print("PASS", role, width, ",".join(tabs), flush=True)


def verify_auth(page):
    for width in WIDTHS:
        page.set_viewport_size({"width":width,"height":900})
        for route in ("login","register"):
            response = page.goto(BASE+"/manpower/"+route,wait_until="domcontentloaded")
            assert response is not None and response.status == 200, (route,width)
            assert page.locator(".mm-auth-layout").is_visible()
            assert page.locator(".mm-auth-form").is_visible()
            assert page.evaluate(
                "document.documentElement.scrollWidth <= window.innerWidth + 1"
            ), (route,width,"authentication horizontal overflow")
            assert page.evaluate(
                "getComputedStyle(document.body).fontFamily.includes('DM Sans')"
            ), (route,width,"typography theme not applied")
            assert page.locator(".mm-auth-form input[name=username]").is_visible()
            assert page.locator(".mm-auth-form input[name=password]").is_visible()
            password = page.locator(".mm-auth-form input[name=password]")
            toggle = page.locator("[data-mm-password-toggle]")
            assert password.get_attribute("type") == "password"
            toggle.click()
            assert password.get_attribute("type") == "text"
            assert toggle.get_attribute("aria-pressed") == "true"
            toggle.click()
            assert password.get_attribute("type") == "password"
            if route == "register":
                assert page.locator('input[name="name"]').is_visible()
                assert page.locator('input[name="role"]').count() == 3
                assert page.locator('input[name="role"]:checked').input_value() == "member"
                page.locator('input[name="role"][value="engineer"]').check()
                assert page.locator('input[name="role"]:checked').input_value() == "engineer"
                assert page.locator(".mm-role-choice").count() == 3
            assert page.locator('button[type="submit"]').is_visible()
            if width in (360,768,1440):
                page.screenshot(path=str(OUT/f"manpower-{route}-{width}.png"),
                    full_page=True,animations="disabled")
        print("PASS auth", width, flush=True)


with sync_playwright() as pw:
    browser = pw.chromium.launch(channel="chrome")
    try:
        auth = browser.new_context(extra_http_headers={"X-Forwarded-Proto":"https"})
        verify_auth(auth.new_page())
        auth.close()

        worker = browser.new_context(extra_http_headers={"X-Forwarded-Proto": "https"})
        page = worker.new_page()
        response = page.goto(BASE + "/manpower/register")
        assert response is not None and response.status == 200
        username = "ux_" + uuid4().hex[:12]
        page.locator('input[name="name"]').fill("Responsive QA Worker")
        page.locator('input[name="username"]').fill(username)
        page.locator('input[name="password"]').fill("ResponsiveTest!2026")
        page.locator('button[type="submit"]').click()
        page.wait_for_url("**/manpower")
        verify(page, "worker", WORKER_TABS)
        worker.close()

        password = os.environ.get("SMOKE_ADMIN_PASSWORD")
        assert password, "SMOKE_ADMIN_PASSWORD must be present in isolated CI."
        admin = browser.new_context(extra_http_headers={"X-Forwarded-Proto": "https"})
        page = admin.new_page()
        response = page.goto(BASE + "/AdminAccess")
        assert response is not None and response.status == 200
        page.locator('input[name="Username"]').fill("qa@example.test")
        page.locator('input[name="Password"]').fill(password)
        page.locator('button[type="submit"]').click()
        page.wait_for_url("**/Dashboard")
        verify(page, "admin", ADMIN_TABS)
        admin.close()
    finally:
        browser.close()
