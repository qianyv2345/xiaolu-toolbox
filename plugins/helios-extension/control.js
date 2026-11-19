(() => {
  'use strict';
  const host=document.getElementById('xiaolu-table-reference'),shadow=host?.shadowRoot;if(!shadow||shadow.getElementById('extension-tabs'))return;
  const doc=document,body=shadow.getElementById('panel-body'),panel=shadow.getElementById('panel');
  host.dataset.extensionName='Helios 功能扩展';panel.setAttribute('aria-label','Helios 功能扩展');shadow.getElementById('close').setAttribute('aria-label','收起Helios 功能扩展');shadow.getElementById('open').setAttribute('aria-label',panel.hidden?'打开Helios 功能扩展':'收起Helios 功能扩展悬浮球');
  shadow.querySelector('h2').textContent='Helios 功能扩展';shadow.querySelector('.version').textContent=chrome.runtime.getManifest().version;shadow.querySelector('.brand-subtitle').textContent='素材引用 · 素材上传 · 分镜复制 · 视频下载 · 资产导出';
  const motionStyle=doc.createElement('style');motionStyle.textContent=`
    button{transition:background .16s,border-color .16s,box-shadow .18s,color .16s,opacity .16s,transform .16s cubic-bezier(.22,1,.36,1)}
    button:not(:disabled):not(.dragging):hover{transform:translateY(-1px)}button:not(:disabled):not(.dragging):active{transform:translateY(0) scale(.98)}
    .orb.dragging{transform:none!important;transition:none!important}input[type=checkbox]{transition:background .14s,border-color .14s,box-shadow .14s}
    #extension-tabs button{position:relative}.asset-export-row{transition:background .16s;border-radius:8px}.asset-export-row:hover{background:#fff6f9}
    @media(prefers-reduced-motion:reduce){*,*::before,*::after{animation:none!important;transition:none!important}button:hover,button:active{transform:none!important}}
  `;shadow.append(motionStyle);
  const references=doc.createElement('div');references.id='reference-view';while(body.firstChild)references.append(body.firstChild);body.append(references);
  const download=doc.createElement('div');download.id='download-view';download.hidden=true;body.append(download);
  const assets=doc.createElement('div');assets.id='assets-view';assets.hidden=true;body.append(assets);
  const material=doc.createElement('div');material.id='material-view';material.hidden=true;body.append(material);
  const tabs=doc.createElement('div');tabs.id='extension-tabs';tabs.className='bar';tabs.setAttribute('role','tablist');tabs.style.cssText='flex:none;padding:10px 20px;border-bottom:1px solid var(--line);background:#fffafb';
  const ref=doc.createElement('button'),down=doc.createElement('button'),asset=doc.createElement('button'),upload=doc.createElement('button');ref.textContent='素材引用';down.textContent='视频下载';asset.textContent='资产导出';upload.textContent='素材上传';tabs.append(ref,upload,down,asset);panel.insertBefore(tabs,body);
  ref.setAttribute('role','tab');down.setAttribute('role','tab');
  asset.setAttribute('role','tab');
  upload.setAttribute('role','tab');
  let currentView='';
  function view(which){if(which===currentView)return;currentView=which;for(const [name,node,button]of [['reference',references,ref],['material',material,upload],['download',download,down],['assets',assets,asset]]){const showing=which===name;node.hidden=!showing;button.classList.toggle('primary',showing);button.setAttribute('aria-selected',String(showing));if(showing)window.XiaoluMotion.enter(node,{duration:190,distance:7});}body.scrollTop=0;if(which==='download')ui.refresh();}
  async function call(message){const result=await chrome.runtime.sendMessage(message);if(!result?.ok)throw Error(result?.error||'扩展未响应，请重新加载');return result;}
  const ui=window.XiaoluHeliosDownloadUI.mount(download,{call});ref.onclick=()=>view('reference');down.onclick=()=>view('download');view('reference');
  window.XiaoluHeliosAssetsUI.mount(assets);asset.onclick=()=>view('assets');
  window.XiaoluHeliosMaterialUI.mount(material);upload.onclick=()=>view('material');
  chrome.runtime.onMessage.addListener(message=>{if(message.type==='open-panel'&&shadow.getElementById('open').getAttribute('aria-expanded')!=='true')shadow.getElementById('open').click();});
  chrome.storage.onChanged.addListener((changes,area)=>{if(area==='local'&&(changes.project||changes.enabled||changes.pendingPair)&&!panel.hidden&&!download.hidden)ui.refresh();});
  setInterval(()=>{if(!panel.hidden&&!download.hidden&&document.visibilityState!=='hidden')ui.refresh();},5000);
})();
