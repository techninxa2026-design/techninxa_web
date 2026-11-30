(() => {
    "use strict";

    const root = document.documentElement;
    const reduce = matchMedia("(prefers-reduced-motion: reduce)");
    root.dataset.motion ||= "standard";

    const selector = "[data-card-gallery] > :not([data-card-empty]), [data-card-panel='collection'] > *, [data-card-panel='lift']";
    const active = new Map();
    let lastY = window.scrollY;
    let upwards = false;

    function finish(card) {
        active.get(card)?.pause();
        active.delete(card);
        card.classList.remove("cy-sequencing");
        card.style.removeProperty("--cy-reveal-opacity");
        card.style.removeProperty("--cy-reveal-clip");
        card.style.removeProperty("--cy-row-offset");
    }

    function reveal(card, index) {
        if (reduce.matches || card.matches(":focus-within") || !window.anime) return;
        const state = { progress: 0 };
        const fromTop = upwards;
        const intensity = root.dataset.motion;
        const stagger = intensity === "subtle" ? 55 : intensity === "rich" ? 115 : 90;
        const serviceRow = card.matches("#services .cy-home-service-card");
        const travel = intensity === "subtle" ? 16 : 36;
        function paint() {
            const inset = (1 - state.progress) * 100;
            card.style.setProperty("--cy-reveal-opacity", state.progress);
            if (serviceRow) {
                const offset = (fromTop ? -travel : travel) * (1 - state.progress);
                card.style.setProperty("--cy-row-offset", offset + "px");
                return;
            }
            card.style.setProperty("--cy-reveal-clip", fromTop
                ? `inset(${inset}% 0 0 0)` : `inset(0 0 ${inset}% 0)`);
        }
        const animation = window.anime({
            targets: state, progress: 1, autoplay: false,
            duration: intensity === "subtle" ? 380 : 620,
            delay: Math.min(index, 6) * stagger,
            easing: "easeOutCubic", update: paint,
            complete: () => finish(card)
        });
        active.set(card, animation);
        paint();
        card.classList.add("cy-sequencing");
        animation.play();
    }

    const observer = "IntersectionObserver" in window ? new IntersectionObserver(entries => {
        const y = window.scrollY;
        if (y !== lastY) upwards = y < lastY;
        lastY = y;
        const entering = entries.filter(entry => entry.isIntersecting);
        for (const entry of entries) if (!entry.isIntersecting) finish(entry.target);
        entering.sort((a, b) => {
            const vertical = a.boundingClientRect.top - b.boundingClientRect.top;
            const order = Math.abs(vertical) > 2 ? vertical : a.boundingClientRect.left - b.boundingClientRect.left;
            return upwards ? -order : order;
        });
        const counts = new Map();
        for (const { target } of entering) {
            const group = target.closest("[data-card-gallery], [data-card-panel='collection']") || target.parentElement?.parentElement;
            const count = counts.get(group) || 0;
            reveal(target, count);
            counts.set(group, count + 1);
        }
    }) : null;

    function register(card) {
        if (card.classList.contains("cy-card") && observed.has(card)) return;
        observed.add(card);
        card.classList.add("cy-card");
        observer?.observe(card);
    }
    const observed = new WeakSet();
    document.querySelectorAll(selector).forEach(register);
    const changes = new MutationObserver(records => {
        for (const record of records) {
            for (const node of record.addedNodes) {
                if (!(node instanceof Element)) continue;
                if (node.matches(selector)) register(node);
                node.querySelectorAll(selector).forEach(register);
            }
            for (const node of record.removedNodes) {
                if (!(node instanceof Element) || node.isConnected) continue;
                for (const card of [node, ...node.querySelectorAll(".cy-card")]) {
                    if (!observed.delete(card)) continue;
                    observer?.unobserve(card);
                    finish(card);
                }
            }
        }
    });
    changes.observe(document.body, { childList: true, subtree: true });
    document.addEventListener("focusin", event => {
        for (const card of active.keys()) if (card.contains(event.target)) finish(card);
    });
    reduce.addEventListener("change", () => active.forEach((_, card) => finish(card)));

    let frame;
    let lit = new Set();
    function reset(card) {
        for (const prop of ["--mx", "--my", "--cy-axis", "--cy-turn"]) card.style.removeProperty(prop);
        card.removeAttribute("data-cy-lit");
    }
    function clear() {
        cancelAnimationFrame(frame);
        lit.forEach(reset);
        lit.clear();
    }
    document.addEventListener("pointermove", event => {
        if (event.pointerType !== "mouse" || reduce.matches) return;
        cancelAnimationFrame(frame);
        frame = requestAnimationFrame(() => {
            const card = event.target.closest?.(".cy-card");
            const grid = event.target.closest?.("[data-card-gallery]");
            const near = new Set(card ? [card] : []);
            if (grid) {
                for (const [dx, dy] of [[-96,0],[96,0],[0,-96],[0,96]]) {
                    const item = document.elementFromPoint(event.clientX + dx, event.clientY + dy)?.closest(".cy-card");
                    if (item?.parentElement === grid) near.add(item);
                }
            }
            for (const item of lit) if (!near.has(item)) reset(item);
            for (const item of near) {
                const box = item.getBoundingClientRect();
                const x = event.clientX - box.left;
                const y = event.clientY - box.top;
                item.setAttribute("data-cy-lit", "");
                item.style.setProperty("--mx", x + "px");
                item.style.setProperty("--my", y + "px");
                const dx = 2*x/box.width - 1, dy = 2*y/box.height - 1;
                item.style.setProperty("--cy-axis", (-dy) + " " + dx + " .01");
                item.style.setProperty("--cy-turn", String(item === card ? Math.min(1, Math.hypot(dx, dy)) : 0));
            }
            lit = near;
        });
    }, {passive:true});
    root.addEventListener("pointerleave", clear);
    reduce.addEventListener("change", clear);

    const stack = document.querySelector(".tech-cloud");
    if (stack && "IntersectionObserver" in window && !reduce.matches) {
        const row = document.createElement("div");
        row.className = "cy-tech-row";
        row.append(...stack.children);
        const copy = row.cloneNode(true);
        copy.setAttribute("aria-hidden", "true");
        stack.append(row, copy);
        stack.classList.add("cy-tech-marquee");
        const pause = document.createElement("button");
        pause.type = "button";
        pause.className = "cy-stack-pause";
        pause.textContent = "Pause stack animation";
        pause.setAttribute("aria-pressed", "false");
        pause.addEventListener("click", () => {
            const paused = stack.classList.toggle("cy-paused");
            pause.setAttribute("aria-pressed", String(paused));
        });
        stack.after(pause);
        new IntersectionObserver(([entry]) => {
            stack.classList.toggle("cy-in-view", entry.isIntersecting);
        }).observe(stack);
    }

    const counters = document.querySelectorAll("[data-count]");
    if ("IntersectionObserver" in window && !reduce.matches) {
        const counterObserver = new IntersectionObserver(entries => {
            for (const entry of entries) {
                if (!entry.isIntersecting) continue;
                counterObserver.unobserve(entry.target);
                const el = entry.target;
                const end = Number(el.dataset.count);
                if (!Number.isFinite(end)) continue;
                const start = performance.now();
                function tick(now) {
                    const t = reduce.matches ? 1 : Math.min(1, (now-start)/700);
                    el.textContent = Math.round(end*(1-(1-t)**3)) + (el.dataset.suffix || "");
                    if (t < 1) requestAnimationFrame(tick);
                }
                requestAnimationFrame(tick);
            }
        });
        counters.forEach(el => counterObserver.observe(el));
    }

    for (const img of document.querySelectorAll(".cy-prod-photo-frame img, .home-team-portrait img, .library-image img")) {
        const frame = img.parentElement;
        function refresh() {
            frame.classList.toggle("cy-media-pending", !img.complete);
            frame.classList.toggle("cy-media-missing", img.complete && !img.naturalWidth);
        }
        img.addEventListener("load", refresh);
        img.addEventListener("error", refresh);
        refresh();
    }

    document.addEventListener("submit", event => {
        const form = event.target;
        if (!form.closest("[data-card-panel=focus]") || event.defaultPrevented) return;
        form.setAttribute("aria-busy", "true");
        setTimeout(() => form.removeAttribute("aria-busy"), 6000);
    });
    window.addEventListener("pageshow", () =>
        document.querySelectorAll("form[aria-busy]").forEach(form => form.removeAttribute("aria-busy")));
    const back = document.getElementById("backToTop");
    if (back) {
        const update = () => back.classList.toggle("show", window.scrollY > 300);
        window.addEventListener("scroll", update, {passive:true});
        back.addEventListener("click", () => window.scrollTo({top:0, behavior:reduce.matches ? "instant" : "smooth"}));
        update();
    }
    const header = document.getElementById("siteHeader");
    if (header && "IntersectionObserver" in window) {
        const marker = document.createElement("span");
        marker.className = "cy-header-marker";
        marker.setAttribute("aria-hidden", "true");
        header.before(marker);
        new IntersectionObserver(([entry]) => {
            header.classList.toggle("cy-header-compact", entry.boundingClientRect.top < 0 && !entry.isIntersecting);
        }).observe(marker);
    }
    root.classList.add("js");
})();

