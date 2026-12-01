(() => {
  'use strict';
  // Server-backed group conversation: fetch newly persisted events without
  // refreshing the current chat page or disturbing an unfinished form.
  const stream=document.getElementById('mm-chat-list');
  if(stream&&stream.dataset.groupId){
    const ids=new Set([...stream.querySelectorAll('[data-event-id]')].map(n=>n.dataset.eventId));
    let fetching=false;
    async function updateConversation(){
      if(fetching||document.hidden)return;
      fetching=true;
      try{
        const response=await fetch('/manpower/groups/'+encodeURIComponent(stream.dataset.groupId)+'/events',
          {credentials:'same-origin',headers:{Accept:'application/json'}});
        if(!response.ok)return;
        const entries=await response.json();
        for(const e of entries){
          if(ids.has(e.id))continue;
          ids.add(e.id);
          const article=document.createElement('article');
          article.dataset.eventId=e.id;
          article.className='mm-chat-item'+(e.kind==='attendance'?' mm-notice-item':
            e.kind==='complaint'?' mm-complaint-item':'');
          const heading=document.createElement('div');heading.className='mm-row';
          const name=document.createElement('b');name.textContent=e.author||'Cytech';
          const when=document.createElement('small');
          when.textContent=new Date(e.createdAtUtc).toLocaleString()+' · '+e.kind;
          heading.append(name,when);
          const body=document.createElement('p');body.textContent=e.text;
          article.append(heading,body);
          if(e.kind==='attendance'){
            const link=document.createElement('a');
            link.href='#mm-attendance';link.textContent='View official attendance notice ↓';
            article.append(link);
          }
          stream.append(article);
        }
        if(entries.length&&stream.scrollHeight-stream.scrollTop-stream.clientHeight<250){
          stream.scrollTop=stream.scrollHeight;
        }
      }catch(err){console.debug('Group refresh unavailable',err);}
      finally{fetching=false;}
    }
    window.cytechRefreshConversation=updateConversation;
    setInterval(updateConversation,12000);
  }
  const form=document.getElementById('mm-attendance-form');
  if (!form)return;
  const file=document.getElementById('mm-permit-file');
  const scanButton=document.getElementById('mm-scan-button');
  const output=document.getElementById('mm-ocr-result');
  const preview=document.getElementById('mm-photo-preview');
  const confirm=document.getElementById('mm-confirm-checkbox');
  const code=document.getElementById('mm-confirmed-code');
  const publish=document.getElementById('mm-publish-button');
  let scannedFile=null;
  let scanGeneration=0;
  scanButton.disabled=true;
  function reset(){
    scannedFile=null;code.value='';confirm.checked=false;confirm.disabled=true;
    publish.disabled=true;publish.textContent='Verify Work Permit to publish';
    output.textContent='No verified permit number yet';
    output.className='';
  }
  file.addEventListener('change',async()=>{
    ++scanGeneration;
    reset();
    scanButton.disabled=true;preview.hidden=true;preview.removeAttribute('src');
    const f=file.files?.[0];
    if(!f)return;
    const url=URL.createObjectURL(f);
    const img=new Image();
    try {
      await new Promise((resolve,reject)=>{img.onload=resolve;img.onerror=reject;img.src=url;});
      if(file.files?.[0]!==f)return; // An earlier image load must not replace a newer selection.
      const min=Math.min(img.naturalWidth,img.naturalHeight);
      const max=Math.max(img.naturalWidth,img.naturalHeight);
      if(min<750||max<1000) {
        output.textContent='Photo resolution is too low. Retake the entire page in good light.';
        output.className='mm-red-text';return;
      }
      preview.src=url;preview.hidden=false;scannedFile=f;
      scanButton.disabled=false;
      output.textContent='Preview the full document and tap Scan & verify code.';
    }catch {
      output.textContent='Cannot decode this image. Choose a valid JPG, PNG or WEBP.';
      output.className='mm-red-text';
    }finally {
      if(preview.hidden)URL.revokeObjectURL(url);
    }
  });
  scanButton.addEventListener('click',async()=>{
    const selectedFile=scannedFile;
    if(!selectedFile || file.files?.[0]!==selectedFile)return;
    const generation=++scanGeneration;
    // Clear previous confirmation, but retain the selected file for uploading.
    reset();
    scannedFile=selectedFile;
    scanButton.disabled=true;
    output.textContent='Reading full page and validating the PTW number…';
    try{
      const data=new FormData();
      data.append('groupId',form.elements.namedItem('groupId').value);
      data.append('permit',selectedFile,selectedFile.name);
      data.append('__RequestVerificationToken',form.querySelector('[name="__RequestVerificationToken"]').value);
      const response=await fetch('/manpower/attendance/scan',{
        method:'POST',body:data,credentials:'same-origin',headers:{'Accept':'application/json'}
      });
      const value=await response.json();
      if(generation!==scanGeneration||file.files?.[0]!==selectedFile)return;
      if(!response.ok)throw new Error(value.error || 'Unable to verify permit.');
      if(!/^[0-9]{5}$/.test(value.code))throw new Error('The detected code was not a valid 5-digit permit number.');
      code.value=value.code;
      confirm.disabled=false;
      output.textContent='Detected Work Permit: '+value.code+' — visually confirm this number matches the photo.';
      output.className='mm-approved';
    }catch(error){
      if(generation!==scanGeneration)return;
      output.textContent=error?.message||'Photo recognition failed. Try another clear image.';
      output.className='mm-red-text';
    }finally{if(generation===scanGeneration)scanButton.disabled=false;}
  });
  confirm.addEventListener('change',()=>{
    // The guided editor also requires crew review and final confirmation.
    // Do not enable Publish from the Work Permit step alone.
    const review=form.querySelector('#mm-review-confirm');
    const finalStep=form.dataset.mmCurrentStep==='2';
    publish.disabled=!(finalStep&&review?.checked&&confirm.checked&&
      /^[0-9]{5}$/.test(code.value)&&scannedFile===file.files?.[0]);
    publish.textContent='Publish verified attendance';
  });
  form.addEventListener('submit',event=>{
    if(publish.disabled){event.preventDefault();return;}
    publish.disabled=true;publish.textContent='Saving verified attendance…';
  });
})();
