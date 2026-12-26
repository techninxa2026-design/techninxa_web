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
      const target=form.elements.namedItem('requiredWorkerCount');
      if(target){
        target.placeholder=count ? String(count) : 'Select workers below';
        target.setCustomValidity(Number(target.value)>count?'Select more workers or reduce the target.':'');
      }
      const valid=selection&&form.checkValidity();
      if(output)output.textContent=!selection?'Select at least one Team worker.':
        target?.validationMessage||end?.validationMessage||file?.validationMessage||count+' selected';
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
      }else if(submit){submit.disabled=true;submit.textContent='Publishing…';}
    });
    validate();
  }
})();
