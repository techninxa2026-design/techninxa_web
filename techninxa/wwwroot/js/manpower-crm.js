/* Cytech Manpower CRM interactions.
   Progressive enhancement: native links/forms remain available without JS.
   Server-side group permissions and Work Permit verification stay authoritative. */
(() => {
  'use strict';

  // Record pages show their data first. Advanced creation forms open only
  // after an explicit action and remain fully usable without JavaScript.
  for (const trigger of document.querySelectorAll('[data-mm-reveal-details]')) {
    const panel = document.getElementById(trigger.dataset.mmRevealDetails);
    if (!panel || panel.tagName !== 'DETAILS') continue;
    const sync = () => trigger.setAttribute('aria-expanded', String(panel.open));
    trigger.addEventListener('click', () => {
      panel.open = !panel.open;
      sync();
      if (panel.open) {
        panel.scrollIntoView({block: 'nearest', behavior: 'auto'});
        panel.querySelector('input:not([type="hidden"]),textarea,select')?.focus({preventScroll: true});
      } else {
        trigger.focus();
      }
    });
    panel.addEventListener('toggle', sync);
    sync();
  }

  // Group directory has no room tabs. Do not abort other controls (Group
  // search, Team selection and form enhancements) when the tablist is absent.
  const tablist = document.querySelector('.mm-section-tabs[role="tablist"]');
  if (tablist) {
    const tabs = [...tablist.querySelectorAll('[role="tab"][aria-controls]')];
    const panels = tabs.map(tab => document.getElementById(tab.getAttribute('aria-controls')));
    const ids = new Set(panels.filter(Boolean).map(panel => panel.id));
    if (panels.every(Boolean)) {

  const selectPanel = (targetId, {focus = false, updateHistory = false, reveal = false} = {}) => {
    const id = ids.has(targetId) ? targetId : 'mm-chat';
    for (let index = 0; index < tabs.length; index++) {
      const active = panels[index].id === id;
      panels[index].hidden = !active;
      tabs[index].classList.toggle('mm-anchor-active', active);
      tabs[index].setAttribute('aria-selected', String(active));
      tabs[index].tabIndex = active ? 0 : -1;
      tabs[index].removeAttribute('aria-current');
    }
    if (updateHistory && location.hash !== '#' + id) {
      history.pushState(null, '', '#' + id);
    }
    const activeTab = tabs.find(tab => tab.getAttribute('aria-controls') === id);
    if (focus) activeTab?.focus({preventScroll: true});
    if (reveal) tablist.scrollIntoView({block: 'start', behavior: 'auto'});
    return id;
  };

  selectPanel(location.hash.slice(1));
  document.documentElement.classList.add('mm-workspace-enhanced');

  // Direct links inside attendance notices, chat and the page action bar all
  // activate the relevant panel instead of scrolling through other tasks.
  document.addEventListener('click', event => {
    const link = event.target.closest('a[href^="#mm-"]');
    if (!link) return;
    const target = link.hash.slice(1);
    if (!ids.has(target)) return;
    event.preventDefault();
    selectPanel(target, {focus: true, updateHistory: true, reveal: true});
  });

  tablist.addEventListener('keydown', event => {
    const focused = event.target.closest('[role="tab"]');
    const index = tabs.indexOf(focused);
    if (index === -1) return;
    let next = index;
    if (event.key === 'ArrowRight') next = (index + 1) % tabs.length;
    else if (event.key === 'ArrowLeft') next = (index + tabs.length - 1) % tabs.length;
    else if (event.key === 'Home') next = 0;
    else if (event.key === 'End') next = tabs.length - 1;
    else return;
    event.preventDefault();
    selectPanel(panels[next].id, {focus: true, updateHistory: true});
  });
  window.addEventListener('hashchange', () => selectPanel(location.hash.slice(1)));
  window.addEventListener('popstate', () => selectPanel(location.hash.slice(1)));
    }
  }

  const groupSearch = document.querySelector('[data-mm-group-search]');
  if (groupSearch) {
    const choices = [...document.querySelectorAll('[data-mm-group-choice]')];
    const status = document.createElement('p');
    status.className = 'mm-group-search-feedback';
    status.setAttribute('role', 'status');
    groupSearch.closest('.mm-group-find')?.after(status);
    const filter = () => {
      const q = groupSearch.value.trim().toLocaleLowerCase();
      let visible = 0;
      for (const choice of choices) {
        choice.hidden = !choice.textContent.toLocaleLowerCase().includes(q);
        if (!choice.hidden) visible++;
      }
      status.textContent = visible === 0 ? 'No matching groups. Try a different name.' :
        q ? visible + (visible === 1 ? ' workspace found' : ' workspaces found') : '';
    };
    groupSearch.addEventListener('input', filter);
  }

  // Send chat messages in place. Clear the draft only after the backend
  // confirms it has saved the event; failures preserve the user's text.
  const compose = document.querySelector('.mm-chat-compose[data-mm-chat-ajax]');
  if (compose) {
    const input = compose.querySelector('textarea[name="text"],input[name="text"]');
    const submit = compose.querySelector('button[type="submit"]');
    const submitLabel = submit?.querySelector('[data-mm-send-label]') || submit;
    const feedback = compose.querySelector('.mm-chat-feedback');
    const counter = compose.querySelector('[data-mm-character-count]');
    let busy = false;
    const updateCount = () => {
      if (counter && input) counter.textContent = input.value.length + ' / ' + input.maxLength;
    };
    input?.addEventListener('input', updateCount);
    input?.addEventListener('keydown', event => {
      if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
        event.preventDefault();
        compose.requestSubmit(submit);
      }
    });
    updateCount();
    compose.addEventListener('submit', async event => {
      event.preventDefault();
      if (busy || !input?.value.trim() || !compose.reportValidity()) return;
      busy = true;
      submit.disabled = true;
      submitLabel.textContent = 'Sending…';
      feedback.textContent = '';
      feedback.classList.remove('is-error');
      try {
        const response = await fetch(compose.action, {
          method: 'POST', credentials: 'same-origin',
          headers: {Accept: 'application/json'},
          body: new FormData(compose)
        });
        if (!response.ok) {
          if (response.status === 401 || response.status === 403) {
            throw new Error('Your session or group access has changed. Sign in again to send messages.');
          }
          throw new Error('Message not saved. Check the connection and try again.');
        }
        const saved = await response.json();
        if (!saved.id || saved.kind !== 'chat') throw new Error('The server did not confirm your message.');
        input.value = '';
        updateCount();
        feedback.textContent = 'Message sent';
        // The existing polling endpoint returns the canonical, authorized
        // event list and handles duplicates by event ID.
        await window.cytechRefreshConversation?.();
        input.focus();
      } catch (error) {
        feedback.textContent = error.message || 'Unable to send message. Try again.';
        feedback.classList.add('is-error');
      } finally {
        busy = false;
        submit.disabled = false;
        submitLabel.textContent = 'Send';
      }
    });
  }

  for (const leader of document.querySelectorAll('[data-team-leader]')) {
    const members = [...leader.form.querySelectorAll('[name="members"]')];
    const sync = () => {
      const selected = new Set(members.filter(m=>m.checked).map(m=>m.value));
      for(const option of leader.options) option.hidden = !!option.value && !selected.has(option.value);
      if(!selected.has(leader.value)) leader.value='';
    };
    leader.form.addEventListener('change',sync);
    sync();
  }

  const dialog = document.getElementById('mm-attendance-dialog');
  const form = document.getElementById('mm-attendance-form');
  if (!dialog || !form) return;

  const steps = [...form.querySelectorAll('[data-mm-wizard-step]')];
  const progress = [...dialog.querySelectorAll('[data-mm-progress-step]')];
  const code = form.querySelector('#mm-confirmed-code');
  const file = form.querySelector('#mm-permit-file');

  const date = form.querySelector('[name="workDate"]');
  const company=form.querySelector('[name="workedUnderCompany"]');
  const engineer=form.querySelector('[name="reviewEngineerId"]');
  const reviewer = form.querySelector('#mm-review-confirm');
  const finalButton = form.querySelector('#mm-publish-button');
  const firstNext = form.querySelector('#mm-attendance-next-0');
  const crewSummary = form.querySelector('#mm-crew-live-summary');
  const reviewSummary = form.querySelector('#mm-review-summary');
  const rows = [...form.querySelectorAll('[data-mm-attendance-row]')];
  let currentStep = 0;
  const scanned = () => {
    const number = code.value.trim();
    return date.value && date.checkValidity() && code.checkValidity() &&
      (number.length === 5 || file.files.length > 0);
  };
const crew = () => {
        let present = 0;
        let absent = 0;
        let unselected = 0;
        let regular = 0;
        let overtime = 0;

        let valid = rows.length > 0;

        for (const row of rows) {
            const status = row.querySelector('[data-mm-status]');
            const normal = row.querySelector('[data-mm-regular]');
            const extra = row.querySelector('[data-mm-overtime]');

            const r = Number(normal.value);
            const o = Number(extra.value);

            if (!status.value) {
                unselected++;
                valid = false;
            }
            else if (status.value === 'present') {
                present++;
                regular += 8;
                overtime += o;

                if (r !== 8) {
                    valid = false;
                }
            }
            else if (status.value === 'absent') {
                absent++;

                if (r !== 0 || o !== 0) {
                    valid = false;
                }
            }
            else {
                valid = false;
            }

            if (
                extra.value === '' ||
                !extra.checkValidity() ||
                !Number.isFinite(o) ||
                o < 0 ||
                o > 16 ||
                (o * 2) % 1 !== 0
            ) {
                valid = false;
            }
        }

        return {
            present,
            absent,
            unselected,
            regular,
            overtime,
            valid
        };
    };
    const updateSummary = () => {
        const totals = crew();

        if (crewSummary) {
            crewSummary.textContent =
                totals.present + ' working days · ' +
                totals.absent + ' absent · ' +
                totals.unselected + ' unselected · ' +
                totals.overtime + 'h overtime';
        }

        if (reviewSummary) {
            reviewSummary.replaceChildren();

            const items = [
                [
                    'Group',
                    document.querySelector('.mm-group-header h2')
                        ?.textContent?.trim() || 'Current group'
                ],
                [
                    'Work date',
                    date?.value || 'Not selected'
                ],
                [
                    'Permit number',
                    code?.value?.trim() || 'Not entered'
                ],
                [
                    'Permit photo',
                    file?.files?.length ? 'Attached' : 'Not attached'
                ],
                ['Workplace',form.querySelector('[name="workplace"]')?.value.trim() || '—'],
                [
                    'Company',
                    company?.value || 'Cytech'
                ],
                [
                    'Report goes to',
                    engineer?.value
                        ? engineer.selectedOptions[0]?.textContent?.trim()
                        : 'Cytech · no approval needed'
                ],
                [
                    'Present workers',
                    String(totals.present)
                ],
                [
                    'Absent workers',
                    String(totals.absent)
                ],
                [
                    'Total working days',
                    String(totals.present)
                ],
                [
                    'Overtime',
                    totals.overtime + 'h'
                ]
            ];

            for (const [label, value] of items) {
                const tile = document.createElement('div');

                const title = document.createElement('small');
                title.textContent = label;

                const detail = document.createElement('b');
                detail.textContent = value;

                tile.append(title, detail);
                reviewSummary.append(tile);
            }
        }

        return totals;
    };

  const updateGates = () => {
    if (firstNext) firstNext.disabled = !scanned();
    const totals = updateSummary();
    finalButton.disabled = !(currentStep === 2 && scanned() && totals.valid && reviewer?.checked);
  };
  const go = step => {
    currentStep = Math.min(2, Math.max(0, step));
    form.dataset.mmCurrentStep = String(currentStep);
    steps.forEach((section, index) => { section.hidden = index !== currentStep; });
    progress.forEach((item, index) => {
      item.classList.toggle('is-current', index === currentStep);
      item.classList.toggle('is-complete', index < currentStep);
      if (index === currentStep) item.setAttribute('aria-current', 'step');
      else item.removeAttribute('aria-current');
    });
    updateGates();
    dialog.scrollTop = 0;
    steps[currentStep]?.querySelector('legend')?.setAttribute('tabindex', '-1');
    steps[currentStep]?.querySelector('legend')?.focus({preventScroll: true});
  };

  // Keep an absent worker's numeric field in the POST: the backend requires
    for (const row of rows) {
        const status = row.querySelector('[data-mm-status]');
        const regular = row.querySelector('[data-mm-regular]');
        const overtime = row.querySelector('[data-mm-overtime]');
        const day = row.querySelector('[data-mm-day]');

        const sync = (changedStatus = false) => {
            const present = status.value === 'present';

            regular.value = present ? '8' : '0';

            if (day) {
                day.value = present ? '1 day' : status.value ? '0 days' : '—';
            }

            overtime.readOnly = !present;

            if (!present || changedStatus) {
                overtime.value = '0';
            }

            row.classList.toggle(
                'is-absent',
                status.value === 'absent'
            );

            reviewer.checked = false;

            updateGates();
        };

        status.addEventListener('change', () => sync(true));

        overtime.addEventListener('input', () => {
            reviewer.checked = false;
            updateGates();
        });

        sync();
    }
  form.querySelector('[name="workplace"]')?.addEventListener('input',()=>{reviewer.checked=false;updateGates();});
  date?.addEventListener('change', () => { reviewer.checked = false; updateGates(); });

  for(const select of [company,engineer])select?.addEventListener('change',()=>{reviewer.checked=false;updateGates();});

  reviewer?.addEventListener('change', updateGates);
    code?.addEventListener('input', () => {
        reviewer.checked = false;
        updateGates();
    });

    file?.addEventListener('change', () => {
        const preview = form.querySelector('#mm-photo-preview');

        if (preview) {
            if (preview.dataset.objectUrl) {
                URL.revokeObjectURL(preview.dataset.objectUrl);
                delete preview.dataset.objectUrl;
            }

            if (file.files?.length) {
                const url = URL.createObjectURL(file.files[0]);

                preview.src = url;
                preview.dataset.objectUrl = url;
                preview.hidden = false;
            } else {
                preview.removeAttribute('src');
                preview.hidden = true;
            }
        }

        reviewer.checked = false;
        updateGates();
    });
  form.addEventListener('click', event => {
    const next = event.target.closest('[data-mm-wizard-next]');
    const back = event.target.closest('[data-mm-wizard-back]');
    if (back) { go(currentStep - 1); return; }
    if (!next) return;
    if (currentStep === 0) {
      if (!scanned()) { updateGates(); return; }
      go(1);
      return;
    }
    if (currentStep === 1) {
      const totals = crew();
      if (!totals.valid) {
        const invalid = rows.flatMap(row=>[...row.querySelectorAll('select,input[type="number"]')])
          .find(input => !input?.checkValidity() || input?.value === '');
        invalid?.reportValidity();
        invalid?.focus();
        return;
      }
      go(2);
    }
  });

  const open = () => {
    // Opening starts from the first step, but preserves a valid draft.
    if (typeof dialog.showModal === 'function') dialog.showModal();
    else dialog.setAttribute('open', '');
    go(0);
  };
  const close = () => {
    if (typeof dialog.close === 'function') dialog.close();
    else dialog.removeAttribute('open');
  };
  document.querySelectorAll('[data-mm-open-attendance]').forEach(button =>
    button.addEventListener('click', open));
  dialog.querySelectorAll('[data-mm-close-attendance]').forEach(button =>
    button.addEventListener('click', close));
  dialog.addEventListener('click', event => { if (event.target === dialog) close(); });
  dialog.addEventListener('close', () => document.querySelector('[data-mm-open-attendance]')?.focus());

  form.addEventListener('submit', event => {
    if (currentStep !== 2 || !scanned() || !crew().valid || !reviewer.checked) {
      event.preventDefault();
      updateGates();
      return;
    }
    finalButton.disabled = true;
    finalButton.textContent = 'Publishing attendance…';
  });
  updateGates();
})();

