(() => {
  'use strict';
  const dialog=document.getElementById('mm-appeal-dialog');
  const open=()=>{if(!dialog)return;dialog.showModal();dialog.querySelector('select[name=groupId]')?.focus();};
  const close=()=>dialog?.close();
  document.querySelectorAll('[data-mm-open-appeal]').forEach(b=>b.addEventListener('click',open));
  document.querySelectorAll('[data-mm-close-appeal]').forEach(b=>b.addEventListener('click',close));
  dialog?.addEventListener('click',e=>{if(e.target===dialog)close();});
  const reason=dialog?.querySelector('select[name=category]');
  const explanation=dialog?.querySelector('textarea[name=explanation]');
  const syncReason=()=>{
    if(!explanation)return;
    explanation.required=reason?.value==='other';
    explanation.minLength=explanation.required?5:0;
  };
  reason?.addEventListener('change',syncReason);syncReason();
  document.querySelectorAll('[data-mm-confirm-action]').forEach(button=>{
    button.addEventListener('click',event=>{
      if(!window.confirm(button.dataset.mmConfirmAction||'Confirm this action?'))event.preventDefault();
    });
  });
  const team=document.querySelector('[data-mm-notice-team]');
  const picker=team?.closest('form')?.querySelector('.mm-notice-members');
  if(!team||!picker)return;
  const all=[...picker.querySelectorAll('input[name=members]')];
  const status=picker.querySelector('[data-mm-picker-count]');
  const search=picker.querySelector('[data-mm-picker-search]');
  const apply=()=>{
    let total=0;let selected=0;
    const q=search?.value.trim().toLocaleLowerCase()||'';
    for(const input of all){
      const eligible=Boolean(team.value&&input.dataset.mmWorkerTeams?.split(',').includes(team.value));
      input.disabled=!eligible;
      if(!eligible)input.checked=false;
      const row=input.closest('.mm-picker-option');
      row.hidden=!eligible||(q.length>0&&!row.textContent.toLocaleLowerCase().includes(q));
      const permanent=row.querySelector('input[name=permanentMembers]');
      if(permanent){
        permanent.disabled=!eligible||!input.checked;
        if(permanent.disabled)permanent.checked=false;
      }
      if(eligible){total++;if(input.checked)selected++;}
    }
    if(status)status.textContent=selected+' selected · '+total+' eligible for chosen team';
    picker.querySelector('[data-mm-picker-feedback]').textContent=team.value?
      (total? 'Select available workers for this team. Booked workers will be blocked by the server.':
        'This team has no active workers. Assign a team member first.') :
      'Choose the responsible team to see eligible workers.';
  };
  team.addEventListener('change',apply);
  // The shared worker search runs first; reapply the team filter afterwards.
  search?.addEventListener('input',apply);
  picker.addEventListener('change',e=>{if(e.target.matches('input[name=members]'))apply();});
  apply();
})();
