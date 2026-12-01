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
    const rows = [...picker.querySelectorAll('.mm-picker-option')];
    const boxes = rows.map(row => row.querySelector('input[type="checkbox"]'));
    const form = picker.closest('form');

    const update = () => {
      const selected = boxes.filter(box => box.checked).length;
      if (count) count.textContent = selected === 1 ? '1 selected' : selected + ' selected';
      if (feedback) {
        feedback.classList.remove('mm-picker-error');
        if (selected > 0) feedback.textContent = selected + (selected === 1 ? ' worker selected.' : ' workers selected.');
        else feedback.textContent = rows.length ? 'Choose workers by tapping the cards.' : 'No eligible team workers yet. Add a team member first.';
      }
    };
    for (const box of boxes) box.addEventListener('change', update);
    search?.addEventListener('input', () => {
      const q = search.value.trim().toLocaleLowerCase();
      for (const row of rows) {
        row.hidden = !row.textContent.toLocaleLowerCase().includes(q);
      }
    });
    form?.addEventListener('submit', event => {
      if (!picker.hasAttribute('data-mm-require-member')) return;
      if (boxes.some(box => box.checked)) return;
      event.preventDefault();
      if (feedback) {
        feedback.classList.add('mm-picker-error');
        feedback.textContent = 'Choose at least one worker before continuing.';
      }
      if (search) search.focus();
      else picker.scrollIntoView({block:'center',behavior:'auto'});
    });
    update();
  }

  // The original Flutter demo makes the current workspace tab clear. Reflect
  // the same active state on the website's anchored Chat/Notices/Issues/People tabs.
  const sectionLinks = [...document.querySelectorAll('.mm-section-tabs a[href^="#"]')];
  if (sectionLinks.length) {
    const mark = () => {
      const hash = window.location.hash || '#mm-chat';
      for (const link of sectionLinks) {
        const active = link.getAttribute('href') === hash;
        link.classList.toggle('mm-anchor-active', active);
        if (active) link.setAttribute('aria-current', 'location');
        else link.removeAttribute('aria-current');
      }
    };
    window.addEventListener('hashchange', mark);
    for (const link of sectionLinks) link.addEventListener('click', () => {
      for (const other of sectionLinks) other.classList.remove('mm-anchor-active');
      link.classList.add('mm-anchor-active');
    });
    mark();
  }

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
  for (const form of document.querySelectorAll('.mm-chat-compose, .mm-form')) {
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
