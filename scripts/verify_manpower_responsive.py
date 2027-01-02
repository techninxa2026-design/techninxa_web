"""Browser regression checks for the live-shaped Manpower web layouts.

Runs against disposable GitHub CI SQL data only. Do not run on production:
this test registers a worker account in the target database.
"""
import os
import json
import struct
import zlib
from pathlib import Path
from uuid import uuid4

from playwright.sync_api import sync_playwright

BASE = "http://127.0.0.1:" + os.environ.get("WEB_PORT", "8105")
OUT = Path("/tmp/cy-previews")
OUT.mkdir(parents=True, exist_ok=True)
WIDTHS = (360, 390, 768, 820, 1024, 1440)
WORKER_TABS = ("home", "groups", "teams", "notices", "profile")
ADMIN_TABS = ("home", "groups", "teams", "notices", "accounts", "records", "users", "profile", "appeals", "availability")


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
                password = page.locator("#mm-create-worker-password")
                reveal = page.locator('[data-mm-reveal-password]')
                assert password.get_attribute("type") == "password"
                reveal.click()
                assert password.get_attribute("type") == "text"
                assert reveal.get_attribute("aria-pressed") == "true"
                reveal.click()
                assert password.get_attribute("type") == "password"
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
            if role == "admin" and tab == "accounts":
                assert page.locator(".mm-payroll-table").evaluate("""el =>
                    el.querySelector('th').offsetWidth >= 150 &&
                    el.getBoundingClientRect().right <= innerWidth+1 &&
                    (el.scrollWidth <= el.clientWidth || getComputedStyle(el).overflowX === 'auto')
                """), (width, "payroll table spacing")
            if tab == "groups":
                assert page.locator(".mm-groups-overview").is_visible()
                if width <= 820 and page.locator(".mm-group-list").count():
                    assert page.locator(".mm-group-list").evaluate(
                        "el => el.scrollWidth <= el.clientWidth+1 && el.querySelector('input').offsetWidth > 200"
                    ), (role, width, "clipped workspace search")
                if role == "admin":
                    creator = page.locator("#mm-create-group")
                    assert creator.count() == 1
                    creator.evaluate("el => el.open = true")
                    assert page.locator(".mm-create-form input[name='name']").is_visible()
                    names = page.locator(".mm-group-team-option:visible > span:last-child")
                    assert names.count() and names.evaluate_all(
                        "els => els.every(el => el.offsetWidth >= 100 && el.scrollWidth <= el.clientWidth + 1)"
                    ), (width, "team names compressed")
                    if width == 1440:
                        assert creator.evaluate(
                            "el => el.getBoundingClientRect().width < "
                            "document.querySelector('.mm-content').getBoundingClientRect().width * 0.85"
                        )
            if tab in ("home", "accounts", "groups", "users", "teams") and width in (360, 768, 1440):
                page.evaluate("window.scrollTo({top:0,behavior:'instant'})")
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
            assert page.locator(".mm-auth-form .mm-error").count()==0, "Empty authentication error box"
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


def sample_permit_photo():
    # An unreadable image for testing the error and manual-entry fallback.
    width, height = 1024, 800
    row = bytes([0]) + (bytes([242, 238, 231]) * width)
    compressed = zlib.compress(row * height)
    def chunk(tag, payload):
        content = tag + payload
        return struct.pack(">I", len(payload)) + content + struct.pack(">I", zlib.crc32(content))
    return (b"\x89PNG\r\n\x1a\n"
            + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0))
            + chunk(b"IDAT", compressed) + chunk(b"IEND", b""))


