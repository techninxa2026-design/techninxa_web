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


def verify_gallery_rows(page, width):
    """Verify each row at normal viewing size, including lazy-loaded artwork."""
    images = page.locator(".billal-project-image img")
    rows = images.evaluate_all("""els => {
        const result = [];
        els.forEach((el, i) => {
            const top = Math.round(el.getBoundingClientRect().top);
            if (!result.length || result.at(-1).top !== top) result.push({top, indexes: []});
            result.at(-1).indexes.push(i);
        });
        return result;
    }""")
    check(rows, "empty design gallery", width)
    for i, row in enumerate(rows, 1):
        images.nth(row["indexes"][0]).evaluate(
            "el => el.scrollIntoView({block:'center', behavior:'instant'})")
        visible = images.evaluate_all("""async (els, indexes) => {
            const current = indexes.map(i => els[i]);
            await Promise.all(current.map(el => el.decode()));
            await new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)));
            return current.every(el => {
                const r = el.getBoundingClientRect();
                const hit = document.elementFromPoint(r.left+r.width/2, r.top+r.height/2);
                return r.width >= 160 && r.height >= 160 &&
                    hit?.closest('.billal-project-image') === el.parentElement;
            });
        }""", row["indexes"])
        check(visible, width, i, "gallery row hidden")
        page.screenshot(path=str(OUT / f"gallery-{width}-row-{i:02d}.png"), animations="disabled")
    print("Checked design gallery", width, len(rows), "rows", images.count(), "images", flush=True)


def verify_page(page, name):
    check(page.locator("main").count() == 1, name, "main landmark")
    check(page.locator("main h1").first.is_visible(), name, "missing heading")
    check(page.locator('a[href="/it-iot-services#team"]').count(), name, "back to team")
    check(page.evaluate("""() => [...document.querySelectorAll('a[href^="#"]')]
        .every(a => a.hash && document.getElementById(a.hash.slice(1)))"""), name, "missing anchor")
    page.evaluate("""() => { document.querySelectorAll("main img").forEach(img => img.loading = "eager"); }""")
    page.evaluate("""async () => Promise.all([...document.querySelectorAll('main img')]
        .map(img => img.decode().catch(() => {})))""")
    for width in WIDTHS:
        page.set_viewport_size({"width": width, "height": 810})
        # Wait for layout and font metrics to settle after each viewport resize.
        page.evaluate("""async () => {
            window.scrollTo({top:0,behavior:'instant'});
            await document.fonts.ready;
            await new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)));
        }""")
        issues = page.evaluate("""() => {
          const items = [...document.querySelectorAll('main h1,main h2,main h3,main p,main button,main a,header a,footer a')];
          const problems = [];
          if (document.documentElement.scrollWidth > innerWidth+1) problems.push('page overflow');
          for (const el of items) {
            if (!el.offsetWidth || el.closest('[hidden],.cy-card-slides,.tech-strip')) continue;
            const r = el.getBoundingClientRect();
            if (r.left < -2 || r.right > innerWidth+2 || el.clientWidth && el.scrollWidth > el.clientWidth+3)
              problems.push([el.className || el.tagName, el.textContent.trim().slice(0,25), r.left, r.right, el.clientWidth, el.scrollWidth]);
          }
          const sidebar = document.querySelector('.mh-sidebar');
          if (sidebar && sidebar.getBoundingClientRect().top < document.querySelector('.site-header').getBoundingClientRect().bottom-1)
            problems.push('sidebar under site header');
          return problems.slice(0,6);
        }""")
        check(not issues, name, width, issues)
        if width in (390, 1440):
            page.screenshot(path=str(OUT / f"portfolio-{name}-{width}.png"), full_page=True, animations="disabled")
            if name == "billal":
                verify_gallery_rows(page, width)
        if page.locator(".mh-sidebar").count():
            page.evaluate("window.scrollTo(0,document.body.scrollHeight)")
            check(page.evaluate("""() => document.querySelector('.mh-sidebar').getBoundingClientRect().bottom
                <= document.querySelector('body > footer').getBoundingClientRect().top+1"""), name, width, "footer overlap")
    broken = page.evaluate("""() => [...document.querySelectorAll('main img')]
        .filter(i=>i.complete&&!i.naturalWidth).map(i=>i.getAttribute('src'))""")
    check(not broken, name, "missing portfolio images", broken[:3])
    print("Checked", name, WIDTHS, flush=True)


