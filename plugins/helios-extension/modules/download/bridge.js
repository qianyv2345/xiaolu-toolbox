(() => {
  'use strict';
  const channel='xiaolu-helios-download-v1';let pending=false;const snapshots=new Map();
  function post(type,payload){window.postMessage({channel,direction:'extension',type,payload},location.origin);}
  async function config(){try{post('config',await chrome.runtime.sendMessage({type:'config'}));}catch{}}
  window.addEventListener('message',async event=>{
    if(event.source!==window||event.origin!==location.origin||event.data?.channel!==channel||event.data.direction!=='page')return;
    if(event.data.type==='ready'){await config();return;}
    if(event.data.type==='error'){try{await chrome.runtime.sendMessage({type:'error',error:event.data.payload?.message});}catch{}return;}
    if(event.data.type!=='scan')return;
    const incoming=event.data.payload,prior=snapshots.get(incoming.chapter);
    snapshots.set(incoming.chapter,{...incoming,includeExisting:!!incoming.includeExisting||!!prior?.includeExisting});
    if(pending)return;pending=true;
    try{
      while(snapshots.size){
        const [chapter,payload]=snapshots.entries().next().value;snapshots.delete(chapter);
        try{post('result',{...await chrome.runtime.sendMessage({type:'scan',payload}),includeExisting:payload.includeExisting,chapter});}
        catch(e){post('result',{ok:false,error:e.message});}
      }
    }finally{pending=false;}

  });
  chrome.runtime.onMessage.addListener(message=>{if(message.type==='existing')post('existing',{});});
  chrome.storage.onChanged.addListener((changes,area)=>{if(area==='local'&&(changes.enabled||changes.project))config();});
  config();setInterval(config,10000);
})();
