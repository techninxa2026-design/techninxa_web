(() => {
  "use strict";
  const directory = document.querySelector("[data-mm-users-directory]");
  const search = document.querySelector("[data-mm-users-search]");
  if (!directory || !search) return;

  directory.querySelectorAll("[data-mm-assign-team]").forEach(form => {
    const group = form.elements.groupId;
    const team = form.elements.teamId;
    const role = form.elements.namedItem("role");
    const person = form.elements.namedItem("id").value;
    const leading = Array.from(team.options).find(o => o.dataset.leader === person);
    const supervisor = role.querySelector('option[value="supervisor"]');
    const engineer = role.querySelector('option[value="engineer"]');
    const note = form.querySelector("[data-mm-leader-note]");
    function showRole() {
      const pairs = (team.selectedOptions[0]?.dataset.roles || "").split(",");
      const match = pairs.find(pair => pair.startsWith(group.value + "="));
      const selected = team.selectedOptions[0];
      const occupied = selected?.dataset.leader && selected.dataset.leader !== person;
      const elsewhere = leading && leading.value !== team.value;
      const linked = !!group.selectedOptions[0]?.dataset.teams;
      supervisor.disabled = !team.value || !linked || !!occupied || !!elsewhere;
      const current = match?.split("=")[1] || role.dataset.requested || "member";
      engineer.disabled = !!selected?.dataset.engineer && selected.dataset.engineer !== person;
      role.value = (supervisor.disabled && current === "supervisor") ||
        (engineer.disabled && current === "engineer") ? "member" : current;
      note.hidden = !team.value;
      note.textContent = !linked ? "Link the team to this group in Groups before assigning a Team Leader."
        : elsewhere ? "This person already leads " + leading.text + ". Change that role to Member first."
        : occupied ? selected.dataset.leaderName + " already leads this team. Change their role to Member first."
        : selected?.dataset.leader ? "This person leads this team."
        : "This team has no leader. Select Supervisor / Team Leader to appoint one.";
      if (engineer.disabled) note.textContent += " This team already has an engineer. Change the engineer in Teams.";
    }
    function showTeams() {
      const ids = (group.selectedOptions[0]?.dataset.teams || "").split(",").filter(Boolean);
      team.disabled = !group.value;
      for (const option of team.options) {
        const hide = !!option.value && ids.length > 0 && !ids.includes(option.value);
        option.disabled = option.hidden = hide;
      }
      if (team.selectedOptions[0]?.disabled || !group.value) team.value = "";
      if (ids.length === 1) team.value = ids[0];
      showRole();
    }
    group.addEventListener("change", showTeams);
    team.addEventListener("change", showRole);
    showTeams();
  });

  const sections = Array.from(directory.querySelectorAll("[data-mm-category]"), section => ({
    section,
    count: section.querySelector("[data-mm-category-count]"),
    cards: Array.from(section.querySelectorAll("[data-mm-user-card]"), card => ({
      card,
      text: [card.dataset.mmUserSearch, card.querySelector(".mm-user-group-roles")?.textContent]
        .join(" ").replace(/\s+/g, " ").toLocaleLowerCase()
    }))
  }));
  const empty = directory.querySelector("[data-mm-user-empty]");
  function filterDirectory() {
    const term = search.value.trim().toLocaleLowerCase();
    let total = 0;
    for (const {section, count, cards} of sections) {
      let matches = 0;
      for (const {card, text} of cards) {
        card.hidden = !text.includes(term);
        if (!card.hidden) matches++;
      }
      section.hidden = matches === 0;
      count.textContent = String(matches);
      total += matches;
    }
    if (empty) empty.hidden = total > 0;
  }
  search.addEventListener("input", filterDirectory);
  filterDirectory();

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