def verify_admin_journeys(page):
    fixture = json.loads(Path("/tmp/cy-manpower-browser-personas.json").read_text(encoding="utf-8"))
    group = fixture["groupId"]
    for width in (390, 1440):
        page.set_viewport_size({"width":width,"height":900})

        # Group first shows Team cards; individual room tabs are not exposed
        # until a Team has been selected.
        response = page.goto(BASE + "/manpower?tab=groups&groupId=" + group)
        assert response.status == 200
        assert page.locator(".mm-team-directory-card").count() >= 2
        assert page.locator('#mm-chat').count()==0, "Group directory leaked Team chat"
        assert page.locator(".mm-group-choice").count() > 0
        search_groups = page.locator('[data-mm-group-search]')
        search_groups.fill("no-matching-project-zzzz")
        assert page.locator('[data-mm-group-choice]:visible').count()==0
        search_groups.fill("")
        assert page.locator('[data-mm-group-choice]:visible').count()>0

        # Created Team picker remains at Group level, never inside a Team room.
        assign = page.locator('form[action="/manpower/groups/teams/save"]').first
        assert assign.count() == 1, "No group Team editor available"
        assign.locator("xpath=..").evaluate("e=>e.open=true")
        picker = assign.locator("[data-mm-member-picker]")
        assert picker.is_visible()
        assert assign.locator("select[multiple]").count() == 0
        options = picker.locator("input[name=teamIds]")
        assert options.count() > 0, "No created Teams available"
        assert "team" in picker.locator("[data-mm-picker-feedback]").inner_text().lower()
        options.first.check()
        assert "1 team selected" in picker.locator("[data-mm-picker-feedback]").inner_text()
        assert "1 selected" in picker.locator("[data-mm-picker-count]").inner_text()
        query = picker.locator("[data-mm-picker-search]")
        query.fill("no-such-team-ever")
        assert picker.locator(".mm-picker-option:visible").count() == 0
        assert options.first.is_checked(), "Filtering must not remove Team selection"
        query.fill("")
        assert picker.locator(".mm-picker-option:visible").count() > 0
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth+1")

        # Enter an actual Team room and verify the five independent sections.
        target_team=fixture["teamsByRole"]["supervisor"]
        response=page.goto(BASE + "/manpower?tab=groups&groupId="+group+"&teamId="+target_team)
        assert response.status==200
        assert page.locator('[role="tablist"] [role="tab"]').count()==6
        assert page.locator('#mm-chat').is_visible()
        assert not page.locator('#mm-attendance').is_visible()
        assert page.locator('#mm-tab-notices').count()==1
        page.locator('#mm-tab-people').click()
        assert page.locator('#mm-people').is_visible()
        assert not page.locator('#mm-chat').is_visible()
        assert page.locator('#mm-tab-people').get_attribute('aria-selected') == 'true'

        # Existing complaint status remains selected when editing, rather than
        # misleadingly resetting to Open.
        status = page.locator('form[action="/manpower/groups/complaint-status"] select')
        if status.count():
            assert status.first.input_value() in ("Open","Under Review","Resolved")

        # One workspace panel at a time. Publishing opens a focused guided
        # dialog. Verify both permit paths without submitting payroll data.
        page.locator('#mm-tab-workevents').click()
        page.locator('[data-mm-edit-event]').first.click()
        event_form=page.locator('[data-mm-workevent-form]')
        assert event_form.locator('[name=title]').input_value()=='Cross-team PO review QA'
        assert event_form.locator('[name=memberIds]:checked').count()==1
        assert 'cross-review.pdf' in event_form.locator('[data-mm-existing-document]').inner_text()
        event_form.locator('[name=requiredWorkerCount]').fill('20')
        event_form.locator('[name=memberIds]:not(:checked)').first.check()
        assert event_form.locator('button[type=submit]').is_enabled()
        assert '2 assigned' in event_form.locator('output').inner_text()
        page.once('dialog',lambda dialog: dialog.accept())
        event_form.locator('[data-mm-cancel-edit]').click()
        assert event_form.get_attribute('action').endswith('/create')
        assert event_form.locator('[name=memberIds]:checked').count()==0
        page.locator('#mm-tab-attendance').click()
        assert page.locator('#mm-attendance').is_visible()
        assert not page.locator('#mm-people').is_visible()
        panel = page.locator('#mm-attendance-dialog')
        assert panel.count() == 1
        page.locator('#mm-attendance [data-mm-open-attendance]').click()
        assert panel.is_visible()
        assert panel.locator('[data-mm-wizard-step="0"]').is_visible()
        assert not panel.locator('[data-mm-wizard-step="1"]').is_visible()
        file_input = panel.locator('#mm-permit-file')
        publish = panel.locator('#mm-publish-button')
        assert publish.is_disabled()
        next_step=panel.locator('#mm-attendance-next-0')
        code=panel.locator('#mm-confirmed-code')
        assert next_step.is_disabled()
        work_date=panel.locator('[name=workDate]')
        date_alert=panel.locator('#mm-attendance-date-message')
        if work_date.input_value()!=fixture['workDate']:
            work_date.fill(fixture['workDate'])
        date_alert.wait_for(state='visible')
        assert 'already been published for this group' in date_alert.inner_text()
        code.fill('01234')
        assert next_step.is_disabled(), 'A permit cannot override a previously published work date'
        code.fill('')
        with page.expect_response(lambda r:'/attendance/published?' in r.url and fixture['openDate'] in r.url):
            work_date.fill(fixture['openDate'])
        date_alert.wait_for(state='hidden')
        with page.expect_response(lambda r:r.url.endswith('/attendance/scan'),timeout=90000) as ocr:
            file_input.set_input_files("/tmp/cy-permit-qa.jpg")
        assert ocr.value.status==200,ocr.value.text()
        page.wait_for_function("document.querySelector('#mm-confirmed-code').value==='16385'")
        assert code.get_attribute('readonly') is not None
        panel.locator('#mm-photo-preview').wait_for(state="visible")
        assert next_step.is_enabled()
        assert panel.evaluate("(dialog) => new FormData(dialog.querySelector('form')).get('permit').name")=="cy-permit-qa.jpg"
        panel.locator('[data-mm-remove-photo]').click()
        assert next_step.is_disabled() and code.input_value()==''
        assert code.is_editable()
        code.fill('163')
        assert next_step.is_disabled()
        code.fill('16385')
        assert next_step.is_enabled()
        panel.locator('input[name="workplace"]').fill('Plant B')
        panel.locator('select[name="workedUnderCompany"]').select_option(index=1)
        assert panel.locator('select[name="reviewEngineerId"]').input_value()==''
        assert next_step.is_enabled()
        assert publish.is_disabled(), 'Must review hours and final confirmation'
        panel.locator('#mm-attendance-next-0').click()
        assert panel.locator('[data-mm-wizard-step="1"]').is_visible()
        assert panel.locator('[data-mm-attendance-row]').count()>0
        attendance_rows=panel.locator('[data-mm-attendance-row]')
        for i in range(attendance_rows.count()):
            row=attendance_rows.nth(i)
            box=row.locator('[data-mm-status]')
            assert box.get_attribute('type')=='checkbox'
            assert box.is_checked()==(row.get_attribute('data-mm-permanent')=='true')
            assert 'ADMIN' not in row.locator('.mm-worker-check small').inner_text().upper()
            box.uncheck()
        assert not panel.locator('select[data-mm-status]').count()
        panel.locator('[data-mm-wizard-step="1"] [data-mm-wizard-next]').click()
        assert panel.locator('[data-mm-wizard-step="2"]').is_visible()
        panel.locator('[data-mm-wizard-step="2"] [data-mm-wizard-back]').click()
        first=attendance_rows.first
        first.locator('[data-mm-status]').check()
        first.locator('[data-mm-overtime]').fill('2')
        first.locator('[data-mm-status]').uncheck()
        assert first.locator('[data-mm-overtime]').is_disabled()
        assert first.locator('[data-mm-overtime]').input_value()=='0'
        first.locator('[data-mm-status]').check()
        first.locator('[data-mm-overtime]').fill('1')
        assert first.locator('[data-mm-day]').inner_text()=='1 day'
        assert '1h overtime' in panel.locator('#mm-crew-live-summary').inner_text()
        panel.locator('[data-mm-wizard-step="1"] [data-mm-wizard-next]').click()
        assert panel.locator('[data-mm-wizard-step="2"]').is_visible()
        assert '16385' in panel.locator('#mm-review-summary').inner_text()
        assert publish.is_disabled()
        panel.locator('#mm-review-confirm').check()
        assert publish.is_enabled()
        summary=panel.locator('#mm-review-summary').inner_text()
        assert 'Cytech' in summary and 'Plant B' in summary
        # Changing evidence always requires fresh confirmation.
        with page.expect_response(lambda r:r.url.endswith('/attendance/scan'),timeout=90000):
            file_input.set_input_files({
                "name":"replacement-permit.png","mimeType":"image/png",
                "buffer":sample_permit_photo()
            })
        panel.locator('#mm-permit-status.mm-red-text').wait_for(state='attached')
        assert publish.is_disabled()
        assert not panel.locator('#mm-review-confirm').is_checked()
        assert code.input_value()=='' and next_step.is_disabled()
        if width==1440:
            # The remaining free date can still be saved from the same draft.
            panel.locator('[data-mm-wizard-step="2"] [data-mm-wizard-back]').click()
            panel.locator('[data-mm-wizard-step="1"] [data-mm-wizard-back]').click()
            panel.locator('[data-mm-remove-photo]').click()
            code.fill('63849')
            next_step.click()
            panel.locator('[data-mm-wizard-step="1"] [data-mm-wizard-next]').click()
            panel.locator('#mm-review-confirm').check()
            with page.expect_response(lambda r:r.url.endswith('/attendance/publish')) as saved:
                publish.click()
            assert saved.value.status==200
            saved_card=page.locator('#mm-attendance .mm-attendance-card').filter(has_text='63849')
            saved_card.wait_for(state='visible')
            assert saved_card.count()==1 and fixture['openDate'] in saved_card.inner_text()
            assert page.url.endswith('#mm-attendance') and not panel.is_visible()
            page.locator('[data-mm-open-attendance]').first.click()
            work_date.fill(fixture['openDate'])
            date_alert.wait_for(state='visible')
            assert fixture['openDate'] in date_alert.inner_text()
        panel.locator('[data-mm-close-attendance]').first.click()
        assert not panel.is_visible()
        response=page.goto(BASE+"/manpower?tab=records")
        filters=page.locator('[data-mm-report-filter]')
        tools=page.locator('.mm-ar-filters summary')
        assert page.locator('.mm-ar-card').count()>1
        page.screenshot(path=str(OUT/f"manpower-record-grid-{width}.png"))
        if width==390:
            assert not filters.is_visible() and tools.is_visible()
            assert page.locator('.mm-ar-card').first.bounding_box()['y'] < 400
            tools.click()
        assert filters.is_visible()
        filters.locator('[name=groupId]').select_option(group)
        filters.locator('[name=fromDate]').fill(fixture['workDate'])
        filters.locator('[name=toDate]').fill(fixture['workDate'])
        filters.locator('button[formnovalidate]').click()
        assert page.locator('[data-mm-report-filter] [name=fromDate]').input_value()==fixture['workDate']
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth+1")
        if width==390:
            assert fixture['workDate'] in tools.inner_text()
            tools.click()
        with page.expect_download() as download:
            page.locator('[data-mm-report-filter] button[value=csv]').click()
        assert download.value.suggested_filename=='Cytech_Attendance_'+fixture['workDate']+'.csv'
        contents=Path(download.value.path()).read_text(encoding='utf-8-sig')
        assert '16385' in contents and '01234' not in contents and '12345' not in contents
        # The entire card is a native link, with a separate destructive action.
        card=page.locator('.mm-ar-card').filter(has_text='16385')
        assert card.count()==1 and not page.locator('.mm-ar-members').count()
        if width==390:
            tools.click()
            assert not filters.is_visible()
        page.evaluate("window.scrollTo(0,0)")
        page.screenshot(path=str(OUT/f"manpower-record-cards-{width}.png"),full_page=True)
        card.click(position={'x':60,'y':35})
        page.locator('.mm-ar-full').wait_for(state='visible')
        assert 'reportId=' in page.url and page.locator('.mm-ar-members tbody tr').count()>0
        assert page.locator('.mm-ar-full a[href$="/permit"]').is_visible()
        assert page.evaluate('document.documentElement.scrollWidth <= innerWidth+1')
        page.screenshot(path=str(OUT/f"manpower-record-detail-{width}.png"),full_page=True)
        page.locator('.mm-ar-full .mm-ar-delete').click()
        confirm=page.locator('#mm-delete-report')
        assert confirm.is_visible() and '16385' in confirm.inner_text()
        assert confirm.locator('button[type=button]').evaluate('e => e===document.activeElement')
        page.screenshot(path=str(OUT/f"manpower-record-confirm-{width}.png"))
        confirm.locator('button[type=button]').click()
        assert not confirm.is_visible() and page.locator('.mm-ar-members').is_visible()
        page.locator('.mm-ar-back').click()
        assert filters.locator('[name=groupId]').input_value()==group
        assert filters.locator('[name=fromDate]').input_value()==filters.locator('[name=toDate]').input_value()==fixture['workDate']
        card.locator('.mm-ar-delete').click()
        assert confirm.is_visible() and 'reportId=' not in page.url
        page.keyboard.press('Escape')
        confirm.wait_for(state='hidden')
        assert card.is_visible()
        if width==1440:
            # Delete only this journey's extra draft publication in disposable CI.
            page.goto(BASE+f"/manpower?tab=records&groupId={group}&fromDate={fixture['openDate']}&q=63849")
            page.locator('.mm-ar-card .mm-ar-delete').click()
            assert '63849' in confirm.inner_text()
            with page.expect_response(lambda r: r.url.endswith('/delete') and r.request.method=='POST') as deletion:
                confirm.locator('button[type=submit]').click()
            assert deletion.value.status==302
            page.locator('.mm-alert.success').wait_for(state='visible')
            assert page.locator('.mm-ar-card').count()==0 and filters.locator('[name=q]').input_value()=='63849'
            assert filters.locator('[name=fromDate]').input_value()==fixture['openDate']
            assert filters.locator('[name=groupId]').input_value()==group
            page.goto(BASE+f"/manpower?tab=records&groupId={group}&fromDate={fixture['workDate']}")
            assert card.is_visible()
        print("PASS report cards, detail, filters and delete controls",width,flush=True)

        page.goto(BASE + "/manpower?tab=users")
        sections=page.locator('[data-mm-category]')
        assert sections.evaluate_all("els=>els.map(e=>e.dataset.mmCategory)")[:2]==['engineers','workers']
        eng_section=page.locator('[data-mm-category="engineers"]')
        workers=page.locator('[data-mm-category="workers"]')
        assert 'QA Browser Engineer' in eng_section.inner_text() and 'QA Browser Engineer' not in workers.inner_text()
        assert 'QA Supervisor' in workers.inner_text()
        search=page.locator('[data-mm-users-search]')
        search.fill('QA Browser Engineer')
        assert not workers.is_visible() and eng_section.locator('[data-mm-category-count]').inner_text()=='1'
        search.fill('no_such_account_qa_xx')
        assert page.locator('[data-mm-user-empty]').is_visible()
        search.fill('')
        assert workers.is_visible() and not page.locator('[data-mm-user-empty]').is_visible()
        print("PASS separated engineer and worker cards and search",width,flush=True)
        leader=page.locator('.mm-user-card').filter(has_text='QA Supervisor').first
        leader.locator('[data-mm-panel-target^="mm-role-"]').click()
        assignment=leader.locator('[data-mm-assign-team]')
        team_input=assignment.locator('select[name="teamId"]')
        assert team_input.is_disabled()
        assignment.locator('select[name="groupId"]').select_option(group)
        assert team_input.is_enabled()
        team_input.select_option(target_team)
        assert assignment.locator('select[name="role"]').input_value()=='supervisor'
        # The surrounding label causes Playwright's is_disabled() to check
        # the select. Verify the actual option while Member remains available.
        def assert_leader_option(form,disabled):
            assert form.locator('select[name="role"]').is_enabled()
            assert form.locator('option[value="supervisor"]').evaluate("option => option.disabled")==disabled
            assert form.locator('option[value="member"]:enabled').count()==1
        assert_leader_option(assignment,False)
        team_input.select_option(fixture["teamsByRole"]["engineer"])
        assert_leader_option(assignment,True)
        assert assignment.locator('select[name="role"]').input_value()=='member'
        assert "already leads API integration crew" in assignment.locator("[data-mm-leader-note]").inner_text()
        team_input.select_option(target_team)
        assert_leader_option(assignment,False)
        assert assignment.locator('select[name="role"]').input_value()=='supervisor'
        assert team_input.locator('option:enabled:not([value=""])').count()==len(set(fixture['teamsByRole'].values()))
        applicant=page.locator('.mm-user-card').filter(has_text='QA Browser Engineer').first
        applicant.locator('[data-mm-panel-target^="mm-role-"]').click()
        assign_other=applicant.locator('[data-mm-assign-team]')
        assign_other.locator('select[name="groupId"]').select_option(group)
        assign_other.locator('select[name="teamId"]').select_option(target_team)
        assert_leader_option(assign_other,True)
        assert "QA Supervisor already leads this team" in assign_other.locator("[data-mm-leader-note]").inner_text()
        print("PASS team-specific admin role picker",width,flush=True)

        # Admin creates users in either Users or Accounts with an explicit
        # requested role, not an involuntary Member fallback.
        response = page.goto(BASE + "/manpower?tab=accounts")
        assert response.status == 200
        assert "QA Browser Engineer" not in page.locator('[data-mm-accounts="workers"]').inner_text()
        assert "QA Browser Engineer" in page.locator('[data-mm-accounts="other"]').inner_text()
        account = page.locator('form[action="/manpower/workers/save"]:has(input[name="password"])').first
        assert account.count() > 0
        account.locator("xpath=..").evaluate("e=>e.open=true")
        assert account.locator('select[name="requestedRole"]').input_value() == "member"
        account.locator('select[name="requestedRole"]').select_option("engineer")
        assert account.locator('select[name="requestedRole"]').input_value() == "engineer"
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth+1")

        response = page.goto(BASE + "/manpower?tab=teams")
        assert response.status == 200
        team_picker = page.locator('form[action="/manpower/teams/save"] [data-mm-member-picker]').first
        assert team_picker.count() > 0
        assert not team_picker.is_visible(), "Team editor should start collapsed"
        team_action = page.locator('[data-mm-reveal-details="mm-create-team"]')
        team_action.click()
        assert team_action.get_attribute("aria-expanded") == "true"
        assert team_picker.locator("[data-mm-picker-search]").is_visible()
        assert team_picker.locator('input[name="permanentMembers"]').count()>0
        assert not team_picker.locator('.mm-team-worker-row').filter(has_text="QA Browser Engineer").count()
        assert team_picker.locator('label.mm-picker-option').filter(has_text="QA Browser Engineer").count()==1
        first=team_picker.locator('.mm-team-worker-row').first
        worker=first.locator('input[name="members"]')
        flag=first.locator('input[name="permanentMembers"]')
        assert flag.is_disabled(), "Permanent must be disabled until team member selected"
        # Regression: .mm-form label display:grid formerly stacked the
        # checkbox above the text in a washed-out, floating vertical pill.
        metrics=first.evaluate("""row => {
          const label=row.querySelector('.mm-team-permanent-label');
          const member=row.querySelector('.mm-team-worker-main');
          const chip=label.getBoundingClientRect();
          const person=member.getBoundingClientRect();
          const checkbox=label.querySelector('input').getBoundingClientRect();
          return {
            rowDisplay:getComputedStyle(row).display,
            chipDisplay:getComputedStyle(label).display,
            chipHeight:chip.height,
            chipWidth:chip.width,
            sameLine:Math.abs(chip.top+chip.height/2-(person.top+person.height/2))<12,
            checkboxInside:checkbox.top>=chip.top &&
              checkbox.bottom<=chip.bottom &&
              checkbox.right<=chip.right,
            readable:getComputedStyle(label).opacity==='1'
          };
        }""")
        assert metrics["rowDisplay"]=="grid" and metrics["chipDisplay"] in ("flex","inline-flex"), metrics
        assert metrics["chipHeight"]<=43 and metrics["chipWidth"]>=95, metrics
        assert metrics["sameLine"] and metrics["checkboxInside"] and metrics["readable"], metrics
        worker.check()
        assert flag.is_enabled()
        flag.check()
        assert flag.is_checked()
        assert page.locator('[data-mm-permanent-engineer],select[name="permanentEngineerId"]').count()==0
        free=team_picker.locator('input[name="teamEngineerId"][value=""]')
        engineer=team_picker.locator('[data-mm-team-engineers] input[type="radio"]').first
        assert free.is_checked()
        engineer.check()
        assert not free.is_checked() and flag.is_checked()
        free.check()
        assert not engineer.is_checked() and flag.is_checked()
        other_crew=page.locator('[data-mm-crew="'+fixture["teamsByRole"]["engineer"]+'"]')
        assert "QA Browser Engineer" in other_crew.locator("[data-mm-responsible-engineers]").inner_text()
        crew=page.locator('[data-mm-crew="'+target_team+'"]')
        assert 'QA Supervisor' in crew.locator('.mm-crew-roles').inner_text()
        assert 'QA Browser Engineer' not in crew.locator('[data-mm-responsible-engineers]').inner_text()
        other_crew.locator('.mm-crew-editor > summary').click()
        assert other_crew.locator('[data-mm-team-engineers] input:checked').count()==1
        other_crew.screenshot(path=str(OUT/f"manpower-optional-engineer-{width}.png"))
        assert page.evaluate('document.documentElement.scrollWidth <= innerWidth + 1')
        other_crew.locator('.mm-crew-editor > summary').click()
        print("PASS team engineer summary and optional single selection",width,flush=True)
        worker.uncheck()
        assert flag.is_disabled() and not flag.is_checked()
        team_action.click()
        assert not team_picker.is_visible()

        response = page.goto(BASE + "/manpower?tab=notices")
        assert response.status == 200
        notice_form = page.locator('form[action="/manpower/notices/save"]')
        assert notice_form.count() == 1
        assert not notice_form.is_visible(), "Notice editor should start collapsed"
        notice_action = page.locator('[data-mm-reveal-details="mm-create-notice"]')
        notice_action.click()
        assert notice_form.is_visible()
        assert notice_action.get_attribute("aria-expanded") == "true"
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth+1")

        print("PASS admin end-user journeys",width,flush=True)


