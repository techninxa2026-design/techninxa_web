
(() => {
    "use strict";

    function ready(callback) {
        if (document.readyState === "loading") {
            document.addEventListener(
                "DOMContentLoaded",
                callback,
                { once: true }
            );
        } else {
            callback();
        }
    }

    /* =========================================================
       VISIBILITY HELPERS
       ========================================================= */

    function markVisible(element) {
        if (!element) return;

        element.classList.add("is-visible");

        element.style.setProperty("opacity", "1", "important");
        element.style.setProperty("visibility", "visible", "important");
        element.style.setProperty("transform", "none", "important");
        element.style.setProperty("filter", "none", "important");
    }

    function showHeroImmediately() {
        const heroSelectors = [
            ".hero",
            ".hero-copy",
            ".hero-art",
            ".hero-bottom-line",
            ".hero-content",
            ".hero h1",
            ".hero h2",
            ".hero p",
            ".hero a",
            ".hero button",
            ".hero img",
            ".hero picture",
            ".hero .reveal"
        ];

        document
            .querySelectorAll(heroSelectors.join(","))
            .forEach(markVisible);
    }

    /* =========================================================
       REVEAL ANIMATION FALLBACK
       ========================================================= */

    function setupRevealAnimations() {
        const revealElements = document.querySelectorAll(
            ".reveal, .home-projects, .home-team-section"
        );

        if (!revealElements.length) return;

        if (!("IntersectionObserver" in window)) {
            revealElements.forEach(markVisible);
            return;
        }

        const observer = new IntersectionObserver(
            (entries, currentObserver) => {
                entries.forEach(entry => {
                    if (!entry.isIntersecting) return;

                    markVisible(entry.target);
                    currentObserver.unobserve(entry.target);
                });
            },
            {
                threshold: 0.05,
                rootMargin: "0px 0px 60px 0px"
            }
        );

        revealElements.forEach(element => {
            // Never wait for scrolling before displaying the hero.
            if (element.closest(".hero")) {
                markVisible(element);
                return;
            }

            observer.observe(element);
        });
    }

    /* =========================================================
       PROJECT HOVER STATES
       ========================================================= */

    function setupProjects() {
        const projects = document.querySelectorAll(
            ".project-card, .home-project-card, .project-item"
        );

        projects.forEach((project, index) => {
            project.style.setProperty(
                "--reveal-delay",
                `${index * 80}ms`
            );

            project.addEventListener("mouseenter", () => {
                project.classList.add("is-hovered");
            });

            project.addEventListener("mouseleave", () => {
                project.classList.remove("is-hovered");
            });
        });
    }

    /* =========================================================
       TEAM HOVER STATES
       ========================================================= */

    function setupTeam() {
        const teamMembers = document.querySelectorAll(
            ".team-card, .team-member, .home-team-card"
        );

        teamMembers.forEach(member => {
            member.addEventListener("mouseenter", () => {
                member.classList.add("is-hovered");
            });

            member.addEventListener("mouseleave", () => {
                member.classList.remove("is-hovered");
            });
        });
    }

    /* =========================================================
       INTERNAL ANCHOR NAVIGATION
       ========================================================= */

    function setupContactLinks() {
        document.querySelectorAll('a[href^="#"]').forEach(link => {
            const href = link.getAttribute("href");

            // These are handled by main.js.
            if (
                link.matches(
                    '.home-project-cta a[href="#contact"], ' +
                    '.home-team-cta a[href="#contact"]'
                )
            ) {
                return;
            }

            if (!href || href === "#") return;

            let target;

            try {
                target = document.querySelector(href);
            } catch {
                return;
            }

            if (!target) return;

            link.addEventListener("click", event => {
                // Allow normal browser behavior for modified clicks.
                if (
                    event.ctrlKey ||
                    event.metaKey ||
                    event.shiftKey ||
                    event.altKey
                ) {
                    return;
                }

                event.preventDefault();

                const reducedMotion = window.matchMedia(
                    "(prefers-reduced-motion: reduce)"
                ).matches;

                target.scrollIntoView({
                    behavior: reducedMotion ? "auto" : "smooth",
                    block: "start"
                });

                if (history.replaceState) {
                    history.replaceState(null, "", href);
                }
            });
        });
    }

    /* =========================================================
       BACK TO TOP
       ========================================================= */

    function setupBackToTop() {
        const backToTop = document.querySelector(
            "#backToTop, .back-to-top, .scroll-top"
        );

        if (!backToTop) return;

        function updateButton() {
            const shouldShow = window.scrollY > 300;

            backToTop.style.opacity = shouldShow ? "1" : "0";
            backToTop.style.visibility = shouldShow
                ? "visible"
                : "hidden";

            backToTop.style.pointerEvents = shouldShow
                ? "auto"
                : "none";
        }

        window.addEventListener("scroll", updateButton, {
            passive: true
        });

        updateButton();

        backToTop.addEventListener("click", event => {
            event.preventDefault();

            const reducedMotion = window.matchMedia(
                "(prefers-reduced-motion: reduce)"
            ).matches;

            window.scrollTo({
                top: 0,
                behavior: reducedMotion ? "auto" : "smooth"
            });
        });
    }

    /* =========================================================
       COUNTERS
       ========================================================= */

    /* =========================================================
       INITIALIZATION
       ========================================================= */

    function initialize() {
        // Run first so the hero is never left hidden.
        showHeroImmediately();

        setupRevealAnimations();
        setupProjects();
        setupTeam();
        setupContactLinks();
        setupBackToTop();

    }

    ready(initialize);

    // Recover the hero if another script modifies its visibility.
    window.addEventListener(
        "load",
        showHeroImmediately,
        { once: true }
    );
})();
