(() => {
  'use strict';

  const form = document.querySelector('[data-mn-composer]');
  if (form) {
    const radios = [...form.querySelectorAll('input[name="audience"]')];
    const panels = [...form.querySelectorAll('[data-mn-audience]')];
    const updateAudience = () => {
      const audience = form.querySelector('input[name="audience"]:checked')?.value || 'all';
      panels.forEach(panel => {
        const active = panel.dataset.mnAudience === audience;
        panel.hidden = !active;
        panel.querySelectorAll('input,select').forEach(input => {
          input.disabled = !active;
          if (input.name === 'groupId') input.required = active;
        });
      });
    };
    radios.forEach(radio => radio.addEventListener('change', updateAudience));
    updateAudience();

    const search = form.querySelector('[data-mn-person-search]');
    const people = [...form.querySelectorAll('[data-mn-person]')];
    const checkboxes = [...form.querySelectorAll('input[name="personIds"]')];
    const count = form.querySelector('[data-mn-selection-count]');
    const updatePeople = () => {
      const term = (search?.value || '').trim().toLowerCase();
      people.forEach(row => { row.hidden = term !== '' && !row.dataset.mnPerson.includes(term); });
      const selected = checkboxes.filter(input => input.checked).length;
      if (count) count.textContent = `${selected} worker${selected === 1 ? '' : 's'} selected`;
    };
    search?.addEventListener('input', updatePeople);
    checkboxes.forEach(input => input.addEventListener('change', updatePeople));
    updatePeople();
    form.addEventListener('submit', event => {
      const audience = form.querySelector('input[name="audience"]:checked')?.value;
      if (audience === 'people' && !checkboxes.some(input => input.checked)) {
        event.preventDefault();
        const visible = checkboxes.find(input => !input.closest('[data-mn-person]')?.hidden);
        if (visible) visible.focus();
        else search?.focus();
        count?.scrollIntoView({ block: 'nearest' });
      }
    });
  }

  // The entire notification card opens its destination; independent buttons
  // such as "Mark read" keep their original behavior.
  document.querySelectorAll('[data-mn-card]').forEach(card => {
    const open = card.querySelector('form[action="/manpower/notifications/open"]');
    if (!open) return;
    card.setAttribute('tabindex', '0');
    card.setAttribute('role', 'link');
    card.setAttribute('aria-label', 'Open notification details');
    card.addEventListener('click', event => {
      if (event.target.closest('button,form,a,input,textarea,select')) return;
      open.requestSubmit();
    });
    card.addEventListener('keydown', event => {
      if (event.key !== 'Enter' && event.key !== ' ') return;
      if (event.target !== card) return;
      event.preventDefault();
      open.requestSubmit();
    });
  });

  const badges = [...document.querySelectorAll('[data-mm-unread-count]')];
  if (!badges.length) return;
  const endpoint = '/manpower/notifications/unread-count';
  const refreshCount = async () => {
    if (document.hidden) return;
    try {
      const response = await fetch(endpoint, { credentials: 'same-origin', headers: { Accept: 'application/json' } });
      if (!response.ok) return;
      const data = await response.json();
      const value = Math.max(0, Number(data.count) || 0);
      badges.forEach(badge => {
        badge.textContent = value > 99 ? '99+' : String(value);
        badge.hidden = value === 0;
        badge.setAttribute('aria-label', `${value} unread notification${value === 1 ? '' : 's'}`);
      });
    } catch (_) {
      // The page remains usable when a count refresh is temporarily unavailable.
    }
  };
  refreshCount();
  window.setInterval(refreshCount, 25000);
  document.addEventListener('visibilitychange', refreshCount);
})();
