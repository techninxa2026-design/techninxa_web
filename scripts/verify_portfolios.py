"""Exercise the real public MVC templates against the isolated CI database."""
from pathlib import Path
from playwright.sync_api import sync_playwright

BASE = "http://localhost:8105"
OUT = Path("/tmp/cy-previews")
OUT.mkdir(parents=True, exist_ok=True)
WIDTHS = (320, 390, 680, 768, 960, 1024, 1280, 1440)
errors = []


def check(condition, *details):
    if not condition:
        errors.append(details)
        print("Layout issue", *details, flush=True)


def verify_page(page, name):
    check(page.locator("main").count() == 1, name, "main landmark")
    check(page.locator("main h1").first.is_visible(), name, "missing heading")
    check(page.locator('a[href="/it-iot-services#team"]').count(), name, "back to team")
    check(page.evaluate("""() => [...document.querySelectorAll('a[href^="#"]')]
        .every(a => a.hash && document.getElementById(a.hash.slice(1)))"""), name, "missing anchor")
    page.evaluate("""() => { document.querySelectorAll("main img").forEach(img => img.loading = "eager"); }""")
    for width in WIDTHS:
        page.set_viewport_size({"width": width, "height": 810})
        page.evaluate("() => window.scrollTo(0,0)")
        issues = page.evaluate("""() => {
          const items = [...document.querySelectorAll('main h1,main h2,main h3,main p,main button,main a,header a,footer a')];
          const problems = [];
          if (document.documentElement.scrollWidth > innerWidth+1) problems.push('page overflow');
          for (const el of items) {
            if (!el.offsetWidth || el.closest('[hidden],.cy-card-slides,.tech-strip')) continue;
            const r = el.getBoundingClientRect();
            if (r.left < -2 || r.right > innerWidth+2 || el.clientWidth && el.scrollWidth > el.clientWidth+3)
              problems.push((el.className || el.tagName)+' '+el.textContent.trim().slice(0,25));
          }
          const sidebar = document.querySelector('.mh-sidebar');
          if (sidebar && sidebar.getBoundingClientRect().top < document.querySelector('.site-header').getBoundingClientRect().bottom-1)
            problems.push('sidebar under site header');
          return problems.slice(0,6);
        }""")
        check(not issues, name, width, issues)
        if width in (390, 1440):
            page.screenshot(path=str(OUT / f"portfolio-{name}-{width}.png"), full_page=True, animations="disabled")
        if page.locator(".mh-sidebar").count():
            page.evaluate("window.scrollTo(0,document.body.scrollHeight)")
            check(page.evaluate("""() => document.querySelector('.mh-sidebar').getBoundingClientRect().bottom
                <= document.querySelector('body > footer').getBoundingClientRect().top+1"""), name, width, "footer overlap")
    broken = page.evaluate("""() => [...document.querySelectorAll('main img')]
        .filter(i=>i.complete&&!i.naturalWidth).map(i=>i.getAttribute('src'))""")
    if broken:
        print("Image check", name, broken, flush=True)
    print("Checked", name, WIDTHS, flush=True)


with sync_playwright() as pw:
    browser = pw.chromium.launch(channel="chrome")
    page = browser.new_page(reduced_motion="reduce", extra_http_headers={"X-Forwarded-Proto":"https"})
    page.route("**/*", lambda route: route.continue_() if route.request.url.startswith(BASE + "/") else route.abort())
    page.on("pageerror", lambda exc: check(False, page.url, str(exc)[:100]))
    page.goto(BASE + "/it-iot-services#team")
    directory = page.locator("#team")
    cards = directory.locator("[data-team-card]:visible")
    for width in WIDTHS:
        page.set_viewport_size({"width":width,"height":810})
        check(cards.count() >= 5, width, "missing fixtures")
        check(directory.evaluate("""s => [...s.querySelectorAll('[data-team-card]')].every(card => {
            const r = card.getBoundingClientRect(), a = card.querySelector('a').getBoundingClientRect();
            return r.left >= 0 && r.right <= innerWidth+1 && a.height >= r.height-4 &&
                a.width >= r.width-4 && card.scrollWidth <= card.clientWidth+1;
        })"""), width, "card target or overflow")
        if width in (390, 1440):
            directory.screenshot(path=str(OUT / f"team-{width}.png"), animations="disabled")
    search = directory.locator("[data-team-search]")
    search.fill("QA Sales Specialist")
    page.wait_for_selector("#team [data-team-card]:visible:only-child, #team [data-team-card][data-name='QA Sales Specialist']:visible")
    check(cards.count() == 1, "name filter")
    fallback = cards.first.locator("a").get_attribute("href")
    search.fill("no matching team fixture")
    directory.locator("[data-team-reset]").click()
    check(cards.count() >= 5, "reset")
    directory.get_by_role("button", name="Slide view").click()
    check(directory.locator(".cy-card-slides").count() == 1, "slide view")
    directory.get_by_role("button", name="Grid view").click()
    paths = [("profile",fallback)] + [(n, "/"+n) for n in
        ("mehadi","amrin","labib","ashik","anik","billal","murad","nazmul")]
    for name, path in paths:
        response = page.goto(BASE+path)
        if not response.ok:
            check(False, name, response.status)
            continue
        verify_page(page, name)
    browser.close()

assert not errors, errors[:12]
print("PASS team search, card targets, gallery, anchors, sidebar and all portfolio templates")
