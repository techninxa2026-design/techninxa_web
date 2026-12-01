(() => {
  "use strict";
  const search = document.querySelector("[data-mm-users-search]");
  const directory = document.querySelector("[data-mm-users-directory]");
  if (!search || !directory) return;
  const cards = [...directory.querySelectorAll("[data-mm-user-card]")];
  search.addEventListener("input", () => {
    const term = search.value.trim().toLocaleLowerCase();
    for (const card of cards) {
      card.hidden = !card.dataset.mmUserSearch.toLocaleLowerCase().includes(term);
    }
  });
})();
