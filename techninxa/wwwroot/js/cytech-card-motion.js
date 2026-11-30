(() => {
    "use strict";

    const root = document.documentElement;
    const reduce = matchMedia("(prefers-reduced-motion: reduce)");
    root.dataset.motion ||= "standard";

    const cards = document.querySelectorAll(
        "[data-card-gallery] > :not([data-card-empty]), [data-card-panel='collection'] > *, [data-card-panel='lift']"
    );
    const observer = "IntersectionObserver" in window && !reduce.matches
        ? new IntersectionObserver(entries => {
            let order = 0;
            for (const { target, isIntersecting } of entries) {
                if (!isIntersecting) continue;
                observer.unobserve(target);
                if (reduce.matches || target.matches(":focus-within")) continue;
                target.style.setProperty("--cy-order", String(Math.min(order++, 5)));
                target.setAttribute("data-cy-enter", "");
            }
        }, { threshold: .12 })
        : null;

    for (const card of cards) {
        card.classList.add("cy-card");
        observer?.observe(card);
    }

    let frame, active;
    document.addEventListener("pointermove", event => {
        if (event.pointerType !== "mouse" || reduce.matches) return;
        cancelAnimationFrame(frame);
        frame = requestAnimationFrame(() => {
            const card = event.target.closest?.(".cy-card");
            if (active && active !== card) clear();
            if (!card) return;

            const box = card.getBoundingClientRect();
            const x = event.clientX - box.left;
            const y = event.clientY - box.top;
            const dx = (x / box.width - .5) * 2;
            const dy = (y / box.height - .5) * 2;
            card.style.setProperty("--mx", `${x}px`);
            card.style.setProperty("--my", `${y}px`);
            card.style.setProperty("--cy-axis", `${-dy} ${dx} 0.01`);
            card.style.setProperty("--cy-turn", String(Math.min(1, Math.hypot(dx, dy))));
            active = card;
        });
    }, { passive: true });

    function clear() {
        if (!active) return;
        for (const property of ["--mx", "--my", "--cy-axis", "--cy-turn"]) active.style.removeProperty(property);
        active = null;
    }
    root.addEventListener("pointerleave", clear);
    reduce.addEventListener("change", clear);
    root.classList.add("js");
})();
