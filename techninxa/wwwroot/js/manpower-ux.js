(() => {
  'use strict';

  for (const control of document.querySelectorAll('[data-mm-reveal-password]')) {
    const field = document.getElementById(control.getAttribute('aria-controls'));
    if (!field) continue;
    control.addEventListener('click', () => {
      const visible = field.type === 'password';
      field.type = visible ? 'text' : 'password';
      control.textContent = visible ? 'Hide' : 'Show';
      control.setAttribute('aria-pressed', String(visible));
      control.setAttribute('aria-label', visible ? 'Hide password' : 'Show password');
      field.focus({preventScroll:true});
    });
  }

  // A single touch/keyboard-friendly member picker replaces Ctrl/Cmd multi-select.
  // Values retain the existing MVC field names: personIds and members.
  for (const picker of document.querySelectorAll('[data-mm-member-picker]')) {
    const search = picker.querySelector('[data-mm-picker-search]');
    const count = picker.querySelector('[data-mm-picker-count]');
    const feedback = picker.querySelector('[data-mm-picker-feedback]');
    const isTeamList = !!picker.querySelector('.mm-group-team-options');
    const item = isTeamList ? 'team' : 'worker';
    const initialPrompt = feedback?.textContent;
    const selectVisible = picker.querySelector('[data-mm-select-visible]');
    const clearSelection = picker.querySelector('[data-mm-clear-selection]');
    const rows = [...picker.querySelectorAll('.mm-picker-option')];
    const boxes = rows.map(row => row.querySelector('input[type="checkbox"]'));
    const form = picker.closest('form');

    const update = () => {
      // The permanent switch is tied to the same worker's membership check.
      rows.forEach((row,index) => {
        const flag=row.querySelector('input[name="permanentMembers"]');
        if(!flag)return;
        const chosen=!!boxes[index]?.checked&&!boxes[index]?.disabled;
        flag.disabled=!chosen;
        if(!chosen)flag.checked=false;
      });
      const permanentFlags=[...picker.querySelectorAll('input[name="permanentMembers"]:checked:not([disabled])')];
      const owner=picker.querySelector('[data-mm-permanent-engineer]');
      if(owner)owner.required=permanentFlags.length>0;
      const selected = boxes.filter(box => box.checked).length;
      if (count) count.textContent = selected === 1 ? '1 selected' : selected + ' selected';
      if (feedback) {
        feedback.classList.remove('mm-picker-error');
        if (selected > 0) feedback.textContent = selected + ' ' + item + (selected === 1 ? ' selected.' : 's selected.');
        else if (rows.length) feedback.textContent = initialPrompt;
        else feedback.textContent = isTeamList ? '' : 'No eligible team workers yet. Add a team member first.';
      }
    };
    for (const box of boxes) box.addEventListener('change', update);
    picker.querySelectorAll('input[name="permanentMembers"]').forEach(flag=>flag.addEventListener('change',update));
    selectVisible?.addEventListener('click', () => {
      for (const row of rows) {
        const box = row.querySelector('input[type="checkbox"]');
        if (!row.hidden && box) box.checked = true;
      }
      update();
    });
    clearSelection?.addEventListener('click', () => {
      for (const box of boxes) box.checked = false;
      update();
      search?.focus({preventScroll:true});
    });
    search?.addEventListener('input', () => {
      const q = search.value.trim().toLocaleLowerCase();
      for (const row of rows) {
        row.hidden = !row.textContent.toLocaleLowerCase().includes(q);
      }
    });
    form?.addEventListener('submit', event => {
      if(picker.hasAttribute('data-mm-permanent-picker')){
        const owner=picker.querySelector('[data-mm-permanent-engineer]');
        if(owner&&owner.required&&!boxes.some(b=>b.checked&&b.value===owner.value)){
          event.preventDefault();
          owner.setCustomValidity('Select a responsible Engineer from the checked team members.');
          owner.reportValidity();
          owner.addEventListener('change',()=>owner.setCustomValidity(''),{once:true});
          return;
        }
      }
      if (!picker.hasAttribute('data-mm-require-member')) return;
      if (boxes.some(box => box.checked)) return;
      event.preventDefault();
      if (feedback) {
        feedback.classList.add('mm-picker-error');
        feedback.textContent = 'Choose at least one ' + item + ' before continuing.';
      }
      if (search) search.focus();
      else picker.scrollIntoView({block:'center',behavior:'auto'});
    });
    update();
  }

  // CRM tab activation and hash navigation now live in manpower-crm.js.

  // Center the active destination in the horizontal mobile dock, especially
  // the Admin's Users/Records and Engineer's Approvals tabs.
  const nav = document.querySelector('.mm-menu');
  const activeNav = nav?.querySelector('a.active');
  if (nav && activeNav) {
    const revealActive = () => {
      if (window.innerWidth > 820) return;
      const navRect = nav.getBoundingClientRect();
      const activeRect = activeNav.getBoundingClientRect();
      const delta = (activeRect.left + activeRect.width/2) -
                    (navRect.left + navRect.width/2);
      nav.scrollLeft += delta;
    };
    if (document.readyState === 'complete') revealActive();
    else window.addEventListener('load', revealActive, {once:true});
  }

  // Prevent duplicate messages/notices after double clicking Save. All
  // controls are restored naturally on a fresh navigation or validation error.
  for (const form of document.querySelectorAll('.mm-chat-compose:not([data-mm-chat-ajax]), .mm-form')) {
    if (form.id === 'mm-attendance-form' || form.classList.contains('mm-create-form')) continue;
    form.addEventListener('submit', event => {
      if (event.defaultPrevented || !form.checkValidity() || form.dataset.mmSubmitting === 'true') return;
      form.dataset.mmSubmitting = 'true';
      const submit = form.querySelector('button[type="submit"],button:not([type])');
      if (submit) {
        submit.dataset.mmOriginalLabel = submit.textContent;
        submit.textContent = 'Saving…';
        // Avoid disabling a submitter before its name/value is captured by
        // the browser. Server navigation will replace the document.
        submit.setAttribute('aria-disabled', 'true');
      }
    });
    form.addEventListener('click', event => {
      if (form.dataset.mmSubmitting === 'true' && event.target.closest('button[type="submit"]')) {
        event.preventDefault();
      }
    });
  }
})();
