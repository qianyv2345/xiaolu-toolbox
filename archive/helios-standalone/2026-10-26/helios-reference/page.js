(() => {
  'use strict';
  if(window.__xiaoluTableRefPage)return;window.__xiaoluTableRefPage=true;
  const channel='xiaolu-table-reference-v1',core=window.XiaoluRefCore;let busy=false,uncertain=false,stopRequested=false;
  function client(){
    for(const button of [...document.querySelectorAll('button')].slice(0,10)){
      for(let f=button[Object.keys(button).find(k=>k.startsWith('__reactFiber$'))];f;f=f.return){const v=f.memoizedProps?.value;if(v?.getQueryCache&&v?.setQueryData)return v;}
    }
    throw Error('网页尚未加载完成，请打开分镜工作台后重试');
  }
  function context(){
    const project=window.XiaoluHeliosProject?.id()||location.pathname.match(/^\/projects\/([\w-]+)\/?$/)?.[1];if(!project)throw Error('请打开 Helios 项目分镜工作台');
    const qc=client(),queries=qc.getQueryCache().getAll();
    const active=queries.filter(q=>q.queryKey[0]==='clips'&&q.getObserversCount()>0&&Array.isArray(q.state.data));
    if(active.length!==1)throw Error('请打开一个剧集的分镜工作台，等待分镜加载');
    const chapter=active[0].queryKey[1],chapters=qc.getQueryData(['chapters',project]);
    const c=chapters?.find(c=>c.id===chapter&&c.project_id===project);if(!c)throw Error('无法确认当前项目和集数');
    return {qc,project,chapter,episode:c.chapter_number,clips:active[0].state.data,path:location.pathname};
  }
  function catalogue(ctx){
    const get=key=>ctx.qc.getQueryData([key,ctx.project]);
    const chars=get('characters'),locations=get('locations'),items=get('items'),boards=get('project-lookboards')?.items;
    if(![chars,locations,items,boards].every(Array.isArray))throw Error('素材目录尚未完整加载，请打开网站“引用”窗口再关闭，然后重试');
    const hasImage=o=>!!(o.img_url||o.asset_uri||o.original_url||(o.images||[]).some(i=>i.url||i.asset_uri));
    const out=[];
    const push=(ref,label,usable)=>out.push({key:core.refKey(ref),name:ref.name,label,usable,ref});
    for(const c of chars){
      if(c.project_id!==ctx.project)continue;
      push({type:'character',id:c.id,name:c.name},'主形象',hasImage(c));
      for(const b of boards.filter(b=>b.character_id===c.id))push({type:'character',id:c.id,name:c.name,lookboardId:b.id,lookboard:b.label||b.scene_title||''},b.label||b.scene_title||'未命名造型',!!(b.panel_img_url||b.panel_img_url_full));
      for(const [idx,o]of (c.outfits||[]).entries())push({type:'character',id:c.id,name:c.name,outfitIdx:idx,outfit:o.name||o.label||''},o.name||o.label||'旧版造型'+(idx+1),hasImage(o));
    }
    for(const [type,list]of [['location',locations],['item',items]])for(const c of list){if(c.project_id===ctx.project)push({type,id:c.id,name:c.name},'',hasImage(c));}
    return out;
  }
  async function request(method,path,body){
    const token=JSON.parse(localStorage.getItem('helios-auth')||'{}').state?.token;if(!token)throw Error('请先登录 Helios');
    const controller=new AbortController(),timer=setTimeout(()=>controller.abort(),25000);
    try{
      const r=await fetch('https://helios-srv.crazytalkai.com:8080'+path,{method,credentials:'include',redirect:'error',signal:controller.signal,headers:{Authorization:'Bearer '+token,'Content-Type':'application/json'},body:body===undefined?undefined:JSON.stringify(body)});
      if(!r.ok){const error=Error('Helios 返回 HTTP '+r.status);error.status=r.status;throw error;}return r.status===204?{}:await r.json();
    }finally{clearTimeout(timer);}
  }
  async function snapshot(payload={}){
    let ctx=context();
    if(payload.fresh){const project=ctx.project,chapter=ctx.chapter;
      const result=await request('GET','/api/v1/chapters/'+chapter+'/clips');
      ctx=context();if(ctx.project!==project||ctx.chapter!==chapter)throw Error('项目或集数已切换，请等待自动刷新');
      if(!Array.isArray(result.clips)||result.clips.some(c=>c.chapter_id!==chapter))throw Error('分镜数据与当前集数不一致');
      ctx.qc.setQueryData(['clips',chapter],result.clips);ctx.clips=result.clips;
    }
    const catalog=catalogue(ctx),projectName=ctx.qc.getQueryData(['projects',ctx.project])?.name||ctx.project;
    return {project:ctx.project,projectName,chapter:ctx.chapter,episode:ctx.episode,catalog,clips:ctx.clips.map(c=>({id:c.id,version:c.version,number:c.clip_number,status:c.generation_status,prompt:String(c.prompt||''),refCount:(c.detected_refs||[]).filter(r=>['character','location','item'].includes(r.type)).length})),uncertain};
  }
  async function save(payload){
    if(busy||uncertain)throw Error(uncertain?'上一项保存结果待确认，请刷新网页核对后再操作':'已有引用任务正在执行');
    const initial=context();if(payload.project!==initial.project||payload.chapter!==initial.chapter)throw Error('项目或集数已切换，请重新预览');
    const mode=payload.mode||'add';if(!['add','clear'].includes(mode))throw Error('未知引用操作');
    if(mode==='clear'&&payload.keys?.length)throw Error('清空操作不能同时添加素材');
    if(!Array.isArray(payload.keys)||!Array.isArray(payload.targets)||payload.targets.length>100||payload.keys.length>100)throw Error('请最多选择100项素材和100条分镜');
    const available=mode==='clear'?[]:catalogue(initial),refs=payload.keys.map(k=>{const hit=available.find(c=>c.key===k&&c.usable);if(!hit)throw Error('所选素材已变化或无图片，请重新预览');return hit.ref;});
    const expected=payload.targets.map(t=>{const clip=initial.clips.find(c=>c.id===t.id);if(!clip||clip.version!==t.version)throw Error('分镜版本已变化，请重新预览');return {id:t.id,version:t.version};});
    const assertContext=()=>{const now=context();if(now.project!==initial.project||now.chapter!==initial.chapter)throw Error('项目或集数已切换，已停止');};
    const path='/api/v1/chapters/'+initial.chapter+'/clips';busy=true;stopRequested=false;
    try{
      const results=await core.apply({targets:expected,refs,mode,shouldStop:()=>stopRequested,assertContext,read:async()=>{
        assertContext();const data=await request('GET',path);if(!Array.isArray(data.clips)||data.clips.some(c=>c.chapter_id!==initial.chapter))throw Error('分镜数据与当前集数不一致');return data.clips;
      },write:(id,body)=>request('PUT',path+'/'+id,body),onSaved:clips=>initial.qc.setQueryData(['clips',initial.chapter],clips)});
      uncertain=results.some(r=>r.uncertain);return {results,uncertain};
    }finally{busy=false;}
  }
  window.addEventListener('message',async event=>{
    if(event.source!==window||event.origin!==location.origin||event.data?.channel!==channel||event.data.direction!=='panel')return;
    const {id,operation,payload}=event.data;if(typeof id!=='string'||id.length>100)return;
    try{const data=operation==='snapshot'?await snapshot(payload):operation==='apply'?await save(payload):operation==='stop'?(stopRequested=true,{stopping:busy}):(()=>{throw Error('未知操作');})();window.postMessage({channel,direction:'page',id,ok:true,data},location.origin);}
    catch(e){window.postMessage({channel,direction:'page',id,ok:false,error:e.name==='AbortError'?'请求超时，请核对网站引用状态后再操作':e.message},location.origin);}
  });
})();
