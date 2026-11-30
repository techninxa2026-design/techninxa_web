/* Client-side product catalogue filters. Catalogue data remains server-rendered and crawlable. */
(() => {
    "use strict";

    function ready() {
        const search = document.getElementById("cyCatalogueSearch");
        const count = document.getElementById("cyCatalogueCount");
        const empty = document.getElementById("cyCatalogueEmpty");
        const reset = document.getElementById("cyCatalogueReset");
        const cards = [...document.querySelectorAll("[data-cy-product-card]")];
        const filters = [...document.querySelectorAll("[data-cy-filter]")];

        if (!search || !cards.length) return;

        const normalize = value => String(value || "").toLocaleLowerCase().trim();
        const initialFamily = new URLSearchParams(window.location.search).get("family");
        let family = filters.some(button => button.dataset.cyFilter === initialFamily) ? initialFamily : "all";

        let initialized = false;
        const movement = new Map();
        const apply = () => {
            const animate = initialized && !matchMedia("(prefers-reduced-motion: reduce)").matches;
            const positions = new Map();
            for (const card of cards) {
                if (animate && !card.hidden) positions.set(card, card.getBoundingClientRect());
                movement.get(card)?.cancel();
            }
            initialized = true;
            const query = normalize(search.value);
            let visible = 0;
            cards.forEach(card => {
                const familyMatch = family === "all" || card.dataset.family === family;
                const textMatch = !query || normalize(card.dataset.search).includes(query) || normalize(card.dataset.family).includes(query);
                const show = familyMatch && textMatch;
                card.hidden = !show;
                // The grid sets display explicitly for visible cards, so ensure the HTML hidden attribute wins.
                card.style.display = show ? "" : "none";
                if (show) visible++;
            });

            if (animate) {
                for (const card of cards) {
                    if (card.hidden || !card.animate) continue;
                    const from = positions.get(card);
                    const to = card.getBoundingClientRect();
                    if (to.bottom < 0 || to.top > innerHeight) continue;
                    const dx = from ? from.left - to.left : 0;
                    const dy = from ? from.top - to.top : 8;
                    if (!dx && !dy) continue;
                    movement.set(card, card.animate([
                        {translate: dx + "px " + dy + "px", opacity: from ? 1 : .5},
                        {translate: "0 0", opacity: 1}
                    ], {duration: 400, easing: "cubic-bezier(.22,1,.36,1)"}));
                }
            }
            filters.forEach(button => {
                const isSelected = button.dataset.cyFilter === family;
                button.classList.toggle("is-active", isSelected);
                button.setAttribute("aria-pressed", isSelected ? "true" : "false");
            });
            if (count) count.textContent = visible === 1 ? "1 section" : visible + " sections";
            empty?.classList.toggle("is-visible", visible === 0);
        };

        const selectFamily = value => {
            family = value;
            const url = new URL(window.location.href);
            if (value === "all") url.searchParams.delete("family");
            else url.searchParams.set("family", value);
            window.history.replaceState(null, "", url.pathname + url.search + url.hash);
            apply();
        };

        filters.forEach(button => button.addEventListener("click", () => selectFamily(button.dataset.cyFilter || "all")));
        search.addEventListener("input", apply);
        reset?.addEventListener("click", () => {
            search.value = "";
            selectFamily("all");
            search.focus();
        });
        apply();
    }

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", ready, { once: true });
    else ready();
})();