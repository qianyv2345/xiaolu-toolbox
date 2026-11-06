'use strict';
const base='http://127.0.0.1:18797';
async function desktop(path,body,anonymous=false){
  // Chromium omits Origin on extension GET requests, even with host permission.
  // POST keeps status checks subject to the same origin + token checks as scans.
  if(path==='/status'&&body===undefined)body={};
  const {token}=await chrome.storage.local.get('token');
  if(!anonymous&&!token)throw Error('点击“连接工具箱”，然后在工具箱允许连接');
  let response;
  try{response=await fetch(base+path,{method:body===undefined?'GET':'POST',headers:{...anonymous?{}:{'X-Xiaolu-Token':token},'Content-Type':'application/json'},body:body===undefined?undefined:JSON.stringify(body),signal:AbortSignal.timeout(8000)});}catch{throw Error('无法连接工具箱，请退出旧版并打开 v6.4.1 或更新版本');}
  const data=await response.json();if(!response.ok||!data.ok)throw Error(data.error==='接口不存在'?(path==='/status'?'请从托盘退出旧工具箱，再打开 v6.4.21 或更新版本':anonymous?'工具箱版本过旧，请更新到 v6.4.1':data.error):data.error||'工具箱连接失败');return data;
}
let pairingTask;
function monitorPair(){
  if(pairingTask)return pairingTask;
  pairingTask=(async()=>{
    try{
      while(true){
        const {pendingPair}=await chrome.storage.local.get('pendingPair');if(!pendingPair)return;
        if(Date.now()>pendingPair.expires)throw Error('连接确认超时，请重新点击连接工具箱');
        const result=await desktop('/pair/poll',{challenge:pendingPair.challenge},true);
        if(result.state==='approved'){
          if(result.referenceOnly){await chrome.storage.local.set({token:result.token,pendingPair:null,last:'顺场表备份已连接工具箱',lastError:''});return;}
          const prior=await chrome.storage.local.get('project');
          await chrome.storage.local.set({token:result.token,project:result.project,enabled:true,pendingPair:null,...prior.project!==result.project?{watched:{}}:{},last:'已连接工具箱，自动下载接收已启用',lastError:''});return;
        }
        if(result.state==='denied'||result.state==='expired')throw Error(result.error||'工具箱未允许连接，请重新点击连接');
        await new Promise(resolve=>setTimeout(resolve,1000));
      }
    }catch(error){await chrome.storage.local.set({pendingPair:null,lastError:error.message});}
  })().finally(()=>{pairingTask=null;});return pairingTask;
}
const projectOf=url=>{if(typeof XiaoluHeliosProject!=='undefined')return XiaoluHeliosProject.fromURL(url);try{const u=new URL(url);return u.origin==='https://helios-web.crazytalkai.com'?u.pathname.match(/^\/projects\/([\w-]+)\/?$/)?.[1]:null;}catch{return null;}};
async function handle(message,sender){
  if(sender.id!==chrome.runtime.id)throw Error('来源无效');
  if(sender.tab){
    const project=projectOf(sender.tab.url);if(!project)throw Error('请打开项目工作台');
    if(message.type==='reference-load'||message.type==='reference-chunk'||message.type==='reference-save'){
      if(message.payload?.project&&message.payload.project!==project)throw Error('顺场表项目与当前网页不一致');
      const routes={'reference-load':'/reference/load','reference-chunk':'/reference/chunk','reference-save':'/reference/save'};
      const payload=message.payload||{};
      return desktop(routes[message.type],{project,...message.type==='reference-chunk'?{revision:payload.revision,offset:payload.offset}:message.type==='reference-save'?{version:payload.version,state:payload.state,name:String(payload.name||'').slice(0,200)}:{}});
    }
    const config=await chrome.storage.local.get(['enabled','project','watched']);
    if(message.type==='config')return {ok:true,enabled:!!config.enabled&&config.project===project,project:config.project,watched:config.watched||{}};
    if(message.type==='error'){await chrome.storage.local.set({lastError:String(message.error||'网页监测失败').slice(0,300)});return {ok:true};}
    if(message.type==='scan'){
      if(!config.enabled||config.project!==project)throw Error('自动监测未启用或项目未绑定');
      const source=message.payload;
      if(source.namingVersion!==2)throw Error('请刷新 Helios 网页，以启用提示词编号识别');
      if(!Number.isSafeInteger(source.chapter)||source.chapter<=0||!Number.isSafeInteger(source.episode)||source.episode<0||!Array.isArray(source.clips)||source.clips.length>2000)throw Error('剧集信息异常');
      const status=await desktop('/status');
      if(status.namingVersion!==2)throw Error('提示词编号需要工具箱 v6.4.10 或更新版本，请退出旧版再打开新版');
      const body={namingVersion:2,project,chapter:source.chapter,episode:source.episode,includeExisting:source.includeExisting===true,clips:source.clips.map(c=>({id:c.id,order:c.order,status:c.status,shotNumber:String(c.shotNumber||'').slice(0,32),numberError:c.numberError?'编号格式错误，请写 提示词编号：59-03':'',url:c.url||''}))};
      const result=await desktop('/scan',body);
      const watched={...config.watched,[source.chapter]:source.episode};
      await chrome.storage.local.set({watched,last:`第${source.episode}集：新增下载 ${result.accepted} 个，编号问题跳过 ${result.skipped||0} 个`,lastScan:Date.now(),lastError:''});return result;
    }
    if(!['status','connect','reference-connect','toggle','existing','open-panel'].includes(message.type))throw Error('不支持的页面消息');
  }
  if(sender.id!==chrome.runtime.id)throw Error('来源无效');
  if(message.type==='status'){
    const config=await chrome.storage.local.get(['enabled','project','last','lastError','lastScan','pendingPair']);
    if(config.pendingPair)monitorPair();
    let status;try{status=await desktop('/status');}catch(e){status={error:e.message};}
    const tab=sender.tab||(await chrome.tabs.query({active:true,currentWindow:true}))[0];
    return {ok:true,...config,activeProject:projectOf(tab?.url)||'',desktop:status};
  }
  if(message.type==='connect'||message.type==='reference-connect'){
    const tab=sender.tab||(await chrome.tabs.query({active:true,currentWindow:true}))[0];const project=projectOf(tab?.url);if(!project)throw Error('请先打开 Helios 项目网页');
    const previous=await chrome.storage.local.get('pendingPair');
    if(previous.pendingPair&&previous.pendingPair.expires>Date.now()){monitorPair();return {ok:true,pending:true};}
    const challenge=Array.from(crypto.getRandomValues(new Uint8Array(32)),b=>b.toString(16).padStart(2,'0')).join('');
    await desktop(message.type==='reference-connect'?'/reference/pair/start':'/pair/start',{project,challenge},true);
    await chrome.storage.local.set({pendingPair:{challenge,project,expires:Date.now()+120000},last:'请在工具箱弹出的窗口点击“允许连接”',lastError:''});
    monitorPair();return {ok:true,pending:true};
  }
  if(message.type==='toggle'){if(sender.tab&&message.enabled){const saved=await chrome.storage.local.get('project');if(saved.project!==projectOf(sender.tab.url))throw Error('请先连接当前项目');}await chrome.storage.local.set({enabled:!!message.enabled});return {ok:true};}
  if(message.type==='open-panel'){const tab=sender.tab||(await chrome.tabs.query({active:true,currentWindow:true}))[0];if(!projectOf(tab?.url))throw Error('请先打开Helios项目网页');await chrome.tabs.sendMessage(tab.id,{type:'open-panel'});return {ok:true};}
  if(message.type==='existing'){
    const tab=sender.tab||(await chrome.tabs.query({active:true,currentWindow:true}))[0];if(!projectOf(tab?.url))throw Error('请先打开 Helios 分镜工作台');
    const config=await chrome.storage.local.get(['enabled','project']);if(!config.enabled||config.project!==projectOf(tab.url))throw Error('请先连接当前项目并开启监测');
    await chrome.tabs.sendMessage(tab.id,{type:'existing'});return {ok:true};
  }
  throw Error('不支持的操作');
}
chrome.runtime.onMessage.addListener((message,sender,respond)=>{
  handle(message,sender).then(respond).catch(async error=>{await chrome.storage.local.set({lastError:error.message});respond({ok:false,error:error.message});});return true;
});