def verify_role_journeys(browser,admin_page):
    fixture_path=Path("/tmp/cy-manpower-browser-personas.json")
    fixture=json.loads(fixture_path.read_text(encoding="utf-8"))
    group=fixture["groupId"]
    for item in fixture["accounts"]:
        role=item["role"]
        ctx=browser.new_context(extra_http_headers={"X-Forwarded-Proto":"https"})
        try:
            page=ctx.new_page()
            page.set_viewport_size({"width":390,"height":820})
            login=page.goto(BASE+"/manpower/login")
            assert login.status==200
            page.locator('input[name="username"]').fill(item["username"])
            page.locator('input[name="password"]').fill(fixture["password"])
            page.locator('button[type="submit"]').click()
            page.wait_for_url("**/manpower")
            assert role.lower() in page.locator(".mm-user small").inner_text().lower(),(
                role,"Incorrect visible role label")
            assert page.locator('nav.mm-menu a[href*="tab=users"]').count()==0
            assert page.locator('nav.mm-menu a[href*="tab=accounts"]').count()==0
            assert page.locator('nav.mm-menu a[href*="tab=records"]').count()==0
            assert page.evaluate(
                "document.documentElement.scrollWidth <= innerWidth+1"),(role,"home overflow")

            groups=page.goto(BASE+"/manpower?tab=groups&groupId="+group)
            assert groups.status==200
            assert page.locator(".mm-team-directory-card").count()>0, "No authorized Team rooms"
            team_id=fixture["teamsByRole"][role]
            if role=="supervisor":
                other=fixture["teamsByRole"]["engineer"]
                assert page.locator(f'a.mm-team-directory-card[href*="{other}"]').count()==0
                page.goto(BASE+"/manpower?tab=groups&groupId="+group+"&teamId="+other)
                assert page.locator("#mm-chat").count()==0
                assert page.locator("[data-mm-open-attendance]").count()==0
            group_room=page.goto(BASE+"/manpower?tab=groups&groupId="+group+"&teamId="+team_id)
            assert group_room.status==200
            assert page.locator('.mm-chat-compose textarea[name="text"], .mm-chat-compose input[name="text"]').is_visible()
            assert "QA Browser" in page.content() or "API test deployment" in page.content()
            can_publish=page.locator("#mm-attendance-dialog").count()>0
            can_complain=page.locator('form[action="/manpower/groups/complaint"]').count()>0
            if role=="supervisor":
                assert can_publish and not can_complain, "Supervisor actions missing or misassigned"
                page.locator("#mm-tab-attendance").click()
                page.locator("#mm-attendance [data-mm-open-attendance]").click()
                editor=page.locator("#mm-attendance-dialog")
                editor.locator("[name=workDate]").fill(fixture["lateDate"])
                gate=editor.locator("#mm-late-panel")
                editor.locator('#mm-late-panel[data-status="locked"]').wait_for(state="visible")
                code=editor.locator('#mm-confirmed-code')
                code.fill("60428")
                assert editor.locator('#mm-attendance-next-0').is_disabled()
                page.screenshot(path=str(OUT/"manpower-late-locked.png"))
                gate.locator("button").click()
                editor.locator('#mm-late-panel[data-status="pending"]').wait_for(state="visible")
                admin_page.goto(BASE+"/manpower")
                queue=admin_page.locator('#mm-late-requests')
                assert "QA Supervisor" in queue.inner_text() and "API integration crew" in queue.inner_text()
                assert queue.locator('.mm-late-row').count()==1
                admin_page.screenshot(path=str(OUT/"manpower-late-overview.png"))
                queue.locator('button[value="approve"]').click()
                admin_page.locator('.mm-alert.success').wait_for(state='visible')
                assert admin_page.locator('.mm-late-row').count()==0
                if gate.get_attribute("data-status")=="pending":
                    gate.locator("button").click()
                editor.locator('#mm-late-panel[data-status="approved"]').wait_for(state="visible")
                assert code.input_value()=="60428" and editor.locator('#mm-attendance-next-0').is_enabled()
                editor.locator('[data-mm-close-attendance]').first.click()
                print("PASS mobile browser late request, admin Overview approval and preserved draft",flush=True)
            elif role=="engineer":
                assert can_complain and not can_publish, "Engineer actions missing or misassigned"
                assert page.locator('nav.mm-menu a[href*="tab=approvals"]').count()==1
            else:
                assert not can_publish and not can_complain, "Member gained privileged actions"
                assert page.locator('nav.mm-menu a[href*="tab=approvals"]').count()==0

            notice=page.goto(BASE+"/manpower?tab=notices")
            assert notice.status==200
            may_publish_notice=page.locator('form[action="/manpower/notices/save"]').count()>0
            assert may_publish_notice==(role in ("supervisor","engineer")),(role,"work notice permission")
            availability_link=page.locator('nav.mm-menu a[href*="tab=availability"]')
            assert (availability_link.count()>0)==(role in ("supervisor","engineer")),(
                role,"availability access")
            appeal_link=page.locator('nav.mm-menu a[href*="tab=appeals"]')
            assert (appeal_link.count()>0)==(role in ("member","engineer")),(
                role,"appeal navigation")
            if role=="engineer":
                assert page.locator('select[name="teamId"]').count()==1
                assert page.locator('input[name="permanentMembers"]').count()==0
                assert page.locator('form[action="/manpower/permanent-work/requests"]').count()==0
                assert page.locator('button[formaction="/manpower/permanent-work/requests"]').count()==1
                assert page.goto(BASE+"/manpower?tab=availability").status==200
                assert page.goto(BASE+"/manpower?tab=appeals").status==200
            if role=="member":
                assert page.goto(BASE+"/manpower?tab=availability").status==403
                assert page.goto(BASE+"/manpower?tab=home").status==200
                trigger=page.locator('[data-mm-open-appeal]').first
                assert trigger.is_visible()
                trigger.click()
                dialog=page.locator('#mm-appeal-dialog')
                assert dialog.is_visible()
                assert dialog.locator('select[name="category"] option').count()>=6
                dialog.locator('[data-mm-close-appeal]').first.click()
                assert not dialog.is_visible()
            print("PASS signed-in role browser",role,flush=True)
        finally:ctx.close()


