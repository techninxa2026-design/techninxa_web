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
        let wantsSlides = true;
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
            attributeFilter: ["hidden", "style", "class"]
        });

        new ResizeObserver(announcePosition).observe(track);
        window.addEventListener("hashchange", findHashCard);
        toolbar.hidden = true;
        refreshCards();
        findHashCard();
    }

    document.querySelectorAll("[data-card-gallery]").forEach(enhanceGallery);
})();
