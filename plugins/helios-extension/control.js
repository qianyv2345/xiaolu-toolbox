(() => {
  'use strict';
  const host=document.getElementById('xiaolu-table-reference'),shadow=host?.shadowRoot;if(!shadow||shadow.getElementById('extension-tabs'))return;
  const doc=document,body=shadow.getElementById('panel-body'),panel=shadow.getElementById('panel');
  host.dataset.extensionName='Helios 功能扩展';panel.setAttribute('aria-label','Helios 功能扩展');shadow.getElementById('close').setAttribute('aria-label','收起Helios 功能扩展');shadow.getElementById('open').setAttribute('aria-label',panel.hidden?'打开Helios 功能扩展':'收起Helios 功能扩展悬浮球');
  shadow.querySelector('h2').textContent='Helios 功能扩展';shadow.querySelector('.version').textContent='1.0.2';shadow.querySelector('.brand-subtitle').textContent='素材引用 · 分镜复制 · 视频下载';
  const references=doc.createElement('div');references.id='reference-view';while(body.firstChild)references.append(body.firstChild);body.append(references);
  const download=doc.createElement('div');download.id='download-view';download.hidden=true;body.append(download);
  const tabs=doc.createElement('div');tabs.id='extension-tabs';tabs.className='bar';tabs.setAttribute('role','tablist');tabs.style.cssText='flex:none;padding:10px 20px;border-bottom:1px solid var(--line);background:#fffafb';
  const ref=doc.createElement('button'),down=doc.createElement('button');ref.textContent='素材引用';down.textContent='视频下载';tabs.append(ref,down);panel.insertBefore(tabs,body);
  ref.setAttribute('role','tab');down.setAttribute('role','tab');
  function view(which){const showing=which==='reference';references.hidden=!showing;download.hidden=showing;ref.classList.toggle('primary',showing);down.classList.toggle('primary',!showing);ref.setAttribute('aria-selected',String(showing));down.setAttribute('aria-selected',String(!showing));body.scrollTop=0;if(!showing)ui.refresh();}
  async function call(message){const result=await chrome.runtime.sendMessage(message);if(!result?.ok)throw Error(result?.error||'扩展未响应，请重新加载');return result;}
  const ui=window.XiaoluHeliosDownloadUI.mount(download,{call});ref.onclick=()=>view('reference');down.onclick=()=>view('download');view('reference');
  chrome.runtime.onMessage.addListener(message=>{if(message.type==='open-panel'&&panel.hidden)shadow.getElementById('open').click();});
  chrome.storage.onChanged.addListener((changes,area)=>{if(area==='local'&&(changes.project||changes.enabled||changes.pendingPair)&&!panel.hidden&&!download.hidden)ui.refresh();});
  setInterval(()=>{if(!panel.hidden&&!download.hidden&&document.visibilityState!=='hidden')ui.refresh();},5000);
})();
