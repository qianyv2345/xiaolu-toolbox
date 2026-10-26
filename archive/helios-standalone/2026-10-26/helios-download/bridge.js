(() => {
  'use strict';
  const channel='xiaolu-helios-download-v1';let pending=false;
  function post(type,payload){window.postMessage({channel,direction:'extension',type,payload},location.origin);}
  async function config(){try{post('config',await chrome.runtime.sendMessage({type:'config'}));}catch{}}
  window.addEventListener('message',async event=>{
    if(event.source!==window||event.origin!==location.origin||event.data?.channel!==channel||event.data.direction!=='page')return;
    if(event.data.type==='ready'){await config();return;}
    if(event.data.type==='error'){try{await chrome.runtime.sendMessage({type:'error',error:event.data.payload?.message});}catch{}return;}
    if(event.data.type!=='scan'||pending)return;
    pending=true;
    try{post('result',await chrome.runtime.sendMessage({type:'scan',payload:event.data.payload}));}catch(e){post('result',{ok:false,error:e.message});}finally{pending=false;}
  });
  chrome.runtime.onMessage.addListener(message=>{if(message.type==='existing')post('existing',{});});
  chrome.storage.onChanged.addListener((changes,area)=>{if(area==='local'&&(changes.enabled||changes.project))config();});
  config();setInterval(config,10000);
})();