with sync_playwright() as pw:
    browser = pw.chromium.launch(channel="chrome")
    try:
        auth = browser.new_context(extra_http_headers={"X-Forwarded-Proto":"https"})
        verify_auth(auth.new_page())
        auth.close()

        worker = browser.new_context(extra_http_headers={"X-Forwarded-Proto": "https"})
        page = worker.new_page()
        username = "ux_" + uuid4().hex[:12]
        for attempt in range(2):
            response = page.goto(BASE + "/manpower/register")
            assert response is not None and response.status == 200
            page.locator('input[name="name"]').fill("Responsive QA Worker")
            page.locator('input[name="username"]').fill(username)
            page.locator('input[name="password"]').fill("ResponsiveTest!2026")
            with page.expect_response(lambda r: r.request.method=="POST" and r.url.endswith("/manpower/register")) as registration:
                page.locator('button[type="submit"]').click()
            status=registration.value.status
            if status==429 and attempt==0:
                # The API and browser suites share one IP and a one-minute write window.
                print("Waiting for the CI registration rate limit window",flush=True)
                page.wait_for_timeout(65000)
                continue
            assert status==302,("worker registration",status)
            page.wait_for_url("**/manpower")
            break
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
        verify_admin_journeys(page)
        verify_role_journeys(browser,page)
        admin.close()
    finally:
        browser.close()

