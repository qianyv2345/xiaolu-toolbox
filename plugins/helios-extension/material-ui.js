(function(root){
  'use strict';
  function mount(container){
    const doc=container.ownerDocument,core=root.XiaoluMaterialCore,channel='xiaolu-material-v1',pending=new Map();
    let rows=[],catalogue=null,busy=false,writing=false,stop=false,ready=false,visibleCount=20,mappings={},folders={};
    const pageSize=20;
    const el=(tag,text,cls)=>{const n=doc.createElement(tag);if(text!==undefined)n.textContent=text;if(cls)n.className=cls;return n;};
    const button=(text,id)=>{const b=el('button',text);b.type='button';if(id)b.id=id;return b;};
    const currentProject=()=>root.location.origin==='https://helios-web.crazytalkai.com'?root.location.pathname.match(/^\/projects\/([\w-]+)\/?$/)?.[1]||'':'';
    const storage=chrome.storage.local;
    function select(options,value,change,label){const s=el('select');s.setAttribute('aria-label',label);for(const [v,t]of options){const o=el('option',t);o.value=v;s.append(o);}s.value=value;s.onchange=()=>change(s.value);return s;}
    const style=el('style');style.textContent=`
      .material-list{min-width:0;border:0;padding:0;margin:12px 0}.material-row{padding:12px;margin:8px 0;background:#fff;border-radius:12px;min-width:0}.material-file{display:flex;gap:6px;align-items:center;overflow-wrap:anywhere}.material-file span{min-width:0;flex:1}.material-fields{display:grid;grid-template-columns:100px minmax(120px,1fr) minmax(100px,1fr);gap:9px;margin:9px 0}.material-fields label{display:flex;flex-direction:column;gap:4px;min-width:0;color:var(--muted);font-size:11px}.material-fields input{width:100%;color:#33252b}.material-result{font-size:12px;overflow-wrap:anywhere}.material-danger{color:#b5395b}.material-toolbar{margin:12px 0}.material-preview{white-space:pre-wrap;overflow-wrap:anywhere}.material-path{font-size:11px;color:var(--muted)}
      @media(max-width:600px){.material-fields{grid-template-columns:1fr 1fr}.material-fields label:first-child{grid-column:1/-1}.material-file{align-items:flex-start}}
    `;container.append(style,el('h3','素材上传'),el('p','选择图片 → 核对分类与名称 → 批量上传。人物图片上传至对应穿搭，场景、道具图片保存到对应素材。','muted'));
    const context=el('div','请先在 Helios 网页登录并打开项目；核对时自动读取登录状态，无需填写密码或凭据。','muted');context.id='material-context';container.append(context);
    const settings=el('div','','bar material-toolbar');
    const category=select([['人物','人物'],['场景','场景'],['道具','道具']],'人物',()=>{const names=catalogue?.characters.map(c=>c.name)||[];for(const r of rows)if(!core.directory(r.path)){const parsed=core.mapping(r.path,category.value,names,separator.value);Object.assign(r,{type:parsed.type,name:parsed.name,outfit:parsed.outfit,manual:false,replace:false});}invalidate();render();},'这些图片的类型');
    const separator=select([['-','人物名-穿搭名'],['__','人物名__穿搭名'],['','不拆分文件名']],'-',()=>invalidate(),'文件名规则');
    const mode=select([['upload','创建并上传'],['names','只创建'],['uploadOnly','只上传']],'upload',()=>{invalidate();render();},'执行范围');
    const categoryLabel=el('label','这些图片的类型：');categoryLabel.append(category);settings.append(categoryLabel);
    for(const [text,node]of [['命名规则：',separator],['处理：',mode]]){const label=el('label',text);label.append(node);settings.append(label);}container.append(settings);
    const modeHint=el('p','','muted');modeHint.id='material-mode-hint';container.append(modeHint);
    const help=el('p','可直接选择包含人物、场景、道具的总目录，自动读取子文件夹；支持“角色定妆图”“01_场景素材”等名称，不认识的目录需手动分类。村民甲-祭祀服.png → 人物“村民甲”、穿搭“祭祀服”；无后缀用“1”，保留 Q版、括号和 _2。','muted');container.append(help);
    const actions=el('div','','bar'),folder=button('选择图片文件夹','material-folder'),files=button('选择图片','material-files'),remap=button('按规则重新识别','material-remap'),preview=button('核对网站素材','material-preview'),start=button('开始上传','material-start'),cancel=button('停止','material-stop');start.className='primary';actions.append(folder,files,remap,preview,start,cancel);container.append(actions);
    const folderInput=el('input'),fileInput=el('input');for(const i of [folderInput,fileInput]){i.type='file';i.accept='.png,.jpg,.jpeg,.webp,.gif';i.multiple=true;i.hidden=true;container.append(i);}folderInput.setAttribute('webkitdirectory','');folderInput.id='material-folder-input';fileInput.id='material-file-input';
    const state=el('div','先选择图片，核对网站素材后再开始。','status');state.id='material-status';state.setAttribute('role','status');
    const summary=el('div','','confirm material-preview');summary.hidden=true;summary.id='material-summary';
    const selectBar=el('div','','bar material-toolbar'),all=button('全部勾选'),none=button('全部取消'),exportButton=button('导出结果清单','material-report');selectBar.append(all,none,exportButton);
    const folderPanel=el('fieldset','','material-list');folderPanel.id='material-folders';
    const list=el('fieldset','','material-list'),pager=el('div','','bar'),pageText=el('span'),more=button('加载更多','material-more');list.id='material-list';pager.id='material-load-status';pager.append(pageText,more);container.append(state,folderPanel,summary,selectBar,list,pager);
    const mapKey=()=> 'xiaolu-material-mappings:'+currentProject();
    const fileKey=r=>JSON.stringify([r.path,r.file.size,r.file.lastModified]);
    function saveMappings(){for(const r of rows)mappings[fileKey(r)]={type:r.type,name:r.name,outfit:r.outfit,selected:r.selected};return storage.set({[mapKey()]:mappings});}
    function call(operation,payload={}){
      const id=crypto.randomUUID();return new Promise((resolve,reject)=>{const timer=setTimeout(()=>{pending.delete(id);reject(Error('网页响应超时，请停止并核对已完成结果'));},operation==='catalogue'?600000:operation==='put'?140000:120000);pending.set(id,{resolve,reject,timer});root.postMessage({channel,direction:'panel',id,operation,payload},root.location.origin);});
    }
    root.addEventListener('message',e=>{if(e.source!==root||e.origin!==root.location.origin||e.data?.channel!==channel||e.data.direction!=='page')return;const p=pending.get(e.data.id);if(!p)return;pending.delete(e.data.id);clearTimeout(p.timer);if(e.data.ok)p.resolve(e.data.data);else {const error=Error(e.data.error||'素材操作失败');error.fatal=!!e.data.fatal;error.status=e.data.status;error.notWritten=!!e.data.notWritten;p.reject(error);}});
    function invalidate(){ready=false;summary.hidden=true;for(const r of rows){r.result='';delete r.expected;delete r.expectedKey;}update();}
    function update(){modeHint.textContent=mode.value==='names'?'只创建素材名称和人物空穿搭，不上传图片。':mode.value==='uploadOnly'?'只上传到网站已有的素材和人物穿搭，缺失项需先创建或取消勾选。':'补建缺失素材及人物穿搭，然后上传图片。';categoryLabel.hidden=!rows.some(r=>!core.directory(r.path));for(const b of [folder,files,remap,preview,all,none])b.disabled=busy;for(const s of [category,separator,mode])s.disabled=busy;folderPanel.disabled=list.disabled=busy;start.disabled=busy||!ready||!rows.some(r=>r.selected);start.textContent=mode.value==='names'?'开始创建':'开始上传';cancel.disabled=!writing;exportButton.disabled=busy||!rows.length;more.hidden=visibleCount>=rows.length;more.disabled=busy;}
    function renderFolders(){
      folderPanel.replaceChildren();const groups=new Map();for(const r of rows){const path=core.directory(r.path);if(path){if(!groups.has(path))groups.set(path,[]);groups.get(path).push(r);}}
      folderPanel.hidden=!groups.size;if(!groups.size)return;
      folderPanel.append(el('h3','文件夹分类'),el('p','每个文件夹可以整组修改类型；修改后会重新解析该组名称，也可在下方逐张调整。','muted'));
      for(const [path,group]of groups){const types=new Set(group.map(r=>r.type)),value=types.size===1?group[0].type:'mixed',line=el('div','','bar material-toolbar');line.append(el('span',path+' · '+group.length+' 张','material-path'));
        const picker=select([['','请选择分类'],['人物','人物'],['场景','场景'],['道具','道具'],...(value==='mixed'?[['mixed','逐张分类（混合）']]:[])],value,v=>{if(v==='mixed')return;folders[path]=v;const names=catalogue?.characters.map(c=>c.name)||[];for(const r of group){const parsed=core.mapping(r.path,category.value,names,separator.value,folders);Object.assign(r,{type:parsed.type,name:parsed.name,outfit:parsed.outfit,replace:false,manual:true});}invalidate();render();},'文件夹分类 '+path);line.append(picker);folderPanel.append(line);
      }
    }
    const statusEls=new WeakMap();
    function updateRowStatus(r){const item=statusEls.get(r);if(!item){update();return;}item.el.textContent=r.result||item.baseText;item.el.className='material-result'+(item.hasErr||r.result?.startsWith('未完成：')?' material-danger':'');update();}
    function render(append=false){
      if(!append){renderFolders();list.replaceChildren();}const errors=core.validate(rows,mode.value!=='names');
      const from=append?list.childElementCount:0;
      for(const r of rows.slice(from,visibleCount)){
        const card=el('div','','material-row'),line=el('label','','material-file'),check=el('input');check.type='checkbox';check.checked=r.selected;check.setAttribute('aria-label','选择 '+r.path);check.onchange=()=>{r.selected=check.checked;invalidate();render();};line.append(check,el('span',r.path));card.append(line);
        const fields=el('div','','material-fields');
        function changed(){r.manual=true;invalidate();render();}
        const t=select([['','待分类'],...Object.keys(core.types).map(t=>[t,t])],r.type,v=>{r.type=v;r.outfit=v==='人物'?r.outfit||'1':'';changed();},'素材类型 '+r.path),name=el('input'),outfit=el('input');name.type=outfit.type='text';name.value=r.name;outfit.value=r.outfit;name.setAttribute('aria-label','素材名 '+r.path);outfit.setAttribute('aria-label','穿搭名 '+r.path);outfit.disabled=r.type!=='人物';name.onchange=()=>{r.name=name.value;changed();};outfit.onchange=()=>{r.outfit=outfit.value;changed();};
        for(const [label,node]of [['类型',t],['人物／素材名',name],['穿搭名',outfit]]){const box=el('label',label);box.append(node);fields.append(box);}card.append(fields);
        if(mode.value!=='names'){const policy=select([['skip','已有图片：跳过'],['replace',r.type==='人物'?'已有图片：替换此穿搭':'已有图片：替换此素材']],r.replace?'replace':'skip',v=>{r.replace=v==='replace';changed();},'已有图片处理 '+r.path);card.append(policy);}
        const inspection=catalogue?core.inspect(r,catalogue,mode.value!=='names',mode.value!=='uploadOnly'):{};
        const baseText=errors.get(r)||inspection.error||inspection.text||'待核对',hasErr=errors.has(r)||!!inspection.error;
        const statusEl=el('div',r.result||baseText,'material-result'+(hasErr||r.result?.startsWith('未完成：')?' material-danger':''));
        statusEls.set(r,{el:statusEl,baseText,hasErr});
        card.append(statusEl);list.append(card);
      }
      pageText.textContent=`已显示 ${Math.min(visibleCount,rows.length)}/${rows.length} 张 · ${rows.filter(r=>r.selected).length} 张已选${visibleCount<rows.length?' · 向下滚动继续加载':' · 已全部加载'}`;update();
    }
    async function task(fn){if(busy)return;busy=true;update();try{await fn();}catch(e){state.textContent=e.message;ready=false;summary.hidden=true;}finally{busy=false;writing=false;update();}}
    async function importFiles(input){await task(async()=>{
      if(!currentProject())throw Error('请在 Helios 项目页面使用');
      catalogue=null;folders={};const saved=await storage.get(mapKey());mappings=saved[mapKey()]||{};
      rows=Array.from(input.files||[]).filter(f=>core.imageFile(f.name)).map(file=>{const path=file.webkitRelativePath||file.name,r={...core.mapping(path,category.value,[],separator.value),file};const old=mappings[fileKey(r)];return old?{...r,...old,replace:false,manual:true}:r;});input.value='';visibleCount=pageSize;invalidate();render();state.textContent=`已选择 ${rows.length} 张图片。请核对人物／穿搭映射，再点击“核对网站素材”。`;
    });}
    folder.onclick=()=>folderInput.click();files.onclick=()=>fileInput.click();folderInput.onchange=()=>importFiles(folderInput);fileInput.onchange=()=>importFiles(fileInput);
    remap.onclick=()=>{const names=catalogue?.characters.map(c=>c.name)||[];rows=rows.map(r=>({...core.mapping(r.path,category.value,names,separator.value,folders),file:r.file}));invalidate();render();};
    all.onclick=()=>{rows.forEach(r=>r.selected=true);invalidate();render();};none.onclick=()=>{rows.forEach(r=>r.selected=false);invalidate();render();};more.onclick=()=>loadMore();
    preview.onclick=()=>task(async()=>{
      ready=false;summary.hidden=true;const project=currentProject();if(!rows.length)throw Error('请先选择图片');state.textContent='正在读取当前项目与完整素材列表…';
      catalogue=await call('catalogue',{project});if(currentProject()!==project)throw Error('项目已切换，请重新核对');
      context.textContent=`已连接当前登录账号 · 项目：${catalogue.name} · ${catalogue.project}`;
      const names=catalogue.characters.map(c=>c.name);for(const r of rows)if(!r.manual){const parsed=core.mapping(r.path,category.value,names,separator.value,folders);Object.assign(r,{type:parsed.type,name:parsed.name,outfit:parsed.outfit});}
      const errors=core.validate(rows,mode.value!=='names'),counts=new Map();let selected=0,replacements=0;
      for(const r of rows){r.result='';if(!r.selected)continue;selected++;const info=core.inspect(r,catalogue,mode.value!=='names',mode.value!=='uploadOnly');if(info.error)errors.set(r,info.error);r.expected=info.expected;r.expectedKey=info.expectedKey;if(r.replace&&info.text?.startsWith('替换'))replacements++;counts.set(info.text,(counts.get(info.text)||0)+1);}
      await saveMappings();render();if(errors.size){state.textContent=`有 ${errors.size} 项冲突，请修改映射或取消勾选后重新核对。`;return;}if(!selected)throw Error('请至少勾选一张图片');
      ready=true;summary.hidden=false;summary.textContent=`目标项目：${catalogue.name}\n已选 ${selected} 张；${[...counts].map(([s,n])=>s+' '+n+' 项').join(' · ')}。\n${mode.value==='uploadOnly'?'本次只上传至已存在的素材及穿搭，不创建条目。':mode.value!=='names'?'人物按“人物名＋穿搭名”上传；场景、道具按素材名上传图片。':'本次仅创建素材和人物空穿搭，不上传图片。'}${replacements?'\n将替换 '+replacements+' 项已有图片，请核对对应素材。':''}\n核对无误后点击“${mode.value==='names'?'开始创建':'开始上传'}”。`;state.textContent='核对完成，可以开始。';update();
    });
    cancel.onclick=()=>{stop=true;state.textContent='正在停止：当前条目完成核验后，不再处理下一张。';};
    start.onclick=()=>task(async()=>{
      if(!ready||!catalogue)throw Error('请先核对网站素材');const project=catalogue.project;if(currentProject()!==project)throw Error('项目已切换，请重新核对');
      if(!root.navigator.locks)throw Error('当前浏览器不支持批次互斥，请更新 Edge／Chrome');
      await root.navigator.locks.request('xiaolu-material:'+project,{ifAvailable:true},async lock=>{
        if(!lock)throw Error('此项目正在另一个标签页上传，请稍后再试');
        writing=true;stop=false;update();const key='xiaolu-material-journal:'+project,saved=await storage.get(key),journal=saved[key]||{};
        const selected=rows.filter(r=>r.selected),doneNames=new Set();let finished=0;
        for(const row of selected){
          if(stop)break;if(currentProject()!==project)throw Error('项目已切换，批次已停止');
          state.textContent=`${finished}/${selected.length} · 正在处理 ${row.path}`;
          try{
            let bytes,hash;const upload=mode.value!=='names';
            if(upload){if(row.file.size>80*1024*1024)throw Error('图片超过 80MB');bytes=await row.file.arrayBuffer();core.mime(bytes);hash=Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',bytes)),b=>b.toString(16).padStart(2,'0')).join('');}
            const nk=core.target(row);
            if(!upload&&doneNames.has(nk))row.result='已创建（本批次已处理）';
            else row.result=await root.XiaoluMaterialEngine.runRow({row,project,upload,allowCreate:mode.value!=='uploadOnly',bytes,hash,journal,save:()=>storage.set({[key]:journal}),api:(op,p)=>call(op,{...p,project})});
            doneNames.add(nk);finished++;updateRowStatus(row);
          }catch(e){row.result='未完成：'+e.message;updateRowStatus(row);throw Error(`${row.path}：${e.message}\n批次已停止；其余未执行。成功记录已保留，重新选择原图片并核对后可继续。`);}
        }
        state.textContent=`${stop?'已停止':'处理完成'}：已核验 ${finished}/${selected.length} 项。${mode.value!=='names'?'刷新网站后可在对应人物穿搭、场景或道具中查看图片。':'素材及人物穿搭已就绪，图片未上传。'}`;ready=false;summary.hidden=true;
      });
    });
    exportButton.onclick=()=>{const report={project:catalogue?.project||'',projectName:catalogue?.name||'',time:new Date().toISOString(),rows:rows.map(r=>({file:r.path,type:r.type,name:r.name,outfit:r.outfit,selected:r.selected,result:r.result||'未执行'}))};const url=URL.createObjectURL(new Blob([JSON.stringify(report,null,2)],{type:'application/json'})),a=el('a');a.href=url;a.download='素材上传结果.json';a.click();setTimeout(()=>URL.revokeObjectURL(url),1000);};
    root.addEventListener('beforeunload',event=>{if(writing){event.preventDefault();event.returnValue='';}});
    const scroller=container.getRootNode().getElementById('panel-body');
    function loadMore(){if(busy||visibleCount>=rows.length||!container.getClientRects().length)return;visibleCount+=pageSize;render(true);}
    scroller?.addEventListener('scroll',()=>{if(scroller.scrollHeight-scroller.scrollTop-scroller.clientHeight<120)loadMore();},{passive:true});
    if(root.IntersectionObserver&&scroller){const observer=new root.IntersectionObserver(entries=>{if(entries.some(e=>e.isIntersecting))loadMore();},{root:scroller,rootMargin:'0px 0px 120px 0px'});observer.observe(pager);}
    render();return {};
  }
  root.XiaoluHeliosMaterialUI={mount};
})(typeof window==='undefined'?globalThis:window);
