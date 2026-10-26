(function(root){
  'use strict';
  const clone=v=>JSON.parse(JSON.stringify(v));
  const same=(a,b)=>JSON.stringify(a)===JSON.stringify(b);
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
    const visible=new Set(detected.map(r=>r.type+':'+r.name));
    const dismissed=(target.dismissed_refs||[]).filter(k=>!visible.has(k));
    return {detected_refs:detected,manual_refs:manual,dismissed_refs:dismissed};
  }
  async function transfer({request,chapterId,sourceId,targetIds,expectedSourceVersion,assertContext,onTarget}){
    const path=`/api/v1/chapters/${chapterId}/clips`;
    const read=async()=>{const d=await request('GET',path);if(!Array.isArray(d.clips))throw new Error('分镜列表格式异常');return d.clips;};
    assertContext();
    const initial=await read(),source=initial.find(c=>c.id===sourceId);
    if(!source||source.chapter_id!==chapterId)throw new Error('来源分镜不存在');
    if(expectedSourceVersion!==undefined&&source.version!==expectedSourceVersion)throw new Error('来源分镜已变化，请重新打开引用复制');
    const ids=[...new Set(targetIds)];
    if(!ids.length||ids.includes(sourceId))throw new Error('请选择来源以外的目标分镜');
    if(ids.some(id=>!initial.some(c=>c.id===id&&c.chapter_id===chapterId)))throw new Error('目标分镜不属于当前集，未写入');
    const results=[];
    for(const id of ids){
      let writeStarted=false;
      try{
        assertContext();const before=await read(),target=before.find(c=>c.id===id);
        if(!target||target.chapter_id!==chapterId)throw new Error('目标分镜已移除');
        if(!Number.isInteger(target.version))throw new Error('目标版本无效');
        if(['queued','generating','processing'].includes(target.generation_status))throw new Error('目标正在生成，请完成后再复制引用');
        const payload=merge(source,target);
        const changed=!same(payload.detected_refs,target.detected_refs||[])||!same(payload.manual_refs,target.manual_refs||[])||!same(payload.dismissed_refs,target.dismissed_refs||[]);
        if(!changed){results.push({id,number:target.clip_number,ok:true,skipped:true});onTarget?.(results.at(-1),before);continue;}
        assertContext();writeStarted=true;
        await request('PUT',`${path}/${id}`,{version:target.version,...payload});
        const after=await read(),saved=after.find(c=>c.id===id);
        const equivalent=root.XiaoluHeliosCopyCore?.equivalent||((f,a,b)=>same(a||[],b||[]));
        if(!saved||['detected_refs','manual_refs','dismissed_refs'].some(f=>!equivalent(f,payload[f],saved[f])))throw new Error('引用保存回读不一致，请刷新核对');
        results.push({id,number:saved.clip_number,ok:true});onTarget?.(results.at(-1),after);
      }catch(e){results.push({id,ok:false,error:e.message,uncertain:writeStarted});onTarget?.(results.at(-1));break;}
    }
    return results;
  }
  function openDialog({source,clips,anchor,onConfirm,onClose,doc=root.document}){
    const overlay=doc.createElement('div');overlay.dataset.xiaoluRefDialog='1';
    overlay.style.cssText='position:fixed;inset:0;z-index:1000;display:grid;place-items:center;padding:20px;background:#0007;';
    const panel=doc.createElement('section');panel.setAttribute('role','dialog');panel.setAttribute('aria-modal','true');panel.setAttribute('aria-label','引用复制');
    const cs=getComputedStyle(anchor.closest('.bg-card')||anchor.parentElement);
    panel.style.cssText=`width:480px;max-width:100%;max-height:85vh;overflow:auto;box-sizing:border-box;border-radius:12px;padding:20px;background:${cs.backgroundColor==='rgba(0, 0, 0, 0)'?'#fffaf3':cs.backgroundColor};color:${getComputedStyle(anchor).color};font:14px/1.6 sans-serif;box-shadow:0 10px 50px #0004;`;
    const title=doc.createElement('h3');title.textContent=`复制分镜 #${source.clip_number} 的引用`;title.style.margin='0 0 8px';
    const hint=doc.createElement('p');hint.textContent=`${(source.detected_refs||[]).length} 项素材引用 · ${(source.manual_refs||[]).filter(r=>r.type==='image'&&r.name==='站位草图').length} 张站位图。追加并去重，保留目标提示词和已有引用。`;
    panel.append(title,hint);
    const targets=clips.filter(c=>c.id!==source.id),checks=[];
    const list=doc.createElement('div');list.style.cssText='max-height:320px;overflow:auto;margin:12px 0;';
    for(const target of targets){
      const label=doc.createElement('label');label.style.cssText='display:flex;align-items:center;gap:10px;padding:8px 0;';
      const input=doc.createElement('input');input.type='checkbox';input.value=String(target.id);
      input.disabled=['queued','generating','processing'].includes(target.generation_status);
      input.checked=!input.disabled&&targets.find(c=>c.clip_number>source.clip_number&&!['queued','generating','processing'].includes(c.generation_status))?.id===target.id;
      const text=doc.createElement('span');text.textContent=`分镜 #${target.clip_number}${target.scene_name?' · '+target.scene_name:''}${input.disabled?'（生成中）':''}`;
      label.append(input,text);list.append(label);checks.push(input);
    }
    panel.append(list);
    const status=doc.createElement('p');status.setAttribute('role','status');panel.append(status);
    const actions=doc.createElement('div');actions.style.cssText='display:flex;justify-content:flex-end;gap:8px;';
    const cancel=doc.createElement('button'),submit=doc.createElement('button');
    for(const b of [cancel,submit]){b.type='button';b.className=anchor.className;}
    cancel.textContent='取消';submit.textContent='复制到所选分镜';
    const priorFocus=doc.activeElement;
    const close=()=>{overlay.remove();root.removeEventListener('keydown',escape);onClose?.();priorFocus?.focus();};
    const escape=e=>{if(e.key==='Escape'&&!submit.disabled){e.stopPropagation();close();}};
    root.addEventListener('keydown',escape);
    cancel.onclick=close;
    submit.onclick=async()=>{
      const ids=checks.filter(i=>i.checked&&!i.disabled).map(i=>Number(i.value));
      if(!ids.length){status.textContent='请选择至少一个目标分镜';return;}
      submit.disabled=true;cancel.disabled=true;checks.forEach(i=>i.disabled=true);
      status.textContent='正在复制引用并回读核对…';
      try{await onConfirm(ids);close();}catch(e){status.textContent=e.message;submit.textContent='关闭后重新核对';cancel.disabled=false;}
    };
    actions.append(cancel,submit);panel.append(actions);overlay.append(panel);doc.body.append(overlay);cancel.focus();
    return {close};
  }
  const api={sameRef,sameImage,merge,transfer,openDialog};
  if(typeof module!=='undefined'&&module.exports)module.exports=api;else root.XiaoluHeliosReferences=api;
})(typeof window==='undefined'?globalThis:window);
