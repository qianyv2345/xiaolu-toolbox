(function(root){
  'use strict';
  const clone=v=>JSON.parse(JSON.stringify(v));
  const same=(a,b)=>JSON.stringify(a)===JSON.stringify(b);
  const equivalent=(field,a,b)=>root.XiaoluHeliosCopyCore?.equivalent(field,a,b)??same(a||[],b||[]);
  function sameRef(a,b){
    if(a.type!==b.type)return false;
    if(a.id!=null&&b.id!=null){if(a.id!==b.id)return false;}
    else if(!a.name||a.name!==b.name)return false;
    const look=r=>r.lookboardId??r.outfitId??null;
    if(look(a)!=null&&look(b)!=null)return look(a)===look(b);
    return (a.lookboard||a.outfit||'')===(b.lookboard||b.outfit||'')&&(a.outfitIdx??null)===(b.outfitIdx??null);
  }
  function sameImage(a,b){return !!((a.asset_uri&&a.asset_uri===b.asset_uri)||(a.url&&a.url===b.url));}
  function merge(source,target){
    const detected=clone(target.detected_refs||[]),manual=clone(target.manual_refs||[]);
    for(const ref of source.detected_refs||[])if(!detected.some(r=>sameRef(r,ref)))detected.push(clone(ref));
    for(const ref of source.manual_refs||[])if(ref.type==='image'&&ref.name==='站位草图'&&!manual.some(r=>sameImage(r,ref)))manual.push(clone(ref));
    const visible=new Set((source.detected_refs||[]).map(r=>r.type+':'+r.name));
    const dismissed=(target.dismissed_refs||[]).filter(k=>!visible.has(k));
    return {detected_refs:detected,manual_refs:manual,dismissed_refs:dismissed};
  }
  const types={character:'人物',location:'场景',item:'道具',station:'站位图'};
  function choices(source){
    const result=[];
    for(const [index,ref] of (source.detected_refs||[]).entries())if(['character','location','item'].includes(ref.type))result.push({key:'detected:'+index,type:ref.type,ref,label:ref.name||'未命名素材'});
    for(const [index,ref] of (source.manual_refs||[]).entries())if(ref.type==='image'&&ref.name==='站位草图')result.push({key:'manual:'+index,type:'station',ref,label:'站位草图 '+(index+1)});
    return result;
  }
  function selectedSource(source,keys){
    if(keys===undefined)return source; // Compatibility for existing callers.
    const all=choices(source),selected=[...new Set(keys)];
    if(!selected.length)throw new Error('请至少选择一项要复制的引用');
    if(selected.some(k=>!all.some(c=>c.key===k)))throw new Error('所选引用已变化，请重新读取来源');
    const rows=all.filter(c=>selected.includes(c.key));
    return {detected_refs:rows.filter(c=>c.type!=='station').map(c=>c.ref),manual_refs:rows.filter(c=>c.type==='station').map(c=>c.ref)};
  }
  async function chapters(request,projectId){
    const data=await request('GET',`/api/v1/projects/${encodeURIComponent(projectId)}/chapters`);
    if(!Array.isArray(data.chapters)||data.chapters.some(c=>!Number.isInteger(c.id)||c.id<=0||!Number.isInteger(c.chapter_number)||(c.project_id!=null&&String(c.project_id)!==String(projectId)))||new Set(data.chapters.map(c=>c.id)).size!==data.chapters.length)throw new Error('项目集数列表异常，请刷新后重试');
    return data.chapters.slice().sort((a,b)=>a.chapter_number-b.chapter_number||a.id-b.id);
  }
  async function readClips(request,chapterId){
    const data=await request('GET',`/api/v1/chapters/${chapterId}/clips`);
    if(!Array.isArray(data.clips)||data.clips.some(c=>c.chapter_id!==chapterId||!Number.isInteger(c.id))||new Set(data.clips.map(c=>c.id)).size!==data.clips.length)throw new Error('分镜列表格式或所属集数异常');
    return data.clips;
  }
  async function transfer({request,projectId,chapterId,sourceChapterId=chapterId,targetChapterId=chapterId,sourceId,targetIds,selectedKeys,expectedSourceVersion,assertContext,onTarget}){
    const path=`/api/v1/chapters/${targetChapterId}/clips`;
    const read=()=>readClips(request,targetChapterId);
    assertContext();
    if(sourceChapterId!==targetChapterId&&!projectId)throw new Error('跨集复制缺少项目，请重新打开');
    if(projectId){const list=await chapters(request,projectId);if([sourceChapterId,targetChapterId].some(id=>!list.some(c=>c.id===id)))throw new Error('来源或目标集不属于当前项目，未写入');}
    assertContext();
    const sourceRows=await readClips(request,sourceChapterId),source=sourceRows.find(c=>c.id===sourceId);
    if(!source)throw new Error('来源分镜不存在');
    if(!Number.isInteger(source.version))throw new Error('来源版本无效');
    if(expectedSourceVersion!==undefined&&source.version!==expectedSourceVersion)throw new Error('来源分镜已变化，请重新打开引用复制');
    const chosen=selectedSource(source,selectedKeys);
    const initial=sourceChapterId===targetChapterId?sourceRows:await read();
    const ids=[...new Set(targetIds)];
    if(!ids.length||(sourceChapterId===targetChapterId&&ids.includes(sourceId)))throw new Error('请选择来源以外的目标分镜');
    if(ids.some(id=>!initial.some(c=>c.id===id)))throw new Error('目标分镜不属于当前集或所选目标集，未写入');
    const results=[];
    for(const id of ids){
      let writeStarted=false;
      try{
        assertContext();const before=await read(),target=before.find(c=>c.id===id);
        const currentSource=(sourceChapterId===targetChapterId?before:await readClips(request,sourceChapterId)).find(c=>c.id===sourceId);
        if(!currentSource||currentSource.version!==source.version||!equivalent('detected_refs',currentSource.detected_refs,source.detected_refs)||!equivalent('manual_refs',currentSource.manual_refs,source.manual_refs))throw new Error('来源分镜已变化，请重新打开引用复制');
        assertContext();
        if(!target)throw new Error('目标分镜已移除');
        if(!Number.isInteger(target.version))throw new Error('目标版本无效');
        if(['queued','generating','processing'].includes(target.generation_status))throw new Error('目标正在生成，请完成后再复制引用');
        const payload=merge(chosen,target);
        const changed=!same(payload.detected_refs,target.detected_refs||[])||!same(payload.manual_refs,target.manual_refs||[])||!same(payload.dismissed_refs,target.dismissed_refs||[]);
        if(!changed){results.push({id,number:target.clip_number,ok:true,skipped:true});onTarget?.(results.at(-1),before);continue;}
        assertContext();writeStarted=true;
        await request('PUT',`${path}/${id}`,{version:target.version,...payload});
        const after=await read(),saved=after.find(c=>c.id===id);
        if(!saved||['detected_refs','manual_refs','dismissed_refs'].some(f=>!equivalent(f,payload[f],saved[f])))throw new Error('引用保存回读不一致，请刷新核对');
        results.push({id,number:saved.clip_number,ok:true});onTarget?.(results.at(-1),after);
      }catch(e){results.push({id,ok:false,error:e.message,uncertain:writeStarted});onTarget?.(results.at(-1));break;}
    }
    return results;
  }
  function openDialog({source,clips,chapters:chapterList,anchor,loadClips,onConfirm,onClose,doc=root.document}){
    doc.getElementById('xiaolu-copy-notice')?.click();
    // Reuse one shadow root and the extension's custom dropdown controller.
    let host=doc.getElementById('xiaolu-reference-dialog-host');
    if(!host){host=doc.createElement('div');host.id='xiaolu-reference-dialog-host';doc.body.append(host);host.attachShadow({mode:'open'});host.selectUI=root.XiaoluSelectUI.install(host.shadowRoot);}
    const shadow=host.shadowRoot,overlay=doc.createElement('div');overlay.className='overlay';
    const style=doc.createElement('style');style.textContent=`
      :host{all:initial;color:#3e222d;font:14px/1.6 'Microsoft YaHei UI','Microsoft YaHei',sans-serif}*{box-sizing:border-box}
      .overlay{position:fixed;inset:0;z-index:2147483100;display:grid;grid-template-columns:minmax(0,1fr);place-items:center;padding:16px;background:#35202e66}
      .dialog{width:620px;min-width:0;max-width:100%;max-height:calc(100dvh - 32px);display:flex;flex-direction:column;border:1px solid #e5d3db;border-radius:16px;background:#fff8fa;box-shadow:0 12px 48px #35202e30;overflow:hidden}
      header{padding:16px 20px 8px}h3{margin:0;font-size:18px}.body{padding:0 20px;overflow:auto;min-height:0}p{margin:8px 0}.muted{color:#916575;font-size:12px}.fields{display:grid;grid-template-columns:1fr 1fr;gap:12px}.field{display:flex;flex-direction:column;gap:4px;min-width:0}.wide{grid-column:1/-1}.field .xl-select{width:100%}
      button,input{font:inherit;color:inherit}button{cursor:pointer;border:1px solid #e5d3db;background:white;border-radius:9px;padding:7px 12px}button:hover{background:#ffe6ee}button:disabled{opacity:.5;cursor:default}button:focus-visible,input:focus-visible{outline:2px solid #fc6c85;outline-offset:2px}.primary{background:#fc6c85;color:#3e222d;border-color:#fc6c85}.primary:hover{background:#ff8da1}
      input[type=checkbox]{appearance:none;width:16px;height:16px;border:1px solid #cda6b7;border-radius:4px;background:white;flex:none;margin:3px 0;display:grid;place-content:center}input:checked{background:#fc6c85;border-color:#fc6c85}input:checked:after{content:'✓';color:#fff;font:bold 13px sans-serif}input:indeterminate{background:#ffe6ee}input:indeterminate:after{content:'−'}input:disabled{opacity:.45}
      .list{max-height:210px;overflow:auto;border:1px solid #efdee5;border-radius:10px;background:#fff;padding:8px 12px;margin:8px 0}.row{display:flex;align-items:flex-start;gap:9px;padding:6px 0;overflow-wrap:anywhere}.group{font-weight:600;color:#915068;margin-top:7px}.item{padding-left:24px}.status{white-space:pre-wrap;overflow-wrap:anywhere;background:#f9edf2;border-radius:10px;padding:10px 12px;margin:8px 20px 0;font-size:12px;flex:none;max-height:25dvh;overflow:auto}.actions{padding:12px 20px 16px;display:flex;justify-content:flex-end;gap:8px;flex-wrap:wrap;flex:none}
      .body,.list{scrollbar-width:thin;scrollbar-color:#e5b9cb transparent;overscroll-behavior:contain}h4{font-size:14px;margin:14px 0 6px}[hidden]{display:none!important}@media(max-width:480px){.fields{grid-template-columns:1fr}.wide{grid-column:auto}.overlay{padding:10px}.dialog{max-height:calc(100dvh - 20px)}header{padding:14px 14px 8px}.body{padding:0 14px}.actions{padding:12px 14px}.list{max-height:180px}}@media(prefers-reduced-motion:reduce){*{transition:none!important;animation:none!important}}
    `;
    const make=(tag,text,className)=>{const e=doc.createElement(tag);if(text)e.textContent=text;if(className)e.className=className;return e;};
    const panel=make('section','','dialog');panel.setAttribute('role','dialog');panel.setAttribute('aria-modal','true');panel.setAttribute('aria-label','跨集引用复制');
    const header=make('header');header.append(make('h3','引用复制'),make('p','同项目内跨集选择来源和目标，只追加勾选的引用。','muted'));
    const body=make('div','','body'),fields=make('div','','fields');
    const createSelect=(name,wide=false)=>{const label=make('label','','field'+(wide?' wide':'')),select=make('select');select.setAttribute('aria-label',name);label.append(make('span',name),select);fields.append(label);return select;};
    const sourceChapter=createSelect('来源集数'),targetChapter=createSelect('目标集数'),sourceClip=createSelect('来源分镜',true);
    const options=(select,rows,value)=>{select.replaceChildren(...rows.map(([id,name])=>{const o=make('option',name);o.value=String(id);return o;}));select.value=String(value);};
    const chapterName=id=>{const c=chapterList.find(c=>c.id===Number(id));return c?'第'+c.chapter_number+'集'+(c.title?' · '+c.title:''):'未知集数';};
    const chapterOptions=chapterList.map(c=>[c.id,chapterName(c.id)]);
    options(sourceChapter,chapterOptions,source.chapter_id);options(targetChapter,chapterOptions,source.chapter_id);
    const assetTitle=make('h4','选择要复制的引用'),assets=make('div','','list'),targetTitle=make('h4','目标分镜'),targets=make('div','','list');
    const status=make('p','','status');status.setAttribute('role','status');
    const actions=make('div','','actions'),cancel=make('button','取消'),submit=make('button','复制所选引用','primary');cancel.type=submit.type='button';actions.append(cancel,submit);
    body.append(fields,assetTitle,make('p','人物按穿搭区分；勾选分类可全选该类，也可逐项勾选。','muted'),assets,targetTitle,targets);
    panel.append(header,body,status,actions);overlay.append(panel);shadow.append(style,overlay);
    const priorFocus=doc.activeElement,initialSourceId=source.id,initialChapterId=source.chapter_id;
    let sourceRows=clips,targetRows=clips,currentSource=source,assetChecks=[],targetChecks=[],loading=false,writing=false,failed=false,closed=false,readSequence=0,stopRequested=false;
    const selectedKeys=()=>assetChecks.filter(c=>c.input.checked).map(c=>c.choice.key);
    const chosenTargets=()=>targetChecks.filter(c=>c.input.checked&&!c.input.disabled).map(c=>c.clip.id);
    function summary(){
      submit.disabled=loading||writing||failed||!currentSource||!selectedKeys().length||!chosenTargets().length;
      if(!loading&&!writing&&!failed)status.textContent=(currentSource?chapterName(sourceChapter.value)+' · 分镜 #'+currentSource.clip_number:'来源集暂无分镜')+' → '+chapterName(targetChapter.value)+'\n已选 '+selectedKeys().length+' 项引用，'+chosenTargets().length+' 条目标分镜。保留目标提示词、视频和其他引用。';
    }
    const checkRow=(text,container,kind='row')=>{const label=make('label','',kind),input=make('input');input.type='checkbox';label.append(input,make('span',text));container.append(label);return input;};
    function renderAssets(keys=[]){
      assets.replaceChildren();assetChecks=[];
      const rows=currentSource?choices(currentSource):[];
      if(!rows.length)assets.append(make('p','该来源分镜没有可复制的人物、场景、道具或站位图。','muted'));
      for(const [type,label] of Object.entries(types)){
        const groupRows=rows.filter(c=>c.type===type);if(!groupRows.length)continue;
        const group=checkRow(label+'（'+groupRows.length+'）',assets,'row group'),members=[];
        const update=()=>{group.checked=members.every(c=>c.checked);group.indeterminate=!group.checked&&members.some(c=>c.checked);summary();};
        for(const choice of groupRows){
          const r=choice.ref,look=r.lookboard||r.outfit||((r.lookboardId??r.outfitId)!=null?'穿搭 ID '+(r.lookboardId??r.outfitId):r.outfitIdx!=null?'穿搭 '+r.outfitIdx:'');
          const input=checkRow(choice.label+(look?' · '+look:''),assets,'row item');
          input.checked=keys.includes(choice.key);
          members.push(input);assetChecks.push({choice,input});input.onchange=update;
        }
        group.onchange=()=>{members.forEach(i=>i.checked=group.checked);update();};update();
      }
      summary();
    }
    function renderTargets(preselect=false){
      targets.replaceChildren();targetChecks=[];
      const available=targetRows.filter(c=>!(Number(sourceChapter.value)===Number(targetChapter.value)&&c.id===currentSource?.id));
      if(!available.length){targets.append(make('p','本集没有其他目标分镜，请选择别的集数或先在网站创建分镜。','muted'));summary();return;}
      const all=checkRow('全选本集可用目标',targets,'row group');
      const update=()=>{const enabled=targetChecks.filter(c=>!c.input.disabled);all.disabled=!enabled.length;all.checked=!!enabled.length&&enabled.every(c=>c.input.checked);all.indeterminate=!all.checked&&enabled.some(c=>c.input.checked);summary();};
      const next=currentSource?available.find(c=>c.clip_number>currentSource.clip_number&&!['queued','generating','processing'].includes(c.generation_status)):null;
      for(const clip of available){
        const generating=['queued','generating','processing'].includes(clip.generation_status),input=checkRow('分镜 #'+clip.clip_number+(clip.scene_name?' · '+clip.scene_name:'')+(generating?'（生成中）':''),targets);
        input.disabled=generating;input.checked=!generating&&(preselect?clip.id===next?.id:Number(targetChapter.value)===initialChapterId&&Number(sourceChapter.value)!==initialChapterId&&clip.id===initialSourceId);
        input.onchange=update;targetChecks.push({clip,input});
      }
      all.onchange=()=>{targetChecks.forEach(c=>{if(!c.input.disabled)c.input.checked=all.checked;});update();};update();
    }
    function renderSourceOptions(preferred){options(sourceClip,sourceRows.map(c=>[c.id,'分镜 #'+c.clip_number+(c.scene_name?' · '+c.scene_name:'')]),sourceRows.some(c=>c.id===preferred)?preferred:sourceRows[0]?.id);currentSource=sourceRows.find(c=>c.id===Number(sourceClip.value));sourceClip.disabled=!sourceRows.length;}
    async function reload(){
      const sequence=++readSequence,sourceId=Number(sourceChapter.value),targetId=Number(targetChapter.value),previous=currentSource,keys=selectedKeys();
      loading=true;failed=false;currentSource=null;assets.replaceChildren();targets.replaceChildren();assetChecks=[];targetChecks=[];sourceChapter.disabled=targetChapter.disabled=sourceClip.disabled=true;summary();status.textContent='正在读取所选集数的分镜…';
      try{
        const [a,b]=await Promise.all([loadClips(sourceId),sourceId===targetId?Promise.resolve(null):loadClips(targetId)]);
        if(closed||sequence!==readSequence)return;
        sourceRows=a;targetRows=b||a;renderSourceOptions(previous?.chapter_id===sourceId?previous.id:undefined);
        renderAssets(previous?.id===currentSource?.id&&previous?.chapter_id===currentSource?.chapter_id&&previous?.version===currentSource?.version?keys:[]);
        renderTargets();
      }catch(e){if(closed||sequence!==readSequence)return;failed=true;status.textContent=e.message+'。请重新选择集数再试。';}
      finally{if(!closed&&sequence===readSequence){loading=false;sourceChapter.disabled=targetChapter.disabled=false;sourceClip.disabled=failed||!sourceRows.length;summary();}}
    }
    sourceChapter.onchange=reload;targetChapter.onchange=reload;
    sourceClip.onchange=()=>{currentSource=sourceRows.find(c=>c.id===Number(sourceClip.value));renderAssets();renderTargets();};
    function close(){if(closed||writing)return;closed=true;readSequence++;host.selectUI.close();overlay.remove();style.remove();root.removeEventListener('keydown',escape);shadow.removeEventListener('keydown',trap);onClose?.();if(priorFocus?.isConnected)priorFocus.focus();}
    const escape=e=>{if(e.key==='Escape'&&!writing){e.stopPropagation();close();}};
    const trap=e=>{if(e.key!=='Tab')return;const focusable=[...shadow.querySelectorAll('button:not(:disabled),input:not(:disabled)')].filter(e=>e.getClientRects().length),first=focusable[0],last=focusable.at(-1);if(e.shiftKey&&shadow.activeElement===first){e.preventDefault();last?.focus();}else if(!e.shiftKey&&shadow.activeElement===last){e.preventDefault();first?.focus();}};
    root.addEventListener('keydown',escape);shadow.addEventListener('keydown',trap);cancel.onclick=()=>{if(!writing){close();return;}stopRequested=true;cancel.disabled=true;status.textContent='正在停止：等待当前请求结束并核对结果，后续分镜不再处理。';};
    submit.onclick=async()=>{
      if(submit.disabled||writing)return;
      const selection={sourceChapterId:Number(sourceChapter.value),targetChapterId:Number(targetChapter.value),sourceId:currentSource.id,expectedSourceVersion:currentSource.version,selectedKeys:selectedKeys(),targetIds:chosenTargets()};
      writing=true;stopRequested=false;host.selectUI.close();panel.querySelectorAll('button,input,select').forEach(e=>e.disabled=true);cancel.disabled=false;cancel.textContent='停止';status.textContent='正在复制 '+selection.selectedKeys.length+' 项引用并回读核对…';
      try{await onConfirm(selection,{isStopped:()=>stopRequested,onProgress:completed=>{if(!stopRequested)status.textContent='已核对 '+completed+' / '+selection.targetIds.length+' 条目标分镜…';}});writing=false;close();}catch(e){writing=false;failed=true;status.textContent=e.message;cancel.disabled=false;cancel.textContent='关闭';cancel.focus();}
    };
    renderSourceOptions(source.id);renderAssets();renderTargets(true);cancel.focus();
    return {close};
  }
  const api={sameRef,sameImage,merge,choices,selectedSource,chapters,readClips,transfer,openDialog};
  if(typeof module!=='undefined'&&module.exports)module.exports=api;else root.XiaoluHeliosReferences=api;
})(typeof window==='undefined'?globalThis:window);
