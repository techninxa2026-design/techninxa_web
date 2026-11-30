(() => {
    "use strict";

    const root = document.querySelector("[data-cy-services-showcase]");
    if (!root) return;

    const list = root.querySelector(".cy-services-list");
    const rows = Array.from(list.querySelectorAll("[data-cy-service-row]"));
    const links = rows.map(row => row.querySelector(".cy-services-link"));
    const photos = rows.map(row => row.querySelector("img"));
    const feature = root.querySelector(".cy-services-feature");
    const layers = Array.from(feature.querySelectorAll(".cy-services-feature-photo"));
    const caption = root.querySelector(".cy-services-feature-title");
    const counter = root.querySelector(".cy-services-count strong");
    const segments = Array.from(root.querySelectorAll(".cy-services-progress-track span"));
    const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
    const canAnimate = typeof Element.prototype.animate === "function";
    const entered = new Set();
    const rowAnimations = new Map();
    let galleryAnimations = [];
    let activeIndex = 0;
    let frontLayer = 0;
    let lastScroll = window.scrollY;
    let direction = 1;
    let frame = 0;

    function animateFeature(index, travel) {
        galleryAnimations.forEach(animation => animation.cancel());
        galleryAnimations = [];

        const previous = layers[frontLayer];
        frontLayer = 1 - frontLayer;
        const incoming = layers[frontLayer];
        incoming.src = photos[index].currentSrc || photos[index].src;
        incoming.hidden = false;
        incoming.classList.remove("is-visible");
        previous.classList.add("is-visible");
        caption.style.opacity = "0";
        caption.style.transform = `translateY(${travel * 10}px)`;

        requestAnimationFrame(() => {
            incoming.classList.add("is-visible");
            caption.textContent = rows[index].querySelector(".cy-services-title").textContent;
            caption.style.opacity = "";
            caption.style.transform = "";
            previous.classList.remove("is-visible");
            previous.hidden = true;
        });

        if (!canAnimate || reducedMotion.matches || feature.offsetWidth === 0) return;

        const incomingAnimation = incoming.animate([
            { clipPath: travel > 0 ? "inset(100% 0 0 0)" : "inset(0 0 100% 0)", transform: "scale(1.06)" },
            { clipPath: "inset(0)", transform: "scale(1)" }
        ], { duration: 680, easing: "cubic-bezier(.22,1,.36,1)" });
        const captionAnimation = caption.animate([
            { opacity: 0, transform: `translateY(${travel * 18}px)` },
            { opacity: 1, transform: "translateY(0)" }
        ], { duration: 470, delay: 115, easing: "cubic-bezier(.22,1,.36,1)" });
        galleryAnimations = [incomingAnimation, captionAnimation];
    }

    function setActive(index, travel) {
        if (index === activeIndex) return;
        rows[activeIndex].classList.remove("is-current");
        rows[index].classList.add("is-current");
        activeIndex = index;
        counter.textContent = String(index + 1).padStart(2, "0");
        segments.forEach((segment, position) => {
            segment.classList.toggle("is-past", position < index);
            segment.classList.toggle("is-current", position === index);
        });
        animateFeature(index, travel);
    }

    function revealRows(rects, height) {
        const arriving = [];
        rects.forEach((rect, index) => {
            if (rect.bottom <= 0 || rect.top >= height) {
                entered.delete(index);
                rowAnimations.get(index)?.cancel();
                rowAnimations.delete(index);
                rows[index].classList.remove("is-entering");
                return;
            }

            const margin = Math.min(42, rect.height / 3);
            if (!entered.has(index) && rect.bottom > margin && rect.top < height - margin) {
                entered.add(index);
                arriving.push(index);
            }
        });

        if (!canAnimate || reducedMotion.matches) return;
        if (direction < 0) arriving.reverse();

        arriving.forEach((index, order) => {
            if (links[index].matches(":focus-visible")) return;
            const link = links[index];
            link.style.setProperty("--cy-services-travel", `${direction * 21}px`);
            link.style.setProperty("--cy-services-delay", `${Math.min(order * 45, 135)}ms`);
            rows[index].classList.add("is-entering");
            const animation = link.animate([
                { opacity: 0, transform: `translateY(${direction * 21}px)` },
                { opacity: 1, transform: "translateY(0)" }
            ], { duration: 550, delay: Math.min(order * 45, 135), easing: "cubic-bezier(.22,1,.36,1)" });
            rowAnimations.set(index, animation);
            animation.onfinish = animation.oncancel = () => {
                if (rowAnimations.get(index) === animation) {
                    rowAnimations.delete(index);
                    rows[index].classList.remove("is-entering");
                    link.style.removeProperty("--cy-services-travel");
                    link.style.removeProperty("--cy-services-delay");
                }
            };
        });
    }

    function syncServices() {
        frame = 0;
        const scroll = window.scrollY;
        if (scroll !== lastScroll) direction = scroll > lastScroll ? 1 : -1;
        lastScroll = scroll;

        const viewport = document.documentElement.clientHeight;
        const rects = rows.map(row => row.getBoundingClientRect());
        revealRows(rects, viewport);

        const focused = links.indexOf(document.activeElement);
        const focusedRect = rects[focused];
        if (focusedRect && focusedRect.bottom > 0 && focusedRect.top < viewport &&
            links[focused].matches(":focus-visible")) {
            setActive(focused, focused >= activeIndex ? 1 : -1);
            return;
        }

        const centers = rects.map(rect => scroll + rect.top + rect.height / 2);
        const guide = viewport * .39;
        const start = Math.max(0, centers[0] - guide);
        const end = Math.min(centers.at(-1) - guide, document.documentElement.scrollHeight - viewport);
        const progress = end > start ? Math.min(1, Math.max(0, (scroll - start) / (end - start))) : 0;
        const target = centers[0] + progress * (centers.at(-1) - centers[0]);
        let closest = 0;
        centers.forEach((center, index) => {
            if (Math.abs(center - target) < Math.abs(centers[closest] - target)) closest = index;
        });
        setActive(closest, direction);
    }

    function scheduleSync() {
        if (!frame) frame = requestAnimationFrame(syncServices);
    }

    window.addEventListener("scroll", scheduleSync, { passive: true });
    window.addEventListener("resize", scheduleSync, { passive: true });
    window.addEventListener("pageshow", scheduleSync);
    list.addEventListener("focusin", scheduleSync);
    list.addEventListener("focusout", scheduleSync);
    reducedMotion.addEventListener("change", () => {
        rowAnimations.forEach(animation => animation.cancel());
        rowAnimations.clear();
        rows.forEach(row => row.classList.remove("is-entering"));
        galleryAnimations.forEach(animation => animation.cancel());
        scheduleSync();
    });

    syncServices();
})();