(() => {
    "use strict";

    const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
    const tolerance = 3;

    function createButton(text, label, trackId, isArrow = false) {
        const button = document.createElement("button");
        button.type = "button";
        button.className = isArrow ? "cy-card-button cy-card-arrow" : "cy-card-button";
        button.textContent = text;
        if (label) button.setAttribute("aria-label", label);
        button.setAttribute("aria-controls", trackId);
        return button;
    }

    function enhanceGallery(track, index) {
        const label = track.dataset.cardGallery;
        track.id ||= `cy-card-gallery-${index + 1}`;
        track.setAttribute("role", "region");
        track.setAttribute("aria-label", label);

        const toolbar = document.createElement("div");
        toolbar.className = "cy-card-toolbar";
        toolbar.setAttribute("role", "group");
        toolbar.setAttribute("aria-label", `${label} display controls`);

        const range = document.createElement("span");
        range.className = "cy-card-range";
        range.setAttribute("role", "status");

        const actions = document.createElement("div");
        actions.className = "cy-card-actions";
        const arrows = document.createElement("div");
        arrows.className = "cy-card-arrows";
        const previous = createButton("←", "Previous cards", track.id, true);
        const next = createButton("→", "Next cards", track.id, true);
        const toggle = createButton("Grid view", null, track.id);
        arrows.append(previous, next);
        actions.append(toggle, arrows);
        toolbar.append(range, actions);
        track.before(toolbar);

        let cards = [];
        let wantsSlides = false;
        let pendingPosition;
        let settleTimer;
        let refreshFrame;

        const isSliding = () => track.classList.contains("cy-card-slides");
        const limit = () => Math.max(0, track.scrollWidth - track.clientWidth);
        const cardStart = card => card.offsetLeft - cards[0].offsetLeft;

        function announcePosition() {
            const left = track.scrollLeft;
            const end = limit();
            previous.setAttribute("aria-disabled", String(left <= tolerance));
            next.setAttribute("aria-disabled", String(left >= end - tolerance));

            let text = `${cards.length} cards`;
            if (isSliding()) {
                const inView = cards.map((card, i) => {
                    const start = cardStart(card);
                    return start >= left - tolerance && start + card.offsetWidth <= left + track.clientWidth + tolerance
                        ? i + 1
                        : null;
                }).filter(position => position !== null);
                const first = inView[0] ?? 1;
                const last = inView.at(-1) ?? first;
                text = first === last ? `${first} of ${cards.length}` : `${first}–${last} of ${cards.length}`;
            }
            if (range.textContent !== text) range.textContent = text;
        }

        function scrollTo(left, animate = true) {
            const position = Math.max(0, Math.min(left, limit()));
            pendingPosition = animate && !reducedMotion.matches ? position : undefined;
            track.scrollTo({ left: position, behavior: pendingPosition === undefined ? "instant" : "smooth" });
        }

        function step(forward) {
            const here = pendingPosition ?? track.scrollLeft;
            const end = limit();
            const positions = cards.map(card => Math.min(cardStart(card), end));
            const destination = forward
                ? positions.find(position => position > here + tolerance) ?? end
                : positions.findLast(position => position < here - tolerance) ?? 0;
            scrollTo(destination);
        }

        function updateView() {
            const sliding = wantsSlides && cards.length > 1;
            track.dataset.cardCount = String(cards.length);
            track.classList.toggle("cy-card-slides", sliding);
            toolbar.hidden = cards.length < 2;
            arrows.hidden = !sliding;
            toggle.textContent = sliding ? "Grid view" : "Slide view";
            if (sliding) {
                track.tabIndex = 0;
                track.setAttribute("aria-roledescription", "carousel");
            } else {
                track.removeAttribute("tabindex");
                track.removeAttribute("aria-roledescription");
            }
            scrollTo(0, false);
            announcePosition();
        }

        function refreshCards() {
            const visible = [...track.children].filter(card =>
                !card.hidden && !card.hasAttribute("data-card-empty") && getComputedStyle(card).display !== "none"
            );
            if (visible.length === cards.length && visible.every((card, i) => card === cards[i])) return;
            cards = visible;
            updateView();
        }

        function settle() {
            window.clearTimeout(settleTimer);
            pendingPosition = undefined;
            announcePosition();
        }

        function findHashCard() {
            if (!isSliding() || !location.hash) return;
            let id;
            try {
                id = decodeURIComponent(location.hash.slice(1));
            } catch {
                return;
            }
            const target = document.getElementById(id);
            const card = cards.find(item => item.contains(target));
            if (card) {
                scrollTo(cardStart(card), false);
                announcePosition();
            }
        }

        previous.addEventListener("click", () => step(false));
        next.addEventListener("click", () => step(true));
        toggle.addEventListener("click", () => {
            wantsSlides = !wantsSlides;
            updateView();
        });
        track.addEventListener("scroll", () => {
            window.clearTimeout(settleTimer);
            settleTimer = window.setTimeout(settle, 130);
        }, { passive: true });
        track.addEventListener("scrollend", settle);
        for (const eventName of ["pointerdown", "wheel"]) {
            track.addEventListener(eventName, () => { pendingPosition = undefined; }, { passive: true });
        }
        track.addEventListener("keydown", event => {
            if (event.target !== track || !isSliding() || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
            switch (event.key) {
                case "ArrowLeft": step(false); break;
                case "ArrowRight": step(true); break;
                case "Home": scrollTo(0); break;
                case "End": scrollTo(limit()); break;
                default: return;
            }
            event.preventDefault();
        });
        track.addEventListener("focusin", event => {
            if (!isSliding() || event.target === track || !event.target.matches(":focus-visible")) return;
            const card = cards.find(item => item.contains(event.target));
            if (!card) return;
            const start = cardStart(card);
            if (start < track.scrollLeft - tolerance || start + card.offsetWidth > track.scrollLeft + track.clientWidth + tolerance) {
                scrollTo(start, false);
            }
        });

        new MutationObserver(records => {
            if (!records.some(record => record.target === track || record.target.parentElement === track)) return;
            window.cancelAnimationFrame(refreshFrame);
            refreshFrame = window.requestAnimationFrame(refreshCards);
        }).observe(track, {
            childList: true,
            subtree: true,
            attributes: true,
            attributeFilter: ["hidden", "class"]
        });

        if (window.ResizeObserver) new ResizeObserver(announcePosition).observe(track);
        window.addEventListener("hashchange", findHashCard);
        toolbar.hidden = true;
        refreshCards();
        findHashCard();
    }

    document.querySelectorAll("[data-card-gallery]").forEach(enhanceGallery);
})();
