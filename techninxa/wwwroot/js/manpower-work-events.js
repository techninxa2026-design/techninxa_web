/* Work Event creation is validated client-side for clarity; SQL/API remains
 * authoritative. This enhances the current Team tab without page reloads. */
(() => {
  'use strict';
  for(const form of document.querySelectorAll('[data-mm-workevent-form]')){
    const start=form.querySelector('[name="startDate"]');
    const end=form.querySelector('[name="endDate"]');
    const workers=[...form.querySelectorAll('[name="memberIds"]')];
    const file=form.querySelector('[data-mm-document]');
    const output=form.querySelector('.mm-work-event-feedback');
    const submit=form.querySelector('button[type="submit"]');
    const details=form.closest('details');
    const summary=details.querySelector('summary');
    const field=name=>form.elements.namedItem(name);
    const target=field('requiredWorkerCount');
    const cancel=form.querySelector('[data-mm-cancel-edit]');
    const documentHint=form.querySelector('[data-mm-existing-document]');
    const help=form.querySelector('#mm-work-event-date-hint');
    const initial={action:form.action,heading:summary.textContent,submit:submit.textContent,help:help.textContent};
    let editing=null;
    let dirty=false;
    form.addEventListener('input',()=>{dirty=true;});
    const validate=()=>{
      const startDate=start?.value;
      const endDate=end?.value;
      if(end) {
        end.min=startDate||'';
        end.setCustomValidity(startDate&&endDate&&endDate<startDate
          ? 'Ending date must be on or after the starting date.' : '');
      }
      if(file){
        const f=file.files?.[0];
        const accepted=/\.(pdf|docx?|txt|png|jpe?g)$/i;
        file.setCustomValidity(f&&(f.size>5*1024*1024||!accepted.test(f.name))
          ? 'Document must be PDF, Word, TXT, JPG or PNG, maximum 5 MB.' : '');
      }
      const count=workers.filter(worker=>worker.checked).length;
      const selection=count>0;
      const valid=selection&&form.checkValidity();
      const issue=target.validationMessage||end.validationMessage||file.validationMessage;
      output.classList.toggle('is-error',Boolean(issue));
      output.textContent=issue || (!selection?'Select at least one team worker.':
        count+' assigned · '+(target.value?'Target '+target.value:editing?'Target unchanged':'Target '+count+' by default'));
      if(submit)submit.disabled=!valid;
      return valid;
    };
    for(const input of form.querySelectorAll('input')){
      input?.addEventListener('change',validate);
      input?.addEventListener('input',validate);
    }
    form.addEventListener('submit',event=>{
      if(!validate()){
        event.preventDefault();
        (workers.find(w=>!w.checked) || start)?.focus();
      }else if(submit){submit.disabled=true;submit.textContent=editing?'Saving…':'Publishing…';}
    });
    const showForm=button=>{
      if(dirty&&!window.confirm('Discard your unsaved work event changes?'))return;
      const previous=editing;
      editing=button;
      dirty=false;
      form.reset();
      cancel.hidden=!button;
      const data=button?.dataset;
      form.action=button?'/manpower/groups/work-events/'+data.mmEditEvent+'/edit':initial.action;
      summary.textContent=button?'Edit work event':initial.heading;
      submit.textContent=button?'Save changes & notify team':initial.submit;
      help.textContent=button?'Adjust the target and crew separately. Leave the target blank to keep it unchanged. Reaching the target completes the event.':initial.help;
      documentHint.hidden=!data?.document;
      documentHint.textContent=data?.document?'Keeping '+data.document+' unless you choose a replacement.':'';
      if(button){
        field('title').value=data.title;
        start.value=data.start;
        end.value=data.end||'';
        target.value=data.target||'';
        field('version').value=data.version;
        const assigned=new Set(data.members.split(','));
        for(const worker of workers)worker.checked=assigned.has(worker.value);
      }
      details.open=Boolean(button);
      validate();
      if(button){
        details.scrollIntoView({block:'start'});
        field('title').focus({preventScroll:true});
      }else previous?.focus();
    };
    for(const button of form.closest('.mm-work-event-panel').querySelectorAll('[data-mm-edit-event]')){
      button.addEventListener('click',()=>showForm(button));
    }
    cancel.addEventListener('click',()=>showForm(null));
    validate();
  }
})();
