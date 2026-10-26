(function(root){
  'use strict';
  const identity=r=>r?.asset_uri||r?.url||'';
  function applySaved(old,clips,clipId){
    if(!Array.isArray(old))return clips;
    const saved=clips.find(c=>c.id===clipId);if(!saved)return old;
    return old.map(c=>c.id!==clipId||c.version>saved.version?c:{...c,manual_refs:saved.manual_refs,version:saved.version});
  }
  function addedImage(before,after){
    const remaining=new Map();
    for(const r of before||[]){const id=identity(r);if(!id)return {conflict:true};remaining.set(id,(remaining.get(id)||0)+1);}
    const added=[];
    for(const r of after||[]){const id=identity(r);if(!id)return {conflict:true};const n=remaining.get(id)||0;if(n)remaining.set(id,n-1);else added.push(r);}
    if([...remaining.values()].some(n=>n>0)||added.length>1)return {conflict:true};
    if(!added.length)return {};
    const r=added[0];
    return r.type==='image'&&r.name==='站位草图'?{ref:r}:{conflict:true};
  }
  async function uploadOnce({read,post,clipId,signalController,onSaved,now=()=>Date.now(),pause=ms=>new Promise(r=>setTimeout(r,ms)),timeoutMs=90000,intervalMs=2000}){
    const start=now(),initial=await read();
    const source=initial.find(c=>c.id===clipId);
    if(!source)throw new Error('分镜已移除，未上传');
    const before=source.manual_refs||[];
    let response=null,failure=null,settledAt=null,readFailure=null;
    // Exactly one POST. A lost response never triggers another upload.
    const sent=Promise.resolve().then(post).then(data=>{response=data;settledAt=now();},error=>{failure=error;settledAt=now();});
    try{
      while(now()-start<timeoutMs){
        await pause(intervalMs);
        let clips;
        try{clips=await read();readFailure=null;}catch(e){readFailure=e;continue;}
        const current=clips.find(c=>c.id===clipId);
        if(!current)throw new Error('上传请求已发出，但分镜已移除，请刷新核对');
        const delta=addedImage(before,current.manual_refs);
        if(delta.conflict)throw new Error('参考图同时发生多项变化，无法确认本次结果；请刷新核对，勿重复上传');
        if(delta.ref){
          // If a response exists, require the same asset to be present in it.
          if(response?.manual_refs&&!response.manual_refs.some(r=>identity(r)===identity(delta.ref)))throw new Error('上传响应与分镜引用不一致，请刷新核对');
          onSaved(clips);
          return {ref:delta.ref,elapsedMs:now()-start,confirmedByReadback:true};
        }
        if(settledAt!==null&&now()-settledAt>=10000){
          throw new Error(failure?'上传响应失败且暂未查到新站位图，请刷新核对，勿重复上传':'上传接口已返回，但未回读到新站位图，请刷新核对');
        }
      }
      throw new Error(readFailure?'无法回读上传结果，请检查网络并刷新核对，勿重复上传':'暂未确认站位图保存结果，请稍后刷新核对，勿重复上传');
    }finally{
      signalController.abort();
      // The handler above consumes rejection even if the server response arrives late.
      void sent;
    }
  }
  function install({getContext,request,notice,doc=root.document}){
    const inputs=new WeakMap(),jobs=new Map(),uncertain=new Set(),recent=new Map();
    const key=c=>`${c.projectId}:${c.chapterId}:${c.clipId}`;
    let statusPanel=null,statusTimer=null;
    function status(){
      for(const [id,r]of recent)if(Date.now()>r.until)recent.delete(id);
      if(!jobs.size&&!recent.size){statusPanel?.remove();statusPanel=null;if(statusTimer!==null)root.clearInterval(statusTimer);statusTimer=null;return;}
      if(!statusPanel){
        statusPanel=doc.createElement('div');statusPanel.dataset.xiaoluUploadStatus='1';statusPanel.setAttribute('role','status');statusPanel.setAttribute('aria-live','polite');
        statusPanel.style.cssText='position:fixed;right:24px;bottom:96px;z-index:2147483646;max-width:calc(100vw - 48px);box-sizing:border-box;padding:10px 14px;border:1px solid #FC6C8566;border-radius:10px;background:Canvas;color:CanvasText;box-shadow:0 3px 16px #0002;font:13px/1.7 sans-serif;white-space:pre-wrap;pointer-events:none;';doc.body.append(statusPanel);
      }
      const text='站位图上传与核对\n'+[...[...jobs.values()].map(j=>`${j.ctx.chapterLabel} · 分镜 #${j.ctx.number}　${Math.round((Date.now()-j.started)/1000)} 秒`),...[...recent.values()].map(r=>r.text)].join('\n');
      if(statusPanel.textContent!==text)statusPanel.textContent=text;
      if(statusTimer===null)statusTimer=root.setInterval(status,1000);
    }
    function attach(card,source,initial){
      const input=card.querySelector('[data-testid="clip-positioning-input"]');
      const button=card.querySelector('[data-testid="clip-positioning-upload"]');
      if(!input||!button)return;
      const ctx={projectId:initial.projectId,chapterId:initial.chapterId,chapterLabel:initial.chapterLabel||'当前集',number:source.clip_number,clipId:source.id,qc:initial.qc,button};
      inputs.set(input,ctx);
      const id=key(ctx);
      if(jobs.has(id)||uncertain.has(id)){button.disabled=true;button.dataset.xiaoluUploadBusy='1';}
      else if(button.dataset.xiaoluUploadBusy){const props=button[Object.keys(button).find(k=>k.startsWith('__reactProps$'))];button.disabled=!!props?.disabled;delete button.dataset.xiaoluUploadBusy;}
    }
    // Capture the file selection before React's native mutation, which retries POSTs.
    root.addEventListener('change',async event=>{
      const input=event.target,ctx=inputs.get(input);
      if(!ctx)return;
      const file=input.files?.[0];if(!file)return;
      const id=key(ctx);
      event.stopImmediatePropagation();event.preventDefault();input.value='';
      if(jobs.has(id)||uncertain.has(id)){notice('这条分镜的上传结果正在核对，请勿重复上传',{failed:true});return;}
      if(input.closest('fieldset[disabled]')||ctx.button.disabled){notice('网站当前不允许上传这条分镜',{failed:true});return;}
      let saved=false;
      const controller=new AbortController();recent.delete(id);jobs.set(id,{controller,ctx,started:Date.now()});ctx.button.disabled=true;ctx.button.dataset.xiaoluUploadBusy='1';status();
      try{
        const current=getContext();
        if(current.projectId!==ctx.projectId||current.chapterId!==ctx.chapterId)throw new Error('当前剧集已切换，未上传');
        const path=`/api/v1/chapters/${ctx.chapterId}/clips`;
        notice('正在上传站位图，并检查后台保存结果…',{pending:true});
        const result=await uploadOnce({
          clipId:ctx.clipId,signalController:controller,
          read:async()=>{const data=await request('GET',path);if(!Array.isArray(data.clips))throw new Error('分镜列表格式异常');return data.clips;},
          post:()=>{const form=new FormData();form.append('file',file);return request('POST',`${path}/${ctx.clipId}/positioning-ref/upload`,form,{signal:controller.signal,timeoutMs:90000});},
          onSaved:clips=>{
            // Update only this clip's upload fields; preserve concurrent edits and other clips.
            ctx.qc.setQueryData(['clips',ctx.chapterId],old=>applySaved(old,clips,ctx.clipId));
            ctx.qc.invalidateQueries({queryKey:['clips',ctx.chapterId]});
          }
        });
        saved=true;notice(`${ctx.chapterLabel} · 分镜 #${ctx.number} 站位图已保存（${(result.elapsedMs/1000).toFixed(1)} 秒）。`);
      }catch(e){
        uncertain.add(id);notice(e.message||'上传结果待确认，请刷新核对，勿重复上传',{failed:true});
      }finally{
        controller.abort();jobs.delete(id);recent.set(id,{text:`${ctx.chapterLabel} · 分镜 #${ctx.number}　${saved?'已保存':'结果待核对'}`,until:Date.now()+10000});status();
        const props=ctx.button[Object.keys(ctx.button).find(k=>k.startsWith('__reactProps$'))];
        ctx.button.disabled=uncertain.has(id)||!!props?.disabled;
      }
    },true);
    root.addEventListener('beforeunload',event=>{if(jobs.size){event.preventDefault();event.returnValue='';}});
    return {attach};
  }
  const api={addedImage,applySaved,uploadOnce,install};
  if(typeof module!=='undefined'&&module.exports)module.exports=api;else root.XiaoluHeliosUpload=api;
})(typeof window==='undefined'?globalThis:window);