with sync_playwright() as pw:
    browser = pw.chromium.launch(channel="chrome")
    page = browser.new_page(reduced_motion="reduce", extra_http_headers={"X-Forwarded-Proto":"https"})
    page.route("**/*", lambda route: route.continue_() if route.request.url.startswith(BASE + "/") else route.abort())
    page.on("pageerror", lambda exc: check(False, page.url, str(exc)[:100]))
    for slug in ("", "services", "about", "contact", "products", "it-iot-services"):
        response = page.goto(BASE + "/" + slug)
        check(response.ok, slug, response.status)
        for width in (320,390,768,1024,1440):
            page.set_viewport_size({"width":width,"height":810})
            check(page.evaluate("document.documentElement.scrollWidth <= innerWidth + 1"), slug, width, "page overflow")
            if width <= 1024:
                check(page.locator(".site-header .menu-toggle").evaluate("""btn => {
                    const a = btn.getBoundingClientRect(), b = btn.firstElementChild.getBoundingClientRect();
                    return a.height >= 44 && Math.abs(a.left+a.width/2-b.left-b.width/2)<2;
                }"""), slug, width, "menu touch target")
            if slug == "" and width <= 390:
                check(page.locator(".cy-home-hero-actions").evaluate("""row => {
                    const [a, b] = [...row.children].map(e => e.getBoundingClientRect());
                    return b.top-a.bottom >= 10 && a.width > 240;
                }"""), width, "mobile actions")
            if width in (390,1440) and slug in ("about","contact","services"):
                page.screenshot(path=str(OUT / f"public-{slug}-{width}.png"), full_page=True, animations="disabled")
        if slug == "services":
            check(page.locator(".cy-pro-services-mast-image img").evaluate(
                "img => img.complete && img.naturalWidth > 0"), "services photo fallback")
        print("Checked public page", slug or "home", flush=True)
    page.goto(BASE + "/it-iot-services#about")
    page.locator("#about .about-copy.is-visible").wait_for()
    page.screenshot(path=str(OUT / "it-about-1440.png"), animations="disabled")
    page.locator(".process-grid").screenshot(path=str(OUT / "it-process-1440.png"), animations="disabled")
    directory = page.locator("#team")
    cards = directory.locator("[data-team-card]:visible")
    directory.locator("img").evaluate_all("images => images.forEach(i => i.loading='eager')")
    page.wait_for_function("[...document.querySelectorAll('#team img')].every(i => i.complete)")
    check(directory.locator("img").evaluate_all("images => images.every(i => i.naturalWidth > 0)"), "team portraits")
    links = cards.locator("a.home-team-link").evaluate_all("links => links.map(a=>a.getAttribute('href'))")
    check(len(set(links)) == len(links), "duplicate profile link")
    for width in WIDTHS:
        page.set_viewport_size({"width":width,"height":810})
        check(cards.count() >= 5, width, "missing fixtures")
        check(directory.evaluate("""s => [...s.querySelectorAll('[data-team-card]')].every(card => {
            const r = card.getBoundingClientRect(), a = card.querySelector('a').getBoundingClientRect();
            return r.left >= 0 && r.right <= innerWidth+1 && a.height >= r.height-4 &&
                a.width >= r.width-4 && card.scrollWidth <= card.clientWidth+1;
        })"""), width, "card target or overflow")
        check(cards.evaluate_all("""cards => cards.every(card => {
            const pic = card.querySelector('.home-team-portrait').getBoundingClientRect();
            const text = card.querySelector('.home-team-body').getBoundingClientRect();
            return innerWidth <= 390 ? text.left >= pic.right + 10 :
                (innerWidth < 768 || text.top >= pic.bottom - 1);
        })"""), width, "portrait placement")
        if width in (390, 768, 1440):
            directory.screenshot(path=str(OUT / f"team-{width}.png"), animations="disabled")
    directory.locator(".home-filter-chip").filter(has_text="Sales").click()
    check(cards.count() == 1, "department filter")
    directory.locator(".home-filter-chip").filter(has_text="Everyone").click()
    search = directory.locator("[data-team-search]")
    search.fill("QA Sales Specialist")
    cards.filter(has_text="QA Sales Specialist").first.wait_for()
    check(cards.count() == 1, "name filter")
    fallback = cards.first.locator("a").get_attribute("href")
    search.fill("no matching team fixture")
    directory.locator("[data-team-reset]").click()
    check(cards.count() >= 5, "reset")
    directory.get_by_role("button", name="Slide view").click()
    check(directory.locator(".cy-card-slides").count() == 1, "slide view")
    directory.get_by_role("button", name="Next cards").click()
    page.wait_for_function("document.querySelector('#team .cy-card-slides').scrollLeft > 0")
    directory.get_by_role("button", name="Grid view").click()
    for link in links:
        response = page.goto(BASE + link)
        check(response.ok and page.locator('a[href="/it-iot-services#team"]').count(),
              link, "team card destination", response.status)
    paths = [("profile",fallback)] + [(n, "/"+n) for n in
        ("mehadi","amrin","labib","ashik","anik","billal","murad","nazmul")]
    for name, path in paths:
        response = page.goto(BASE+path)
        if not response.ok:
            check(False, name, response.status)
            continue
        verify_page(page, name)
    # Exercise the animated state separately from the static and reduced-motion layouts.
    page.emulate_media(reduced_motion="no-preference")
    for name in ("anik", "labib"):
        page.goto(BASE + "/" + name)
        for width in (320, 390, 1024, 1440):
            page.set_viewport_size({"width":width,"height":810})
            check(page.locator(".pp-role-options").evaluate("""node => {
                const el = node.querySelector('#pp-rotating-role');
                const heights = [...node.querySelectorAll('[aria-hidden]')].map(phrase => {
                    el.textContent = phrase.textContent;
                    return node.parentElement.offsetHeight;
                });
                return heights.length > 1 && new Set(heights).size === 1 &&
                    node.parentElement.scrollWidth <= node.parentElement.clientWidth + 1;
            }"""), name, width, "role text shifts layout")
    browser.close()

assert not errors, errors[:12]
print("PASS team search, card targets, gallery, anchors, sidebar and all portfolio templates")
