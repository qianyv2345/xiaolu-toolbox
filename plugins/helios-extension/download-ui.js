(function(root){
  'use strict';
  function mount(container,{call,openPanel}={}){
    const doc=container.ownerDocument,el=(tag,text,cls)=>{const e=doc.createElement(tag);if(text)e.textContent=text;if(cls)e.className=cls;return e;};
    const title=el('h3','视频下载'),project=el('div','','status'),state=el('div','正在读取状态…','status');state.setAttribute('role','status');
    const actions=el('div','','bar'),buttons={};
    for(const [id,label]of [['connect','连接工具箱'],['toggle','开启监测'],['existing','补下载本集已有视频'],['refresh','刷新状态']]){const b=el('button',label,id==='connect'?'primary':'');buttons[id]=b;actions.append(b);}
    container.append(title,project,actions,state,el('p','保存目录、下载任务和达芬奇同步在工具箱的 Helios 页面管理。','muted'));
    if(openPanel){const b=el('button','打开功能面板');b.onclick=openPanel;container.append(b);}
    let enabled=false,busy=false;
    async function refresh(){
      const data=await call({type:'status'});enabled=!!data.enabled;
      const active=data.activeProject||'',bound=data.project||'';
      project.textContent='当前项目ID：'+(active||'请打开项目网页')+'\n共用绑定ID：'+(bound||'尚未连接工具箱');
      if(active&&bound&&active!==bound)project.textContent+='\n当前网页与下载绑定不同，请连接当前项目后再执行引用或下载。';
      const d=data.desktop||{};
      buttons.connect.disabled=!!data.pendingPair;buttons.connect.textContent=data.pendingPair?'等待工具箱确认…':'连接工具箱';
      buttons.toggle.textContent=enabled?'暂停监测':'开启监测';buttons.toggle.disabled=!!bound&&active!==bound;
      buttons.existing.disabled=!enabled||!active||active!==bound||!!data.pendingPair;
      state.textContent=data.pendingPair?'请在工具箱窗口中允许连接。':(enabled?'网页监测已开启':'网页监测已暂停')+'\n'+(d.error?'工具箱：'+d.error:'工具箱：'+(d.enabled?'接收已启用':'接收已暂停')+'\n保存目录：'+(d.root||'未设置')+'\n排队 '+(d.queued||0)+' · 完成 '+(d.completed||0)+' · 失败 '+(d.failed||0))+(data.lastScan?'\n上次检查：'+new Date(data.lastScan).toLocaleTimeString(): '')+(data.last?'\n'+data.last:'')+(data.lastError?'\n'+data.lastError:'');
    }
    async function run(action){if(busy)return;busy=true;try{await action();await refresh();}catch(e){state.textContent=e.message;}finally{busy=false;}}
    buttons.connect.onclick=()=>run(()=>call({type:'connect'}));buttons.toggle.onclick=()=>run(()=>call({type:'toggle',enabled:!enabled}));buttons.existing.onclick=()=>run(()=>call({type:'existing'}));buttons.refresh.onclick=()=>run(async()=>{});
    refresh().catch(e=>{state.textContent=e.message;});
    return {refresh:()=>run(async()=>{})};
  }
  root.XiaoluHeliosDownloadUI={mount};
})(typeof window!=='undefined'?window:globalThis);
