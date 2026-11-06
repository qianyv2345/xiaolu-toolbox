(() => {
  'use strict';
  if(window.__xiaoluHeliosDownload)return;window.__xiaoluHeliosDownload=true;
  const channel='xiaolu-helios-download-v1';let config={enabled:false},includeExisting=false,lastError='',cursor=0,lastActive=null,lastBackground=0;
  const watched=new Map(),running=new Set(),lastCheck=new Map();
  function numbering(prompt){
    const first=String(prompt||'').trimStart().split(/\r?\n/,1)[0].trim();
    const header=first.startsWith('【')&&first.endsWith('】')?first.slice(1,-1).trim():first;
    const match=header.match(/^提示词编号\s*[:：]\s*([0-9]{1,5}-[0-9]{1,5}[A-Za-z]?)\s*$/);
    return {shotNumber:match?match[1]:'',numberError:!match&&/^(?:【)?提示词编号/.test(first)?'编号格式错误，请写 提示词编号：59-03':''};
  }
  function post(type,payload){window.postMessage({channel,direction:'page',type,payload},location.origin);}
  function client(){
    for(const button of [...document.querySelectorAll('button')].slice(0,8)){
      let f=button[Object.keys(button).find(k=>k.startsWith('__reactFiber$'))];
      for(;f;f=f.return){let value=f.memoizedProps?.value;if(value?.getQueryCache)return value;}
    }
  }
  window.addEventListener('message',event=>{
    if(event.source!==window||event.origin!==location.origin||event.data?.channel!==channel||event.data.direction!=='extension')return;
    if(event.data.type==='config'){if(config.project!==event.data.payload?.project){watched.clear();lastCheck.clear();lastActive=null;}config=event.data.payload||{};for(const [id,episode]of Object.entries(config.watched||{}))watched.set(Number(id),episode);}
    if(event.data.type==='existing'){includeExisting=true;lastCheck.clear();}
    if(event.data.type==='result'){
      lastError=event.data.payload?.ok?'':event.data.payload?.error||'联动失败';
      if(event.data.payload?.ok&&event.data.payload?.includeExisting)includeExisting=false;
    }
  });
  async function scan(project,chapter,backfill){
    if(running.has(chapter.id))return;
    running.add(chapter.id);lastCheck.set(chapter.id,Date.now());
    try{
      const token=JSON.parse(localStorage.getItem('helios-auth')||'{}').state?.token;if(!token)return;
      const response=await fetch(`https://helios-srv.crazytalkai.com:8080/api/v1/chapters/${chapter.id}/clips`,{headers:{Authorization:'Bearer '+token},credentials:'include',signal:AbortSignal.timeout(12000)});
      if(!response.ok)throw Error('视频状态读取失败 HTTP '+response.status);
      const data=await response.json();if(!Array.isArray(data.clips))throw Error('分镜列表格式变化');
      if(!config.enabled||config.project!==project)return;
      post('scan',{namingVersion:2,chapter:chapter.id,episode:chapter.chapter_number,includeExisting:backfill,clips:data.clips.map(c=>({id:c.id,order:c.sort_order,status:c.generation_status,...numbering(c.prompt),url:c.generation_status==='completed'?c.video_url:''}))});
    }catch(e){lastError=e.message;post('error',{message:lastError});}finally{running.delete(chapter.id);}
  }
  async function tick(){
    const project=window.XiaoluHeliosProject?.id()||location.pathname.match(/^\/projects\/([\w-]+)\/?$/)?.[1];
    if(!config.enabled||project!==config.project)return;
    const qc=client();if(!qc)return;
    const queries=qc.getQueryCache().getAll();
    const chapters=queries.find(q=>q.queryKey[0]==='chapters'&&q.queryKey[1]===project)?.state.data;
    if(!Array.isArray(chapters))return;
    const activeQuery=queries.find(q=>q.queryKey[0]==='clips'&&q.getObserversCount()>0&&Array.isArray(q.state.data)&&chapters.some(c=>c.id===q.queryKey[1]));
    const active=chapters.find(c=>c.id===activeQuery?.queryKey[1]),now=Date.now(),tasks=[];
    const changed=active?.id!==lastActive;lastActive=active?.id;
    if(active){
      watched.set(active.id,active.chapter_number);
      if(changed||now-(lastCheck.get(active.id)??-Infinity)>=5000)tasks.push(scan(project,active,includeExisting));
    }
    const others=[...watched.keys()].filter(id=>id!==active?.id&&chapters.some(c=>c.id===id));
    // One background lane cannot delay the active chapter, even on a slow response.
    if(others.length&&now-lastBackground>=5000&&![...running].some(id=>id!==active?.id)){
      lastBackground=now;const id=others[cursor++%others.length];tasks.push(scan(project,chapters.find(c=>c.id===id),false));
    }
    await Promise.all(tasks);
  }
  // Only a diagnostic getter is exposed; credentials and prompts never cross
  // the page/extension boundary.
  window.XiaoluHeliosDownloadStatus=()=>({enabled:!!config.enabled,chapters:watched.size,error:lastError});
  post('ready',{});setInterval(tick,1000);
})();
