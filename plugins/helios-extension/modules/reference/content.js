(() => {
  'use strict';
  if(document.getElementById('xiaolu-table-reference'))return;
  const core=window.XiaoluRefCore,fileApi=window.XiaoluRefFile,channel='xiaolu-table-reference-v1';
  if(typeof core?.detect!=='function'||typeof fileApi?.readXLSX!=='function')throw Error('表格引用组件未完整加载，请重新加载扩展并刷新网页');
  const logoUrl=/* XIAOLU_LOGO */'logo.png';
  const demo=location.hostname==='127.0.0.1'?window.XiaoluRefDemo:null;
  let source=null,mappings=[],data=null,current=null,plan=[],selected=new Map(),targets=new Set(),running=false,preview=null,boundProject='',confirmed=null,nameMap={},planScene="";
  let remembered={scopes:{},clips:{},views:{}},saveQueue=Promise.resolve(),refreshing=false,planMode='',lastFresh=0;
  let refreshFinished=Promise.resolve();
  let mappingDirty=false,libraryNeedsReload=false;
  const selecting=()=>!!shadow.querySelector('.xl-select-button[aria-expanded="true"]');
  const pending=new Map();
  const localStorageApi=typeof chrome!=='undefined'&&chrome.storage?.local?chrome.storage.local:{get:async k=>({[k]:JSON.parse(localStorage.getItem('xiaolu-ref-demo:'+k)||'null')}),set:async v=>{for(const [k,value]of Object.entries(v))localStorage.setItem('xiaolu-ref-demo:'+k,JSON.stringify(value));}};
  function rpc(operation,payload){
    if(demo)return Promise.resolve().then(()=>demo[operation](payload));
    return new Promise((resolve,reject)=>{
      const id=crypto.randomUUID(),timer=setTimeout(()=>{pending.delete(id);reject(Error('网页响应超时，请刷新网页再试'));},operation==='apply'?300000:12000);
      pending.set(id,{resolve,reject,timer});window.postMessage({channel,direction:'panel',id,operation,payload},location.origin);
    });
  }
  window.addEventListener('message',e=>{if(e.source!==window||e.origin!==location.origin||e.data?.channel!==channel||e.data.direction!=='page')return;const p=pending.get(e.data.id);if(!p)return;clearTimeout(p.timer);pending.delete(e.data.id);e.data.ok?p.resolve(e.data.data):p.reject(Error(e.data.error||'操作失败'));});
  const host=document.createElement('div');host.id='xiaolu-table-reference';document.documentElement.append(host);const shadow=host.attachShadow({mode:'open'});
  shadow.innerHTML=`<style>
  :host{all:initial;font:13px/1.65 'Microsoft YaHei UI','Microsoft YaHei',sans-serif;color:#33252b;--accent:#fc6c85;--line:#efdee5;--muted:#907a84;--surface:#fff8fa}*{box-sizing:border-box}button,input,select{font:inherit;color:inherit}button{cursor:pointer;border:1px solid var(--line);border-radius:10px;background:#fff;padding:8px 13px;transition:background .15s,border-color .15s,box-shadow .15s}button:hover{background:#fff0f4;border-color:#f5b4c3}button:disabled{cursor:default;opacity:.45}button:focus-visible,input:focus-visible,select:focus-visible,summary:focus-visible{outline:2px solid #fc6c8580;outline-offset:2px}.primary{background:var(--accent);color:#fff;border-color:var(--accent);box-shadow:0 3px 9px #fc6c8526}.primary:hover{background:#ee5d79;border-color:#ee5d79}input,select{border:1px solid var(--line);border-radius:9px;background:#fff;padding:7px 9px;max-width:100%}input[type=checkbox]{appearance:none;-webkit-appearance:none;border:1px solid #d8bdc9;border-radius:5px;background:#fff;display:inline-grid;place-content:center;padding:0;cursor:pointer;accent-color:var(--accent);flex:0 0 auto;width:16px;height:16px;margin:0 6px 0 0;vertical-align:-2px}input[type=checkbox]:checked{background:#fc6c85;border-color:#fc6c85}input[type=checkbox]:checked:after{content:"";width:4px;height:8px;border:solid #fff;border-width:0 2px 2px 0;transform:rotate(45deg);margin-top:-2px}input[type=checkbox]:disabled{opacity:.45;cursor:default}.orb{position:fixed;right:24px;bottom:24px;width:56px;height:56px;border-radius:50%;padding:0;border:2px solid #fff;overflow:hidden;z-index:2147483002;box-shadow:0 0 0 1px #fc6c8570,0 6px 24px #60364c26;background:#fff}.orb{touch-action:none;user-select:none;-webkit-user-select:none;cursor:grab}.orb.dragging{cursor:grabbing;transition:none}.orb img{display:block;width:100%;height:100%;object-fit:cover;pointer-events:none}.orb:hover{border-color:#fff;box-shadow:0 0 0 3px #fc6c8560,0 8px 28px #60364c35}.orb[aria-expanded=true]{box-shadow:0 0 0 3px #fc6c8580,0 6px 24px #60364c26}.panel{position:fixed;right:24px;top:24px;bottom:96px;width:min(860px,calc(100vw - 48px));display:flex;flex-direction:column;overflow:hidden;z-index:2147483001;background:var(--surface);border:1px solid var(--line);border-radius:20px;box-shadow:0 12px 64px #35202e30}.panel-header{display:flex;align-items:center;justify-content:space-between;gap:12px;flex:none;padding:16px 20px;background:#fffafb;border-bottom:1px solid var(--line);z-index:2}.brand{display:flex;align-items:center;gap:11px;min-width:0}.brand img{width:40px;height:40px;border-radius:50%;object-fit:cover;border:1px solid #f3d9e3;flex:none}.brand-title{display:flex;align-items:center;gap:9px}h2{font-size:18px;line-height:1.4;margin:0;letter-spacing:.3px}.version{font-size:10px;background:#fde9ef;color:#b65c76;padding:2px 7px;border-radius:20px}.brand-subtitle{font-size:11px;color:var(--muted);margin-top:3px}.collapse{display:flex;align-items:center;gap:5px;flex:none;background:#fff;padding:7px 11px;border-radius:20px}.collapse svg{width:15px;height:15px}.panel-body{overflow:auto;overscroll-behavior:contain;min-height:0;padding:0 20px 22px;scrollbar-width:thin;scrollbar-color:#e8c9d5 transparent}.bar{display:flex;gap:9px;align-items:center;flex-wrap:wrap}.bar>label{display:inline-flex;align-items:center;gap:5px}.between{justify-content:space-between}h3{font-size:14px;margin:22px 0 10px;font-weight:600}.muted{color:var(--muted);font-size:11px}p.muted{line-height:1.8;margin:12px 0}.status{padding:11px 13px;background:#f9edf2;border:1px solid #f2dfe7;border-radius:12px;white-space:pre-wrap;margin:14px 0 10px;font-size:12px}.error{color:#b5395b;background:#fff0f2}.list{max-height:330px;overflow:auto;overscroll-behavior:contain;background:#fff;border:1px solid var(--line);border-radius:13px;padding:5px 13px;scrollbar-width:thin;scrollbar-color:#e8c9d5 transparent}.asset{display:grid;grid-template-columns:20px minmax(130px,1fr) minmax(190px,1.35fr);gap:10px;padding:14px 0;align-items:start}.asset+.asset{border-top:1px solid #f8edf1}.asset>input{margin-top:5px}.asset select{width:100%;margin-top:3px}.asset strong{font-size:13px}.asset input[type=search]{padding:6px 9px;font-size:12px}.asset label.muted{display:inline-flex;align-items:center;margin:5px 0}.tag{display:inline-block;font-size:10px;color:#b95b7a;background:#fff0f5;padding:1px 6px;border-radius:5px;margin:0 5px 4px 0}.clip{display:inline-flex;gap:3px;margin:7px 12px 7px 0;align-items:center;padding:4px 8px;border-radius:7px;background:#fff7fa}details{background:#fff;border:1px solid var(--line);border-radius:11px;padding:10px 12px;margin:10px 0}summary{cursor:pointer;color:#80606e;font-size:12px}label.map{display:inline-flex;flex-direction:column;gap:3px;min-width:135px;max-width:220px;margin:7px 9px 4px 0}.map span{font-size:11px;color:var(--muted)}code{font-family:Consolas,monospace}.confirm{border:1px solid #f6a8bb;border-radius:13px;background:#fff;padding:15px;margin-top:14px;white-space:pre-wrap;font-size:12px}ul{padding-left:22px}a{color:#a33968}#clear-selected,#clear-episode{color:#b65c76;background:#fff7f9}#forget-scene{font-size:11px;padding:5px 9px}#context{padding:2px 0 5px;overflow-wrap:anywhere}[hidden]{display:none!important}@media(max-width:600px){.panel{top:12px;right:12px;bottom:86px;width:calc(100vw - 24px);border-radius:16px}.panel-header{padding:12px 14px}.panel-body{padding:0 14px 18px}.asset{grid-template-columns:18px minmax(0,1fr)}.asset>div:last-child{grid-column:2}.orb{right:16px;bottom:16px;width:52px;height:52px}.brand-subtitle{font-size:10px}}@media(prefers-reduced-motion:reduce){*{transition:none!important}}
  </style><button class="orb" id="open" aria-label="打开表格引用" aria-expanded="false" aria-controls="panel"><img src="${logoUrl}" alt=""></button><section class="panel" id="panel" hidden aria-label="Helios 表格引用助手">
  <header class="panel-header"><div class="brand"><img src="${logoUrl}" alt="小鹿工具箱"><div><div class="brand-title"><h2>表格引用</h2><span class="version">0.3.1</span></div><div class="brand-subtitle">小鹿的妙妙工具箱 · 本地匹配</div></div></div><button class="collapse" id="close" aria-label="收起表格引用"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" aria-hidden="true"><path d="m6 9 6 6 6-6"/></svg>收起</button></header>
  <div class="panel-body" id="panel-body">
  <p class="muted">只按名称与集数／场次匹配已上传素材。Excel在本机解析；图片、备注、分配和定妆意见不参与匹配，不调用AI。</p>
  <div id="library-status" class="muted">工具箱备份尚未连接；表格仍可在插件直接导入。</div><div class="bar"><button id="import" class="primary">导入 Excel / CSV</button><input id="file" type="file" accept=".xlsx,.csv,.tsv" hidden><button id="sync-toolbox">同步工具箱</button><button id="restore-toolbox">恢复工具箱备份</button><button id="connect-toolbox">连接工具箱</button><button id="refresh">刷新本集素材</button><button id="export">导出解析规则</button></div>
  <div class="bar" style="margin-top:10px"><label><input type="checkbox" id="auto-refresh" checked> 自动刷新</label><span class="muted">每3秒检查页面数据，每15秒读取最新分镜；保留手动选择。</span></div>
  <div class="status" id="status" role="status">先导入表格，再刷新本集素材。</div><div id="context" class="muted"></div>
  <details id="mapping-details" hidden><summary>工作表与列对应</summary><div id="mapping"></div><button id="parse">按以上列重新解析</button></details>
  <details id="issues-box" hidden><summary id="issues-title"></summary><div id="issues" class="muted"></div></details>
  <div class="bar" style="margin-top:14px"><label>适用范围 <select id="scene"><option value="">整集候选</option></select></label><button id="preview">查看本集候选</button></div>
  <div class="bar" style="margin-top:10px"><label>分析提示词 <select id="prompt-clip"><option value="">选择分镜</option></select></label><button id="analyze" class="primary">分析这条提示词</button></div><p class="muted">本地按名称提取人物、场景和道具，再按表格筛选服装。一次分析一条分镜，并选中它作为添加目标；多套服装请先选场次。</p>
  <h3>① 选择需要的素材 <span id="count" class="muted"></span></h3>
  <div class="bar"><span id="memory-status" class="muted">选择自动记住；先指定场次可供同场次其他分镜复用。</span><button id="forget-scene">忘记当前范围选择</button></div>
  <div class="bar"><button id="select-auto">勾选唯一匹配项</button><button id="clear-assets">取消勾选</button></div><p class="muted">下拉优先显示同名素材，场景也列出相关名称；可搜索其他名称或展开全部同类。选择素材后自动勾选；手动对应按项目记住。文字里“不出现／画外”等提及也可能命中，请取消不需要的项。</p><div id="assets" class="list">暂无候选。</div>
  <h3>② 选择要添加引用的分镜</h3><div id="clips" class="list">请先刷新本集素材。</div>
  <div class="bar" style="margin-top:14px"><button id="review" class="primary">预览添加</button><span class="muted">追加并去重，保留站位图和已有引用。</span></div>
  <div class="bar" style="margin-top:12px"><button id="clear-selected">清空所选引用</button><button id="clear-episode">清空本集引用</button><button id="stop" disabled>停止任务</button></div><p class="muted">清空仅移除人物、场景、道具引用，并加入忽略名单；保留站位图和其他内容。确认后执行，停止会在当前分镜处理完后生效。</p>
  <div id="confirm" class="confirm" hidden><div id="confirmation"></div><div class="bar" style="margin-top:10px"><button id="apply" class="primary">确认添加引用</button><button id="cancel">返回修改</button></div></div>
  </div></section>`;
  const $=id=>shadow.getElementById(id);
  const sendDesktop=async(type,payload)=>{
    const result=await chrome.runtime.sendMessage({type,payload});
    if(!result?.ok)throw Error(result?.error||'工具箱连接失败');return result;
  };
  async function readSource(file,saved){
    if(!/\.(xlsx|csv|tsv)$/i.test(file.name))throw Error('请选择 XLSX、CSV 或 TSV 表格');
    const sheets=/\.xlsx$/i.test(file.name)?await fileApi.readXLSX(file):[{name:file.name,rows:fileApi.parseDelimited((await file.text()).replace(/^\ufeff/,''),/\.tsv$/i.test(file.name)?'\t':',')}];
    let mapped=sheets.map(core.detect);
    if(saved?.mappings){const signature=JSON.stringify(sheets.map(s=>({name:s.name,headers:s.rows[saved.mappings.find(m=>m.sheet===s.name)?.header||0]})));if(signature===saved.signature)mapped=JSON.parse(JSON.stringify(saved.mappings));}
    const compiled=core.compile(sheets,mapped);if(!compiled.rules.length)throw Error('工具箱表格没有解析到可用规则，请在插件导入并检查列对应');
    const signature=JSON.stringify(sheets.map(s=>({name:s.name,headers:s.rows[mapped.find(m=>m.sheet===s.name)?.header||0]})));
    return {file:file.name,data:compiled,source:{name:file.name,sheets},mapping:{signature,mappings:mapped}};
  }
  const library=!demo&&typeof chrome!=='undefined'&&chrome.runtime?.sendMessage&&window.XiaoluRefLibrary?window.XiaoluRefLibrary.create({local:localStorageApi,send:sendDesktop,parseSource:readSource,onStatus:message=>{$('library-status').textContent=message;}}):null;
  const storage=library?library.storage:localStorageApi;
  let libraryLast=0,libraryProject='',librarySyncing=false,libraryFlight=Promise.resolve();
  async function syncLibrary(next,{manual=false,force=false}={}){
    if(!force&&mappingDirty){if(manual)throw Error('列对应尚未保存，请先点击“按以上列重新解析”');return false;}
    if(!manual&&selecting())return false;
    if(!library){if(manual)throw Error('请在正式 Helios 网页中连接工具箱');return false;}
    if(librarySyncing){if(!manual)return false;await libraryFlight;}
    if(!manual&&libraryProject===next.project&&Date.now()-libraryLast<15000)return false;
    libraryLast=Date.now();libraryProject=next.project;
    let finish;librarySyncing=true;libraryFlight=new Promise(resolve=>{finish=resolve;});
    try{
      const result=await library.sync(next.project,next.projectName,force);
      await library.flush();
      libraryNeedsReload=libraryNeedsReload||result.changed;
      // Editing may have started while the backup request was in flight.
      if(!force&&(mappingDirty||selecting()))return false;
      const reload=libraryNeedsReload;
      if(reload){
        const key='xiaolu-ref-data:'+next.project,namesKey='xiaolu-ref-names:'+next.project,selectionsKey='xiaolu-ref-selections:'+next.project;
        const [tables,names,selections]=await Promise.all([storage.get(key),storage.get(namesKey),storage.get(selectionsKey)]);
        if(!force&&(mappingDirty||selecting()))return false;
        const table=tables[key];
        if(table?.boundProject===next.project){data=table.data;source=table.source||null;mappings=table.mapping?.mappings||[];boundProject=next.project;}
        else {data=null;source=null;mappings=[];boundProject='';}
        nameMap=names[namesKey]||{};
        remembered=selections[selectionsKey]||{scopes:{},clips:{},views:{}};
        mappingDirty=false;libraryNeedsReload=false;
        invalidate();selected.clear();plan=[];planMode='';renderMappings();renderIssues();$('assets').textContent='已读取工具箱备份，请选择分镜重新分析。';
      }
      return reload;
    }catch(e){$('library-status').textContent='工具箱备份未完成：'+e.message+'（本页缓存保留）';if(manual)throw e;return false;}
    finally{librarySyncing=false;finish();}
  }

  window.XiaoluSelectUI.install(shadow);
  function el(tag,value,cls){const n=document.createElement(tag);if(value!==undefined)n.textContent=value;if(cls)n.className=cls;return n;}
  function status(message,error=false){$('status').textContent=message;$('status').classList.toggle('error',error);}
  function invalidate(){confirmed=null;$('confirm').hidden=true;}
  function mappingChanged(){mappingDirty=true;data=null;plan=[];selected.clear();invalidate();$('assets').textContent='列对应已修改，请先重新解析。';status('列对应尚未保存，已暂停后台刷新覆盖。请点击“按以上列重新解析”。');}
  function busy(value){running=value;for(const button of ($('reference-view')||shadow).querySelectorAll('button'))if(!['open','close','stop'].includes(button.id))button.disabled=value;$('stop').disabled=!value;for(const input of ($('reference-view')||shadow).querySelectorAll('input,select'))input.disabled=value;}
  const typeNames={ignore:'忽略',continuity:'顺场表',character:'人物服装',location:'场景',item:'道具'};
  const fieldNames={name:'名称',outfit:'服装名称',scope:'适用集数／场次',episode:'集数',scene:'场次',main:'主场景／地点',sub:'次场景（可选）',characters:'出场人物',props:'道具（可选）'};
  function select(options,value,change){const n=el('select');for(const [v,label]of options){const o=el('option',label);o.value=v;n.append(o);}n.value=String(value);n.onchange=()=>change(n.value);return n;}
  function mapLabel(caption,input){const n=el('label',undefined,'map');n.append(el('span',caption),input);return n;}
  function renderMappings(){
    $('mapping').replaceChildren();$('mapping-details').hidden=!source;
    for(const m of mappings){
      const sheet=source.sheets.find(s=>s.name===m.sheet),box=el('details');box.open=m.type!=='ignore';box.append(el('summary',sheet.name+' · '+typeNames[m.type]));
      box.append(mapLabel('工作表用途',select(Object.entries(typeNames),m.type,v=>{m.type=v;mappingChanged();renderMappings();})));
      box.append(mapLabel('表头行',select(sheet.rows.slice(0,20).map((r,i)=>[i,'第'+(i+1)+'行：'+r.slice(0,4).join(' / ').slice(0,55)]),m.header,v=>{m.header=Number(v);mappingChanged();renderMappings();})));
      if(m.type!=='ignore'){
        const fields=m.type==='continuity'?['episode','scene','main','sub','characters','props']:m.type==='character'?['name','outfit','scope']:m.type==='location'?['name','sub','scope']:['name','scope'];
        const headers=sheet.rows[m.header]||[],options=[[-1,'不读取'],...headers.map((v,i)=>[i,String.fromCharCode(65+i)+'列 · '+(v||'空表头')])];
        for(const k of fields)box.append(mapLabel(fieldNames[k],select(options,m.columns[k]??-1,v=>{m.columns[k]=Number(v);mappingChanged();})));
        if(m.type!=='continuity')box.append(mapLabel('范围格式',select([['scene','场次：1-2 = 第1集第2场'],['episode','集数：1-2 = 第1至2集']],m.mode,v=>{m.mode=v;mappingChanged();})));
      }
      $('mapping').append(box);
    }
  }
  function renderIssues(){
    const issues=data?.issues||[];$('issues-box').hidden=!issues.length;$('issues-title').textContent=issues.length+' 行需要核对（未加入规则）';$('issues').replaceChildren();
    for(const i of issues.slice(0,100))$('issues').append(el('div',i.sheet+' 第'+i.row+'行：'+i.message));
    if(issues.length>100)$('issues').append(el('div','其余问题请导出解析规则查看。'));
  }
  function refreshScenes(){
    const old=$('scene').value;$('scene').replaceChildren();const first=el('option','整集候选');first.value='';$('scene').append(first);
    for(const s of (data?.scenes||[]).filter(s=>s.episode===current?.episode)){const o=el('option',s.scene);o.value=s.scene;$('scene').append(o);}
    if([...$('scene').options].some(o=>o.value===old))$('scene').value=old;
  }
  async function parse(){
    if(!source)throw Error('请先导入表格');data=core.compile(source.sheets,mappings);invalidate();selected.clear();plan=[];renderAssets();
    if(!data.rules.length)throw Error('没有解析到可用规则，请展开“工作表与列对应”检查列和范围格式');
    const signature=JSON.stringify(source.sheets.map(s=>({name:s.name,headers:s.rows[mappings.find(m=>m.sheet===s.name)?.header||0]})));
    await storage.set({'xiaolu-ref-column-mapping':{signature,mappings},...(current?{['xiaolu-ref-mapping:'+current.project]:{signature,mappings}}:{})});
    if(current){boundProject=current.project;await persist();}
    mappingDirty=false;libraryLast=0;
    refreshScenes();renderIssues();status('已解析 '+data.rules.length+' 条规则，'+data.issues.length+' 行待核对。'+(current?'已绑定当前项目。':'请刷新本集素材，确认表格所属项目。'));
  }
  async function persist(){if(current&&data){const key='xiaolu-ref-data:'+current.project,prior=(await storage.get(key))[key];await storage.set({[key]:{file:source?.name||prior?.file||'',data,boundProject:current.project,source,mapping:{mappings,signature:JSON.stringify(source?.sheets.map(s=>({name:s.name,headers:s.rows[mappings.find(m=>m.sheet===s.name)?.header||0]}))||[])},sourceRevision:prior?.sourceRevision||''}});$('library-status').textContent='已存本机缓存，等待工具箱备份';libraryLast=0;}}
  function scope(){return current?core.selectionScope({project:current.project,episode:current.episode,scene:planScene,clip:$('prompt-clip').value}):'';}
  function rememberWrite(){
    if(!current)return;const key='xiaolu-ref-selections:'+current.project,value=JSON.parse(JSON.stringify(remembered));
    saveQueue=saveQueue.catch(()=>{}).then(()=>storage.set({[key]:value}));
    saveQueue.catch(e=>status('选择保存失败：'+e.message,true));
  }
  function memoryStatus(message=''){$('memory-status').textContent=message||(planScene?'已按场次 '+planScene+' 自动记住选择':'未指定场次：仅记住当前分镜，其他分镜不套用');}
  function rememberRows(rows=plan){
    const key=scope();if(!key)return;
    remembered.scopes[key]||={};for(const p of rows)remembered.scopes[key][core.memoryRowKey(p)]={choice:p.choice||'',checked:selected.has(p.key)};
    rememberWrite();memoryStatus();
  }
  function restoreRows(){const r=core.restoreSelection(plan,current.catalog,remembered.scopes,scope(),selected);memoryStatus((r.restored?'已恢复 '+r.restored+' 项选择。':'')+(planScene?'按场次 '+planScene+' 记住':'未指定场次，仅记住本分镜')+(r.missing?'；'+r.missing+'项素材已失效，请重选':''));}
  const clipMemoryKey=id=>current.chapter+':'+id;
  function rememberView(){
    if(!current)return;const clip=$('prompt-clip').value,scene=$('scene').value;
    remembered.views[current.chapter]={clip,scene};if(clip)remembered.clips[clipMemoryKey(clip)]=scene;rememberWrite();
  }
  function setScene(value){
    if(value&&![...$('scene').options].some(o=>o.value===value)){const o=el('option',value);o.value=value;$('scene').append(o);}
    $('scene').value=value||'';
  }
  async function refresh({automatic=false,fresh=false}={}){
    if(refreshing){await refreshFinished;return false;}refreshing=true;let finish;refreshFinished=new Promise(resolve=>{finish=resolve;});
    try{
      await saveQueue.catch(()=>{});const next=await rpc('snapshot',{fresh});if(fresh)lastFresh=Date.now();
      if(automatic&&(mappingDirty||selecting()))return false;
      const old=current,delta=core.refreshDelta(old,next),oldClip=$('prompt-clip').value,oldScene=$('scene').value;
      const libraryChanged=await syncLibrary(next);
      if(automatic&&(mappingDirty||selecting()))return false;
      if(automatic&&!delta.changed&&!libraryChanged)return false;
      const sourceBefore=old?.clips.find(c=>String(c.id)===oldClip);
      if(delta.changed)invalidate();
      if(delta.context){selected.clear();targets.clear();plan=[];planMode='';planScene='';$('assets').textContent='请选择分镜分析提示词。';}
      if((boundProject&&boundProject!==next.project)||(old&&old.project!==next.project)){mappingDirty=false;data=null;source=null;mappings=[];boundProject='';renderMappings();renderIssues();}
      current=next;
      if(!old||old.project!==next.project){
        const nameKey='xiaolu-ref-names:'+next.project,selKey='xiaolu-ref-selections:'+next.project;
        const [namesSaved,selSaved]=await Promise.all([storage.get(nameKey),storage.get(selKey)]);
        nameMap=namesSaved[nameKey]||{};
        remembered=selSaved[selKey]||{scopes:{},clips:{},views:{}};
      }
      if(!data&&!mappingDirty){const key='xiaolu-ref-data:'+next.project,saved=(await storage.get(key))[key];if(!mappingDirty&&saved?.boundProject===next.project){data=saved.data;source=saved.source||null;mappings=saved.mapping?.mappings||[];boundProject=next.project;renderMappings();}}
      const view=remembered.views[next.chapter]||{},choice=delta.context?view.clip:oldClip;
      $('prompt-clip').replaceChildren(new Option('选择分镜',''));for(const c of next.clips){const o=el('option','#'+c.number+(c.prompt?'':'（暂无提示词）'));o.value=String(c.id);$('prompt-clip').append(o);}
      $('prompt-clip').value=choice||'';
      if(!$('prompt-clip').value)$('prompt-clip').value='';
      refreshScenes();setScene(delta.context?(remembered.clips[clipMemoryKey($('prompt-clip').value)]??view.scene??''):oldScene);
      for(const id of targets){const c=next.clips.find(c=>c.id===id);if(!c||['queued','generating','processing'].includes(c.status))targets.delete(id);}
      const sourceAfter=next.clips.find(c=>String(c.id)===$('prompt-clip').value);
      if(!delta.context&&planMode==='prompt'&&sourceAfter&&data&&sourceBefore?.prompt!==sourceAfter.prompt){if(sourceAfter.prompt.trim()){const inferred=core.analyzePrompt(data,next.catalog,next.episode,sourceAfter.prompt,'').scene;if(inferred)setScene(inferred);buildPromptPlan(sourceAfter);}else{plan=[];selected.clear();planMode='';renderAssets();}}
      if(!delta.context&&planMode==='prompt'&&!sourceAfter){plan=[];selected.clear();planMode='';renderAssets();}
      for(const p of plan)if(p.choice&&!next.catalog.some(c=>c.key===p.choice&&c.usable&&c.ref.type===p.type)){p.choice='';selected.delete(p.key);p.reason='素材已删除或不可用，请重新选择';}
      if(plan.length&&(!old||old.catalog?.length!==next.catalog.length||JSON.stringify(old.catalog)!==JSON.stringify(next.catalog)))renderAssets();
      $('context').textContent=(demo?'离线演示 · ':'')+next.projectName+' · 第'+next.episode+'集 · '+next.catalog.filter(c=>c.usable).length+' 项有图素材 · 项目ID：'+next.project;
      renderClips();renderIssues();
      if(!automatic||delta.changed)status(mappingDirty?'列对应尚未保存，当前设置已保留。请点击“按以上列重新解析”。':next.uncertain?'上一项保存结果待确认，请刷新网站后再操作':delta.changed&&!delta.context?'分镜数据已刷新，手动选择已保留；原确认预览已失效，请重新预览。':data?'本集素材已读取，已恢复本机记住的场次与分镜。':'本集素材已读取，请导入当前项目表格。');
      if(delta.context&&sourceAfter?.prompt.trim()&&data)buildPromptPlan(sourceAfter);
      return delta.changed;
    }finally{refreshing=false;finish();}
  }
  function renderClips(){
    $('clips').replaceChildren();for(const c of current?.clips||[]){const label=el('label',undefined,'clip'),input=el('input');input.type='checkbox';input.disabled=['queued','generating','processing'].includes(c.status)||current.uncertain;input.checked=targets.has(c.id);input.onchange=()=>{input.checked?targets.add(c.id):targets.delete(c.id);invalidate();};label.append(input,el('span','#'+c.number+(input.disabled?'（生成中或待确认）':'')));$('clips').append(label);}
  }
  async function showPlan(){
    if(!data)throw Error('请先导入并解析表格');if(!current)throw Error('请先刷新本集素材');
    if(!boundProject){boundProject=current.project;await persist();}
    if(boundProject!==current.project)throw Error('表格绑定项目不一致，请重新导入');
    invalidate();planMode='table';planScene=$('scene').value;plan=core.makePlan(data,current.catalog,current.episode,planScene).sort((a,b)=>Number(!!b.choice)-Number(!!a.choice));useNameMap();selected.clear();restoreRows();renderAssets();status('找到 '+plan.length+' 项本集候选。已恢复该范围记住的选择，请核对目标分镜后预览。');
  }
  const mapKey=p=>p.type+':'+core.norm(p.name)+':'+core.norm(p.outfit);
  function useNameMap(){for(const p of plan){const saved=nameMap[mapKey(p)],hit=current.catalog.find(c=>c.key===saved&&c.usable&&c.ref.type===p.type);if(hit){const rules=data.rules.filter(r=>r.type===p.type&&core.norm(r.name)===core.norm(p.name)&&core.norm(r.outfit)===core.norm(p.outfit)).map(r=>({...r,name:hit.name}));const allowed=core.makePlan({rules},current.catalog,current.episode,planScene).some(r=>r.suggested.includes(saved));if(allowed){p.choice=hit.key;p.suggested=[hit.key];p.reason='使用本项目已保存的名称对应';}else p.reason+='；已记住的对应范围不适用，未自动采用';}}}
  async function analyze(){
    if(!data||!current)throw Error('请先导入表格并刷新本集素材');
    await refresh({fresh:true});
    const clip=current.clips.find(c=>String(c.id)===$('prompt-clip').value);if(!clip)throw Error('请选择要分析的分镜');
    if(!boundProject){boundProject=current.project;await persist();}if(boundProject!==current.project)throw Error('表格绑定项目不一致');
    buildPromptPlan(clip);
  }
  function buildPromptPlan(clip){
    if(!String(clip.prompt||'').trim()){invalidate();plan=[];selected.clear();targets.clear();planMode='';renderAssets();renderClips();status('该分镜没有提示词，请先填写或选择其他分镜。');return;}
    const result=core.analyzePrompt(data,current.catalog,current.episode,clip.prompt,$('scene').value);
    invalidate();planMode='prompt';plan=result.plan;planScene=result.scene;setScene(result.scene);rememberView();useNameMap();selected.clear();targets.clear();if(!['queued','generating','processing'].includes(clip.status))targets.add(clip.id);
    for(const p of plan)if(p.choice&&p.suggested.length===1)selected.set(p.key,p.choice);
    restoreRows();
    renderAssets();renderClips();status('已分析分镜 #'+clip.number+'，找到 '+plan.length+' 项；唯一匹配已勾选。'+(result.scene?'适用场次 '+result.scene+'。':'')+result.warnings.join(' '));
  }
  function renderAssets(){
    $('assets').replaceChildren();$('count').textContent=plan.length+' 项候选';if(!plan.length){$('assets').textContent='该集数／场次暂无适用规则。';return;}
    for(const p of plan){
      const row=el('div',undefined,'asset'),check=el('input');check.type='checkbox';check.setAttribute('aria-label','引用 '+p.name);check.checked=selected.has(p.key);
      const left=el('div'),range=el('div',p.scope,'muted');range.style.cssText='max-height:3.1em;overflow:hidden';left.append(el('span',typeNames[p.type], 'tag'),el('strong',p.name+(p.outfit?' · '+p.outfit:'')),range);left.title=p.scope+'\n'+p.sources.join('\n');
      const right=el('div'),search=el('input'),all=el('input'),allLabel=el('label'),choice=el('select');choice.setAttribute('aria-label',p.name+' 网站素材');search.type='search';search.placeholder='搜索网站素材名称或造型';search.setAttribute('aria-label',p.name+' 素材名称搜索');search.style.width='100%';all.type='checkbox';allLabel.className='muted';allLabel.append(all,document.createTextNode(' 显示全部同类'));
      const fill=()=>{const hits=core.nameOptions(current.catalog,p.type,p.name,search.value,all.checked),chosen=current.catalog.find(c=>c.key===p.choice&&c.usable&&c.ref.type===p.type);if(chosen&&!hits.some(c=>c.key===chosen.key))hits.unshift(chosen);choice.replaceChildren();const empty=el('option',hits.length?'请选择网站素材':'没有匹配，可搜索其他名称');empty.value='';choice.append(empty);for(const c of hits){const o=el('option',c.name+(c.label?' · '+c.label:''));o.value=c.key;choice.append(o);}choice.value=p.choice;};
      let searchTimer=0;choice.onchange=()=>{const v=choice.value;p.choice=v;check.checked=!!v;if(v)selected.set(p.key,v);else selected.delete(p.key);invalidate();if(v)nameMap[mapKey(p)]=v;else delete nameMap[mapKey(p)];rememberRows([p]);storage.set({['xiaolu-ref-names:'+current.project]:nameMap}).catch(e=>status('名称对应保存失败：'+e.message,true));};search.oninput=()=>{clearTimeout(searchTimer);searchTimer=setTimeout(fill,120);};all.onchange=()=>{clearTimeout(searchTimer);fill();};fill();right.append(search,allLabel,choice,el('div',p.reason,'muted'));
      check.onchange=()=>{if(check.checked&&!p.choice){check.checked=false;status('请先为“'+p.name+'”选择网站素材',true);return;}check.checked?selected.set(p.key,p.choice):selected.delete(p.key);invalidate();rememberRows([p]);};row.append(check,left,right);$('assets').append(row);
    }
  }
  async function review(){
    await refresh({fresh:true});
    if(!selected.size||!targets.size)throw Error('请先勾选素材和目标分镜');if(current.uncertain)throw Error('网站上次保存结果待确认，请刷新网页核对');
    const shared=(await storage.get('project')).project;if(shared&&shared!==current.project)throw Error('当前网页与共用项目ID不同，请先在视频下载页连接当前项目');
    const keys=[...new Set(selected.values())],chosen=keys.map(k=>current.catalog.find(c=>c.key===k)).filter(Boolean),clips=current.clips.filter(c=>targets.has(c.id));
    if(chosen.some((c,i)=>chosen.some((other,j)=>j<i&&c.ref.type==='character'&&other.ref.type==='character'&&c.ref.id===other.ref.id&&c.key!==other.key)))throw Error('选中了同一人物的多套造型，请按场次或分镜分开添加');
    confirmed={project:current.project,chapter:current.chapter,keys,targets:clips.map(c=>({id:c.id,version:c.version}))};
    $('confirmation').textContent=current.projectName+' · 第'+current.episode+'集\n目标分镜：'+clips.map(c=>'#'+c.number).join('、')+'\n添加素材：\n'+chosen.map(c=>'• '+c.name+(c.label?' · '+c.label:'')).join('\n')+'\n只添加以上引用；已有相同引用跳过。';$('confirm').hidden=false;
  }
  async function reviewClear(whole){
    await refresh({fresh:true});
    if(!current)throw Error('请先刷新本集素材');if(current.uncertain)throw Error('上次保存结果待确认，请刷新网页核对');
    const shared=(await storage.get('project')).project;if(shared&&shared!==current.project)throw Error('当前网页与共用项目ID不同，请先连接当前项目');
    const clips=current.clips.filter(c=>(whole||targets.has(c.id))&&!['queued','generating','processing'].includes(c.status));
    if(!clips.length)throw Error('请选择可修改的分镜，生成中的分镜不能清空');
    confirmed={mode:'clear',project:current.project,chapter:current.chapter,keys:[],targets:clips.map(c=>({id:c.id,version:c.version}))};
    $('confirmation').textContent='确认清空 '+current.projectName+' · 第'+current.episode+'集\n分镜：'+clips.map(c=>'#'+c.number+'（'+(c.refCount??'?')+'项）').join('、')+'\n将移除以上分镜的全部人物、场景和道具引用，并加入忽略名单。保留站位图、提示词、视频和其他引用。生成中的分镜不处理。';$('apply').textContent='确认清空引用';$('confirm').hidden=false;
  }
  async function apply(){
    if(!confirmed)throw Error('请先预览');const request=confirmed;const shared=(await storage.get('project')).project;if(shared&&shared!==request.project){invalidate();throw Error('共用项目ID已变化，请连接当前项目后重新预览');}invalidate();const result=await rpc('apply',request);
    const failed=result.results.find(r=>!r.ok),ok=result.results.filter(r=>r.ok&&!r.stopped).length,stopped=result.results.some(r=>r.stopped);
    if(failed){if(result.uncertain&&current)current.uncertain=true;renderClips();throw Error('已完成 '+ok+' 条；'+failed.error+(result.uncertain?'。结果待确认，请刷新网站核对。':'。未继续后续分镜。'));}
    await refresh({fresh:true});status((stopped?'已停止，':'')+'完成 '+ok+' 条分镜'+(request.mode==='clear'?'引用清空':'引用添加')+'，已回读核验。');
  }
  async function guard(action){if(running)return;if(refreshing)await refreshFinished;if(running)return;busy(true);try{await action();}catch(e){if(!current?.uncertain&&/版本|已变化|409|刷新预览|冲突/.test(e.message)){try{await refresh({fresh:true});}catch{}status(e.message+'。已尝试读取最新分镜并保留选择，请重新预览；不会自动重试写入。',true);}else status(e.message,true);}finally{busy(false);renderClips();}}
  window.XiaoluOrbDrag.install($('open'),{storage,onError:e=>status('悬浮球位置保存失败：'+e.message,true)});
  const panelMotion=window.XiaoluMotion.panel($('panel'));
  function setPanelOpen(open){const label=host.dataset.extensionName||'表格引用';panelMotion.set(open);$('open').setAttribute('aria-expanded',String(open));$('open').setAttribute('aria-label',open?'收起'+label+'悬浮球':'打开'+label);if(open)guard(()=>refresh({fresh:true}));else $('open').focus({preventScroll:true});}
  $('open').onclick=()=>setPanelOpen(!panelMotion.isOpen());$('close').onclick=()=>setPanelOpen(false);
  shadow.addEventListener('keydown',event=>{if(event.key==='Escape'&&!event.isComposing&&event.target.tagName!=='SELECT'&&!$('panel').hidden){event.stopPropagation();setPanelOpen(false);}});
  $('sync-toolbox').onclick=()=>guard(async()=>{if(!current)await refresh({fresh:true});await saveQueue;await syncLibrary(current,{manual:true});await refresh({fresh:true});});
  $('restore-toolbox').onclick=()=>guard(async()=>{if(!current)await refresh({fresh:true});if(!confirm('将用工具箱备份恢复当前项目的表格与选择。本页未备份的选择将被替换，是否继续？'))return;await saveQueue;await syncLibrary(current,{manual:true,force:true});await refresh({fresh:true});});
  $('connect-toolbox').onclick=()=>guard(async()=>{await sendDesktop('reference-connect');$('library-status').textContent='请在工具箱确认连接，然后点击“同步工具箱”';});
  setInterval(()=>{if(current&&!running&&!refreshing)syncLibrary(current).then(changed=>{if(changed)guard(()=>refresh());}).catch(()=>{});},15000);
  $('import').onclick=()=>$('file').click();
  $('file').onchange=()=>guard(async()=>{
    const file=$('file').files[0];if(!file)return;if(!/\.(xlsx|csv|tsv)$/i.test(file.name))throw Error('请选择 XLSX、CSV 或 TSV 表格');if(!/\.xlsx$/i.test(file.name)&&file.size>32*1024*1024)throw Error('CSV/TSV文字文件超过32MB，请拆分后导入');mappingChanged();status('正在本地读取表格文字，跳过图片……');
    const sheets=/\.xlsx$/i.test(file.name)?await fileApi.readXLSX(file):[{name:file.name,rows:fileApi.parseDelimited((await file.text()).replace(/^\ufeff/,''),/\.tsv$/i.test(file.name)?'\t':',')}];
    source={name:file.name,sheets};mappings=sheets.map(core.detect);boundProject='';
    const projKey=current?'xiaolu-ref-mapping:'+current.project:'',defKey='xiaolu-ref-column-mapping';
    const [projSaved,defSaved]=await Promise.all([projKey?storage.get(projKey):Promise.resolve({}),storage.get(defKey)]);
    const saved=(projKey&&projSaved[projKey])||defSaved[defKey];
    if(saved){const signature=JSON.stringify(sheets.map(s=>({name:s.name,headers:s.rows[saved.mappings.find(m=>m.sheet===s.name)?.header||0]})));if(signature===saved.signature)mappings=JSON.parse(JSON.stringify(saved.mappings));}
    renderMappings();await parse();
  });
  $('refresh').onclick=()=>guard(()=>refresh({fresh:true}));$('parse').onclick=()=>guard(parse);$('preview').onclick=()=>guard(showPlan);$('scene').onchange=()=>{rememberView();invalidate();selected.clear();plan=[];planMode='';const clip=current?.clips.find(c=>String(c.id)===$('prompt-clip').value);if(clip&&data)buildPromptPlan(clip);else if(data&&current)guard(showPlan);else $('assets').textContent='范围已变化，请重新查看本集候选。';};
  $('select-auto').onclick=()=>{invalidate();for(const p of plan)if(p.choice&&p.suggested.length===1)selected.set(p.key,p.choice);rememberRows();renderAssets();};$('clear-assets').onclick=()=>{invalidate();selected.clear();rememberRows();renderAssets();};
  $('review').onclick=()=>guard(async()=>{$('apply').textContent='确认添加引用';await review();});$('cancel').onclick=invalidate;$('apply').onclick=()=>guard(apply);
  $('analyze').onclick=()=>guard(analyze);$('prompt-clip').onchange=()=>{invalidate();selected.clear();plan=[];planMode='';setScene(remembered.clips[clipMemoryKey($('prompt-clip').value)]||'');rememberView();const clip=current?.clips.find(c=>String(c.id)===$('prompt-clip').value);if(clip&&data)buildPromptPlan(clip);else renderAssets();};
  $('clear-selected').onclick=()=>guard(()=>reviewClear(false));$('clear-episode').onclick=()=>guard(()=>reviewClear(true));
  $('stop').onclick=async()=>{try{await rpc('stop');status('已请求停止，将在当前分镜处理完成后停止。');}catch(e){status(e.message,true);}};
  $('forget-scene').onclick=()=>{const key=scope();if(!key)return;delete remembered.scopes[key];rememberWrite();invalidate();memoryStatus('已忘记当前范围的选择，下次重新匹配。');};
  $('auto-refresh').onchange=()=>storage.set({'xiaolu-ref-auto-refresh':$('auto-refresh').checked}).catch(e=>status(e.message,true));
  storage.get('xiaolu-ref-auto-refresh').then(v=>{$('auto-refresh').checked=v['xiaolu-ref-auto-refresh']!==false;});
  async function automaticRefresh(){if(running||refreshing||mappingDirty||selecting()||$('panel').hidden||!$('auto-refresh').checked||document.visibilityState==='hidden')return;try{await refresh({automatic:true,fresh:Date.now()-lastFresh>=15000});}catch(e){$('context').textContent='自动刷新暂不可用：'+e.message;}}
  setInterval(automaticRefresh,3000);document.addEventListener('visibilitychange',()=>{if(document.visibilityState!=='hidden')automaticRefresh();});
  $('export').onclick=()=>guard(async()=>{if(!data)throw Error('请先解析表格');const blob=new Blob([JSON.stringify({file:source?.name||'',data},null,2)],{type:'application/json'}),url=URL.createObjectURL(blob),a=el('a');a.href=url;a.download='Helios表格解析规则.json';a.click();setTimeout(()=>URL.revokeObjectURL(url),5000);});
  if(demo){panelMotion.set(true);$('open').setAttribute('aria-expanded','true');$('open').setAttribute('aria-label','收起表格引用悬浮球');status('离线演示：可导入真实Excel并预览，确认按钮只模拟保存，不连接Helios。');}
})();
