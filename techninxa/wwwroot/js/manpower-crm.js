/* Cytech Manpower CRM interactions.
   Progressive enhancement: native links/forms remain available without JS.
   Server-side group permissions and Work Permit verification stay authoritative. */
(() => {
  'use strict';
  const recordFilters = document.querySelector('details.mm-ar-filters');
  if (recordFilters) {
    const smallScreen = window.matchMedia('(max-width: 820px)');
    recordFilters.open = !smallScreen.matches;
    smallScreen.addEventListener('change', event => { recordFilters.open = !event.matches; });
  }

  const deleteReport = document.getElementById('mm-delete-report');
  if (deleteReport) {
    const deleteForm = deleteReport.querySelector('form');
    const confirmDelete = deleteForm.querySelector('[name="confirmation"]');
    const cancelDelete = deleteForm.querySelector('button[type="button"]');
    const label = deleteReport.querySelector('#mm-delete-label');
    for (const button of document.querySelectorAll('[data-mm-delete-report]')) {
      button.addEventListener('click', () => {
        label.textContent = button.dataset.reportLabel;
        deleteForm.action = button.dataset.mmDeleteReport;
        confirmDelete.value = button.value;
        deleteReport.showModal();
      });
    }
    cancelDelete.addEventListener('click', () => deleteReport.close());
    deleteForm.addEventListener('submit', event => {
      if (event.submitter !== confirmDelete || deleteForm.dataset.pending) {
        event.preventDefault();
        return;
      }
      // Keep the submitter enabled so the matching report ID is posted.
      deleteForm.dataset.pending = 'true';
      confirmDelete.textContent = 'Deleting…';
      confirmDelete.setAttribute('aria-disabled', 'true');
      cancelDelete.disabled = true;
    });
    deleteReport.addEventListener('cancel', event => {
      if (deleteForm.dataset.pending) event.preventDefault();
    });
    window.addEventListener('pageshow', event => {
      if (event.persisted && deleteForm.dataset.pending) window.location.reload();
    });
  }

  for (const filters of document.querySelectorAll('[data-mm-report-filter]')) {
    const start = filters.elements.namedItem('fromDate');
    const end = filters.elements.namedItem('toDate');
    const output = filters.querySelector('[data-mm-export-status]');
    const constrain = () => {
      end.min = start.value;
      output.textContent = '';
    };
    filters.addEventListener('input', constrain);
    constrain();
    filters.addEventListener('submit', async event => {
      const button = event.submitter;
      if ((end.value && !start.value) || !end.checkValidity()) {
        event.preventDefault();
        (!start.value ? start : end).reportValidity();
        return;
      }
      if (button?.value !== 'csv') return;
      event.preventDefault();
      const params = new URLSearchParams(new FormData(filters));
      const period = start.value + (end.value && end.value !== start.value ? '_to_' + end.value : '');
      button.disabled = true;
      output.textContent = 'Preparing report…';
      try {
        const response = await fetch(button.formAction + '?' + params, {cache:'no-store'});
        if (response.status === 404) {
          output.textContent = 'No current reports for this selection. Try another work date or filter.';
          return;
        }
        if (!response.ok || !response.headers.get('content-type')?.includes('text/csv')) throw Error();
        const href = URL.createObjectURL(await response.blob());
        const download = document.createElement('a');
        download.href = href;
        download.download = 'Cytech_Attendance_' + period + '.csv';
        document.body.append(download);
        download.click();
        download.remove();
        setTimeout(() => URL.revokeObjectURL(href), 30000);
        output.textContent = 'Download started.';
      } catch {
        output.textContent = 'Unable to download. Check your connection and sign in again if needed.';
      } finally { button.disabled = false; }
    });
  }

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

  // A supervisor can request approval while the admin is already on Overview.
  const requests = document.getElementById('mm-late-requests');
  if (requests) {
    let busy = false;
    const ids = root => Array.from(root.querySelectorAll('[data-mm-request]'), row => row.dataset.mmRequest).join(',');
    const refreshRequests = async () => {
      if (busy || document.hidden || requests.contains(document.activeElement)) return;
      busy = true;
      try {
        const response = await fetch('/manpower/attendance/late-requests', {cache:'no-store'});
        if (!response.ok || response.redirected) return;
        const next = new DOMParser().parseFromString(await response.text(), 'text/html');
        if (ids(requests) !== ids(next) && !requests.contains(document.activeElement))
          requests.replaceChildren(...next.body.children);
      } catch {
        // Keep existing actionable rows when the connection drops.
      } finally { busy = false; }
    };
    setInterval(refreshRequests, 20000);
    document.addEventListener('visibilitychange', refreshRequests);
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
  const message = form.querySelector('#mm-permit-status');
  const removePhoto = form.querySelector('[data-mm-remove-photo]');
  const preview = form.querySelector('#mm-photo-preview');
  let currentStep = 0;
  let pendingScan = null;
  let detected = '';
  let typed = '';
  let previewUrl = '';
  const dayError = form.querySelector('#mm-attendance-date-message');
  const submitError = form.querySelector('#mm-attendance-submit-message');
  const latePanel = form.querySelector('#mm-late-panel');
  const lateAction = latePanel.querySelector('[data-mm-late-action]');
  let publishing = false, checkingDay = null, duplicateDay = false, blocked = true;
  let dayTimer;
  const showDuplicate = alreadyPublished => {
    duplicateDay = alreadyPublished;
    dayError.hidden = !alreadyPublished;
    dayError.textContent = alreadyPublished
      ? 'Attendance has already been published for this group and team on ' + date.value + '. Choose another work date.'
      : '';
    date.setAttribute('aria-invalid', String(alreadyPublished));
  };
  const scanned = () => !publishing && !checkingDay && !duplicateDay && !blocked && !pendingScan && date.value && date.checkValidity() &&
    /^[0-9]{5}$/.test(code.value) && (!file.files.length || detected === code.value);
  const crew = () => {
    let present = 0, overtime = 0, valid = rows.length > 0;
    for (const row of rows) {
      if (!row.querySelector('[data-mm-status]').checked) continue;
      present++;
      const extra = row.querySelector('[data-mm-overtime]');
      const hours = Number(extra.value);
      if (!extra.checkValidity() || !Number.isFinite(hours) || hours < 0 || hours > 16 || hours*2 % 1 !== 0) valid = false;
      else overtime += hours;
    }
    return {present, absent:rows.length-present, overtime, valid};
    };
    const updateSummary = () => {
        const totals = crew();
        if (crewSummary) {
            crewSummary.textContent = totals.present + ' present · ' + totals.absent +
              ' absent · ' + totals.overtime + 'h overtime';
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

  for (const row of rows) {
    const status = row.querySelector('[data-mm-status]');
    const overtime = row.querySelector('[data-mm-overtime]');
    const sync = () => {
      const present = status.checked;
      row.classList.toggle('is-absent', !present);
      row.querySelector('[data-mm-state]').textContent = present ? 'Present' : 'Absent';
      row.querySelector('[data-mm-day]').textContent = present ? '1 day' : '0 days';
      overtime.disabled = !present;
      if (!present) overtime.value = '0';
      reviewer.checked = false;
    };
    status.addEventListener('change', () => { sync(); updateGates(); });
    overtime.addEventListener('input', () => { reviewer.checked = false; updateGates(); });
    sync();
  }
  form.querySelector('[name="workplace"]')?.addEventListener('input',()=>{reviewer.checked=false;updateGates();});
  function showGate(status) {
    const messages = {
      locked: ['Publishing locked', 'Ask an admin to unlock this team and date. Your entries will stay here.', 'Request approval'],
      pending: ['Waiting for admin approval', 'We’ll check automatically. Your entries will stay here.', 'Check status'],
      declined: ['Request declined', 'Check the team and work date before asking again.', 'Request again'],
      approved: ['Approved for this work date', 'You can publish once for this team.', ''],
      unavailable: ['Unable to check this date', 'Check your connection and the work date, then retry.', 'Retry']
    };
    const copy = messages[status];
    blocked = !['open','approved'].includes(status);
    showDuplicate(status === 'published');
    latePanel.dataset.status = status;
    latePanel.hidden = !copy;
    if (copy) {
      latePanel.querySelector('[data-mm-late-title]').textContent = copy[0];
      latePanel.querySelector('[data-mm-late-hint]').textContent = copy[1];
      lateAction.textContent = copy[2];
      lateAction.hidden = !copy[2];
      lateAction.classList.toggle('secondary', status === 'pending');
    }
    if (blocked && currentStep !== 0) go(0);
  }
  const checkDay = async (ask = false) => {
    if (publishing || !dialog.open) return;
    clearTimeout(dayTimer);
    checkingDay?.abort();
    checkingDay = null;
    reviewer.checked = false;
    submitError.hidden = true;
    showDuplicate(false);
    blocked = true;
    if (!date.value || !date.checkValidity()) { latePanel.hidden = true; updateGates(); return; }
    const request = new AbortController();
    checkingDay = request;
    lateAction.disabled = true;
    if (ask) lateAction.textContent = 'Sending…';
    updateGates();
    const params = new URLSearchParams({workDate:date.value,groupId:form.elements.namedItem('groupId').value});
    const team = form.elements.namedItem('teamId')?.value;
    if (team) params.set('teamId', team);
    try {
      const options = {cache:'no-store',signal:request.signal};
      if (ask) {
        params.set('__RequestVerificationToken', form.elements.namedItem('__RequestVerificationToken').value);
        options.method = 'POST';
        options.body = params;
      }
      const result = await fetch(ask ? '/manpower/attendance/late-requests'
        : '/manpower/attendance/published?' + params, options);
      if (!result.ok || result.redirected) throw new Error('Check failed');
      const data = await result.json();
      if (checkingDay !== request) return;
      const status = data.published ? 'published' : data.status;
      showGate(status || 'unavailable');
      const delay = status === 'pending' ? 15 : data.recheckAfterSeconds;
      if (delay > 0) dayTimer = setTimeout(() => checkDay(), delay * 1000);
    } catch {
      if (checkingDay === request) showGate('unavailable');
    } finally {
      if (checkingDay === request) {
        checkingDay = null;
        lateAction.disabled = false;
        updateGates();
      }
    }
  };
  lateAction.addEventListener('click', () => checkDay(['locked','declined'].includes(latePanel.dataset.status)));
  date.addEventListener('change', () => { latePanel.hidden = true; checkDay(); });
  dialog.addEventListener('close', () => {
    clearTimeout(dayTimer);
    checkingDay?.abort();
    checkingDay = null;
  });

  for(const select of [company,engineer])select?.addEventListener('change',()=>{reviewer.checked=false;updateGates();});

  reviewer?.addEventListener('change', updateGates);
  code.addEventListener('input', () => {
    if (!file.files.length) typed = code.value;
    reviewer.checked = false;
    updateGates();
  });
  const updatePhoto = async () => {
    pendingScan?.abort();
    pendingScan = null;
    reviewer.checked = false;
    detected = '';
    const photo = file.files[0];
    if (previewUrl) URL.revokeObjectURL(previewUrl);
    previewUrl = '';
    preview.removeAttribute('src');
    preview.hidden = true;
    removePhoto.hidden = !photo;
    code.readOnly = !!photo;
    code.value = photo ? '' : typed;
    message.className = '';
    if (!photo) {
      message.textContent = 'Enter five digits or choose a clear photo to scan.';
      updateGates();
      return;
    }
    const request = new AbortController();
    pendingScan = request;
    message.textContent = 'Reading the permit number…';
    updateGates();
    try {
      if (photo.size > 20*1024*1024 || !photo.size) throw Error('Choose a photo up to 20 MB.');
      previewUrl = URL.createObjectURL(photo);
      preview.src = previewUrl;
      preview.hidden = false;
      const body = new FormData();
      for (const name of ['groupId','teamId','__RequestVerificationToken']) {
        const input = form.elements.namedItem(name);
        if (input?.value) body.append(name, input.value);
      }
      body.append('permit', photo);
      const response = await fetch('/manpower/attendance/scan', {
        method:'POST',body,signal:request.signal,credentials:'same-origin',headers:{Accept:'application/json'}
      });
      const data = await response.json().catch(() => null);
      if (pendingScan !== request) return;
      if (!response.ok || !data?.valid || !/^[0-9]{5}$/.test(data.code)) {
        throw Error(data?.error || 'The number could not be read.');
      }
      detected = code.value = data.code;
      message.textContent = 'Permit ' + detected + ' detected. Check it against the photo.';
      message.className = 'mm-approved';
    } catch (error) {
      if (pendingScan !== request) return;
      message.textContent = (error instanceof TypeError ? 'Scan unavailable.' : error.message) +
        ' Replace the photo or remove it to type the number.';
      message.className = 'mm-red-text';
    } finally {
      if (pendingScan === request) { pendingScan = null; updateGates(); }
    }
  };
  file.addEventListener('change', updatePhoto);
  removePhoto.addEventListener('click', () => { file.value = ''; updatePhoto(); code.focus(); });
  if (file.files.length) updatePhoto();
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
          .find(input => !input.checkValidity());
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
    checkDay();
  };
  const close = () => {
    if (publishing) return;
    if (typeof dialog.close === 'function') dialog.close();
    else dialog.removeAttribute('open');
  };
  document.querySelectorAll('[data-mm-open-attendance]').forEach(button =>
    button.addEventListener('click', open));
  dialog.querySelectorAll('[data-mm-close-attendance]').forEach(button =>
    button.addEventListener('click', close));
  dialog.addEventListener('click', event => { if (event.target === dialog) close(); });
  dialog.addEventListener('close', () => document.querySelector('[data-mm-open-attendance]')?.focus());

  dialog.addEventListener('cancel', event => { if (publishing) event.preventDefault(); });
  form.addEventListener('submit', async event => {
    event.preventDefault();
    if (publishing || currentStep !== 2 || !scanned() || !crew().valid || !reviewer.checked) {
      updateGates();
      return;
    }
    const body = new FormData(form);
    const label = finalButton.textContent;
    publishing = true;
    submitError.hidden = true;
    steps[2].disabled = true;
    finalButton.textContent = 'Publishing attendance…';
    try {
      const result = await fetch(form.action, {
        method:'POST',body,headers:{'X-Requested-With':'XMLHttpRequest'}
      });
      if (result.redirected) { location.assign(result.url); return; }
      if (result.status === 423) {
        reviewer.checked = false;
        showGate('locked');
        date.focus();
        return;
      }
      if (result.status === 409) {
        reviewer.checked = false;
        showDuplicate(true);
        go(0);
        date.focus();
        return;
      }
      if (result.ok) {
        const data = await result.json();
        if (data.redirect) {
          // The team URL can already point at the attendance tab. A fragment-only
          // navigation would leave the old form open and the saved report missing.
          history.replaceState(null, '', data.redirect);
          location.reload();
          return;
        }
      }
      const plain = result.headers.get('content-type')?.includes('text/plain');
      submitError.textContent = plain && result.status < 500 ? await result.text()
        : 'Unable to publish attendance. Check your details and try again.';
      submitError.hidden = false;
    } catch {
      submitError.textContent = 'Could not confirm publication. Check the attendance list before trying again.';
      submitError.hidden = false;
    } finally {
      publishing = false;
      steps[2].disabled = false;
      finalButton.textContent = label;
      updateGates();
    }
  });
  updateGates();
})();

