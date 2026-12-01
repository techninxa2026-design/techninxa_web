(() => {
  'use strict';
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
  function reset(){
    scannedFile=null;code.value='';confirm.checked=false;confirm.disabled=true;
    publish.disabled=true;publish.textContent='Verify Work Permit to publish';
    output.textContent='No verified permit number yet';
    output.className='';
  }
  file.addEventListener('change',async()=>{
    reset();preview.hidden=true;preview.removeAttribute('src');
    const f=file.files?.[0];
    if(!f)return;
    const url=URL.createObjectURL(f);
    const img=new Image();
    try {
      await new Promise((resolve,reject)=>{img.onload=resolve;img.onerror=reject;img.src=url;});
      const min=Math.min(img.naturalWidth,img.naturalHeight);
      const max=Math.max(img.naturalWidth,img.naturalHeight);
      if(min<750||max<1000) {
        output.textContent='Photo resolution is too low. Retake the entire page in good light.';
        output.className='mm-red-text';return;
      }
      preview.src=url;preview.hidden=false;scannedFile=f;
      output.textContent='Preview the full document and tap Scan & verify code.';
    }catch {
      output.textContent='Cannot decode this image. Choose a valid JPG, PNG or WEBP.';
      output.className='mm-red-text';
    }finally {
      if(preview.hidden)URL.revokeObjectURL(url);
    }
  });
  scanButton.addEventListener('click',async()=>{
    if(!scannedFile)return;
    reset();scanButton.disabled=true;output.textContent='Reading full page and validating the PTW number…';
    try{
      const data=new FormData();
      data.append('groupId',form.elements.namedItem('groupId').value);
      data.append('permit',scannedFile,scannedFile.name);
      data.append('__RequestVerificationToken',form.querySelector('[name="__RequestVerificationToken"]').value);
      const response=await fetch('/manpower/attendance/scan',{
        method:'POST',body:data,credentials:'same-origin',headers:{'Accept':'application/json'}
      });
      const value=await response.json();
      if(!response.ok)throw new Error(value.error || 'Unable to verify permit.');
      if(!/^[0-9]{5}$/.test(value.code))throw new Error('The detected code was not a valid 5-digit permit number.');
      code.value=value.code;
      confirm.disabled=false;
      output.textContent='Detected Work Permit: '+value.code+' — visually confirm this number matches the photo.';
      output.className='mm-approved';
    }catch(error){
      output.textContent=error?.message||'Photo recognition failed. Try another clear image.';
      output.className='mm-red-text';
    }finally{scanButton.disabled=false;}
  });
  confirm.addEventListener('change',()=>{
    publish.disabled=!(confirm.checked&&/^[0-9]{5}$/.test(code.value)&&scannedFile===file.files?.[0]);
    publish.textContent=publish.disabled?'Verify Work Permit to publish':'Publish official attendance notice';
  });
  form.addEventListener('submit',event=>{
    if(publish.disabled){event.preventDefault();return;}
    publish.disabled=true;publish.textContent='Saving verified attendance…';
  });
})();
