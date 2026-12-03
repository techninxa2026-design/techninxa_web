(()=>{
  const search=document.querySelector('[data-worker-rate-search]');
  const role=document.querySelector('[data-worker-rate-role-filter]');
  const status=document.querySelector('[data-worker-rate-status-filter]');
  const rows=[...document.querySelectorAll('[data-worker-rate-row]')];
  const count=document.querySelector('[data-worker-rate-count]');
  const empty=document.querySelector('[data-worker-rate-no-results]');
  if(!rows.length)return;
  const filter=()=>{
    const term=(search?.value||'').trim().toLocaleLowerCase();
    const selectedRole=role?.value||'all';
    const selectedStatus=status?.value||'all';
    let visible=0;
    for(const row of rows){
      const matches=(!term||row.dataset.workerRateSearch.includes(term))&&
        (selectedRole==='all'||row.dataset.workerRateRole===selectedRole)&&
        (selectedStatus==='all'||row.dataset.workerRateActive===selectedStatus);
      row.hidden=!matches;
      if(matches)visible++;
    }
    if(count)count.textContent=String(visible);
    if(empty)empty.hidden=visible!==0;
  };
  search?.addEventListener('input',filter);
  role?.addEventListener('change',filter);
  status?.addEventListener('change',filter);
})();
