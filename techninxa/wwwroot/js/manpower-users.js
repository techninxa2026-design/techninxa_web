(() => {
  "use strict";
  const directory = document.querySelector("[data-mm-users-directory]");
  const search = document.querySelector("[data-mm-users-search]");
  if (!directory || !search) return;

  const cards = Array.from(directory.querySelectorAll("[data-mm-user-card]"));
  search.addEventListener("input", () => {
    const term = search.value.trim().toLocaleLowerCase();
    for (const card of cards) {
      card.hidden = !card.dataset.mmUserSearch.toLocaleLowerCase().includes(term);
    }
  });

  document.querySelectorAll("[data-mm-panel-target]").forEach((button) => {
    const panel = document.getElementById(button.dataset.mmPanelTarget);
    if (!panel) return;
    button.addEventListener("click", () => {
      const opening = panel.hidden;
      const owner = button.closest(".mm-user-card") ||
        button.closest(".mm-user-creator");
      if (owner) owner.querySelectorAll("[data-mm-panel]").forEach((item) => {
        item.hidden = true;
      });
      if (owner) owner.querySelectorAll("[data-mm-panel-target]").forEach((item) => {
        item.setAttribute("aria-expanded", "false");
        item.classList.remove("mm-user-selected");
      });
      panel.hidden = !opening;
      button.setAttribute("aria-expanded", String(opening));
      button.classList.toggle("mm-user-selected", opening);
      if (opening) panel.querySelector("input:not([type=hidden]),select")?.focus({preventScroll:true});
    });
  });

  const dialog = document.getElementById("mm-user-delete-dialog");
  if (!dialog || typeof dialog.showModal !== "function") return;
  const userId = dialog.querySelector("[data-mm-delete-id]");
  const display = dialog.querySelector("[data-mm-delete-display]");
  const username = dialog.querySelector("[data-mm-delete-username]");
  const confirm = dialog.querySelector("[data-mm-delete-confirm]");
  const submit = dialog.querySelector("[data-mm-delete-submit]");
  const cancel = dialog.querySelector("[data-mm-delete-cancel]");
  let expected = "";

  const updateConfirm = () => {
    submit.disabled = confirm.value.trim().toLocaleLowerCase() !== expected.toLocaleLowerCase();
  };
  confirm.addEventListener("input", updateConfirm);
  cancel.addEventListener("click", () => dialog.close());
  dialog.addEventListener("close", () => {
    expected = "";
    userId.value = "";
    confirm.value = "";
    submit.disabled = true;
  });
  directory.querySelectorAll("[data-mm-delete]").forEach(button => {
    button.addEventListener("click", () => {
      userId.value = button.dataset.mmUserId;
      expected = button.dataset.mmUserName;
      display.textContent = button.dataset.mmDisplayName;
      username.textContent = "@" + expected;
      confirm.value = "";
      submit.disabled = true;
      dialog.showModal();
      confirm.focus();
    });
  });
})();
