(() => {
  'use strict';
  if(window.__xiaoluHeliosDownload)return;window.__xiaoluHeliosDownload=true;
  const channel='xiaolu-helios-download-v1';let config={enabled:false},running=false,includeExisting=false,lastError='',cursor=0;
  const watched=new Map();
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
    if(event.data.type==='config'){if(config.project!==event.data.payload?.project)watched.clear();config=event.data.payload||{};for(const [id,episode]of Object.entries(config.watched||{}))watched.set(Number(id),episode);}
    if(event.data.type==='existing')includeExisting=true;
    if(event.data.type==='result'){
      lastError=event.data.payload?.ok?'':event.data.payload?.error||'联动失败';
      if(event.data.payload?.ok)includeExisting=false;
    }
  });
  async function tick(){
    const project=window.XiaoluHeliosProject?.id()||location.pathname.match(/^\/projects\/([\w-]+)\/?$/)?.[1];
    if(!config.enabled||project!==config.project||running)return;running=true;
    try{
      const qc=client();if(!qc)return;
      const queries=qc.getQueryCache().getAll();
      const chapters=queries.find(q=>q.queryKey[0]==='chapters'&&q.queryKey[1]===project)?.state.data;
      if(!Array.isArray(chapters))return;
      const active=queries.find(q=>q.queryKey[0]==='clips'&&q.getObserversCount()>0&&Array.isArray(q.state.data));
      if(active){const chapter=chapters.find(c=>c.id===active.queryKey[1]);if(chapter)watched.set(chapter.id,chapter.chapter_number);}
      const selected=includeExisting&&active?active.queryKey[1]:[...watched.keys()][cursor++%Math.max(1,watched.size)];
      const chapter=chapters.find(c=>c.id===selected);if(!chapter)return;
      const token=JSON.parse(localStorage.getItem('helios-auth')||'{}').state?.token;if(!token)return;
      const response=await fetch(`https://helios-srv.crazytalkai.com:8080/api/v1/chapters/${chapter.id}/clips`,{headers:{Authorization:'Bearer '+token},credentials:'include',signal:AbortSignal.timeout(12000)});
      if(!response.ok)throw Error('视频状态读取失败 HTTP '+response.status);
      const data=await response.json();if(!Array.isArray(data.clips))throw Error('分镜列表格式变化');
      post('scan',{namingVersion:2,chapter:chapter.id,episode:chapter.chapter_number,includeExisting,clips:data.clips.map(c=>({id:c.id,order:c.sort_order,status:c.generation_status,...numbering(c.prompt),url:c.generation_status==='completed'?c.video_url:''}))});
    }catch(e){lastError=e.message;post('error',{message:lastError});}finally{running=false;}
  }
  // Only a diagnostic getter is exposed; credentials and prompts never cross
  // the page/extension boundary.
  window.XiaoluHeliosDownloadStatus=()=>({enabled:!!config.enabled,chapters:watched.size,error:lastError});
  post('ready',{});setInterval(tick,5000);
})();
