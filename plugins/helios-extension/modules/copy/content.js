(() => {
  'use strict';
  if (window.__xiaoluHeliosCopyLoaded) return;
  window.__xiaoluHeliosCopyLoaded = true;
  const core = window.XiaoluHeliosCopyCore;
  const notice = window.XiaoluHeliosCopyUI.createNotifier(document);
  const references = window.XiaoluHeliosReferences;
  let refDialogOpen = false;
  let busy = false, uncertain = false, scheduled = false;
  const stationUpload = window.XiaoluHeliosUpload.install({getContext:context,request,notice});
  function client() {
    const el = document.querySelector('#root')?.firstElementChild;
    let fiber = el?.[Object.keys(el).find(k => k.startsWith('__reactFiber$'))];
    for (; fiber; fiber = fiber.return) {
      const value = fiber.memoizedProps?.value;
      if (value && typeof value.getQueryCache === 'function' && typeof value.setQueryData === 'function') return value;
    }
    // The provider can sit below the root wrapper.
    for (const button of Array.from(document.querySelectorAll('button')).slice(0, 5)) {
      let f = button[Object.keys(button).find(k => k.startsWith('__reactFiber$'))];
      for (; f; f = f.return) {
        const v = f.memoizedProps?.value;
        if (v && typeof v.getQueryCache === 'function' && typeof v.setQueryData === 'function') return v;
      }
    }
    throw new Error('页面组件已变化，请联系更新插件');
  }
  function context() {
    const projectId = window.XiaoluHeliosProject?.id() || location.pathname.match(/^\/projects\/([\w-]+)\/?$/)?.[1];
    if (!projectId) throw new Error('请先打开项目分镜工作台');
    const qc = client();
    const queries = qc.getQueryCache().getAll().filter(q => q.queryKey[0] === 'clips' && q.getObserversCount() > 0 && Array.isArray(q.state.data));
    if (queries.length !== 1) throw new Error('无法唯一确定当前剧集，请等待分镜加载');
    const chapterId=queries[0].queryKey[1];
    const selector=Array.from(document.querySelectorAll('select')).find(s=>s.value===String(chapterId));
    const chapterLabel=selector?.selectedOptions?.[0]?.textContent||'当前集';
    return {qc, projectId, chapterId,chapterLabel, clips: queries[0].state.data, path: location.pathname};
  }
  function cards() {return window.XiaoluHeliosSite.cards(document);}
  async function request(method, path, body, options = {}) {
    const token = JSON.parse(localStorage.getItem('helios-auth') || '{}').state?.token;
    if (!token) throw new Error('登录状态不可用，请重新登录 Helios');
    const control = new AbortController(); const timer = setTimeout(() => control.abort(), options.timeoutMs || 25000);
    const abort=()=>control.abort();
    if(options.signal?.aborted)control.abort();else options.signal?.addEventListener('abort',abort,{once:true});
    try {
      const form=body instanceof FormData;
      const response = await fetch('https://helios-srv.crazytalkai.com:8080' + path, {
        method, credentials: 'include', redirect: 'error', signal: control.signal,
        headers: {Authorization: 'Bearer ' + token, ...form?{}:{'Content-Type':'application/json'}, 'Accept-Language': 'zh-CN'},
        body: body === undefined ? undefined : form ? body : JSON.stringify(body)
      });
      if (!response.ok) throw new Error(`Helios 返回 HTTP ${response.status}`);
      return response.status === 204 ? {} : await response.json();
    } finally {clearTimeout(timer);options.signal?.removeEventListener('abort',abort);}
  }
  function syncButtons() {
    for (const b of document.querySelectorAll('[data-xiaolu-copy],[data-xiaolu-ref-copy]')) b.disabled = busy || uncertain;
  }
  async function referenceCopy(sourceId,initial,anchor){
    if(busy||uncertain||refDialogOpen)return;
    refDialogOpen=true;
    const assertContext=()=>{const now=context();if(now.path!==initial.path||now.projectId!==initial.projectId||now.chapterId!==initial.chapterId)throw new Error('当前项目或剧集已切换，请重新打开引用复制');};
    try{
      assertContext();
      const chapterList=await references.chapters(request,initial.projectId);
      if(!chapterList.some(c=>c.id===initial.chapterId))throw new Error('当前集不属于此项目，请刷新后重试');
      const clips=await references.readClips(request,initial.chapterId);
      const source=clips?.find(c=>c.id===sourceId);if(!source)throw new Error('来源分镜不存在');
      assertContext();
      references.openDialog({source,clips,chapters:chapterList,anchor,loadClips:async chapterId=>{
        assertContext();if(!chapterList.some(c=>c.id===chapterId))throw new Error('所选集数不属于此项目');
        const rows=await references.readClips(request,chapterId);assertContext();return rows;
      },onClose:()=>{refDialogOpen=false;schedule();},onConfirm:async (selection,{isStopped,onProgress})=>{
        if(busy||uncertain)throw new Error('请先核对上一项操作结果');
        busy=true;syncButtons();
        try{
          let completed=0;
          const results=await references.transfer({request,projectId:initial.projectId,...selection,assertContext:()=>{assertContext();if(isStopped())throw new Error('已停止复制');},onTarget:(r,updated)=>{if(updated)initial.qc.setQueryData(['clips',selection.targetChapterId],updated);if(r.ok)onProgress(++completed);}});
          const failed=results.find(r=>!r.ok);
          if(failed){uncertain=!!failed.uncertain;throw new Error(`已完成 ${results.filter(r=>r.ok).length} 条；${failed.error}。未继续处理后续分镜。`);}
          const targetChapter=chapterList.find(c=>c.id===selection.targetChapterId);
          notice(`所选引用已复制到第 ${targetChapter.chapter_number} 集的 ${results.length} 条分镜（${results.filter(r=>r.skipped).length} 条已存在跳过），已回读核对。`);
        }finally{try{await window.XiaoluHeliosCopyCache.refresh(initial.qc,initial.projectId,selection.targetChapterId);}finally{busy=false;syncButtons();schedule();}}
      }});
    }catch(e){refDialogOpen=false;notice(e.message,{failed:true});}
  }
  async function copy(button, sourceId, initial) {
    if (busy || uncertain || refDialogOpen) return;
    busy = true; syncButtons();
    notice('正在复制提示词和引用，请稍候…', {pending: true});
    try {
      const result = await core.duplicate({request, projectId: initial.projectId, chapterId: initial.chapterId, sourceId,
        assertContext: () => {
          const now = context();
          if (now.path !== initial.path || now.chapterId !== initial.chapterId) throw new Error('当前项目或剧集已切换，复制已停止');
        }});
      initial.qc.setQueryData(['clips', initial.chapterId], result.clips);
      await window.XiaoluHeliosCopyCache.refresh(initial.qc,initial.projectId,initial.chapterId);
      notice(`已复制为分镜 #${result.number}，提示词和引用已回读核对。`);
    } catch (error) {
      uncertain = !!error.createStarted;
      const suffix = error.newId ? `\n已新建分镜 ID ${error.newId}，请刷新检查该条，避免重复复制。` : uncertain ? '\n新增请求已发出，结果待确认。请刷新检查后再操作。' : '';
      notice((error.name === 'AbortError' ? '请求超时' : error.message) + suffix, {failed: true});
      if (uncertain) initial.qc.invalidateQueries({queryKey: ['clips', initial.chapterId]});
    } finally {busy = false; syncButtons(); schedule();}
  }
  function scan() {
    scheduled = false;
    let current;
    try {current = context();} catch {return;}
    for (const card of cards()) {
      const number = Number(Array.from(card.querySelectorAll('span')).find(s => /^#\s*\d+$/.test(s.textContent.trim()))?.textContent.replace('#', '').trim());
      const matches = current.clips.filter(c => c.clip_number === number);
      if (matches.length !== 1) continue;
      const source = matches[0];
      stationUpload.attach(card,source,current);
      const anchor = Array.from(card.querySelectorAll('button')).find(b => window.XiaoluHeliosSite.label(b) === '编辑');
      if (!anchor) continue;
      // Copy remains available during video generation without changing native controls.
      const generating=['queued','generating','processing'].includes(source.generation_status);
      const nativeProps=anchor[Object.keys(anchor).find(k=>k.startsWith('__reactProps$'))];
      let readOnly=false;
      let fiber=anchor[Object.keys(anchor).find(k=>k.startsWith('__reactFiber$'))];
      for(;fiber;fiber=fiber.return){if(fiber.memoizedProps?.readOnly){readOnly=true;break;}}
      const canCopy=!readOnly&&(!anchor.disabled||(generating&&nativeProps&&!nativeProps.title));
      let button = card.querySelector('[data-xiaolu-copy]');
      if (!button) {
        button = window.XiaoluHeliosCopyUI.copyButton(document, anchor);
        anchor.after(button);
      }
      button.onclick = event => {event.preventDefault(); event.stopPropagation(); copy(button, source.id, current);};
      button.disabled = busy || uncertain || !canCopy;
      let refButton=card.querySelector('[data-xiaolu-ref-copy]');
      if(!refButton){refButton=window.XiaoluHeliosCopyUI.copyButton(document,anchor,'引用复制');button.after(refButton);}
      refButton.onclick=event=>{event.preventDefault();event.stopPropagation();referenceCopy(source.id,current,refButton);};
      refButton.disabled=busy||uncertain||!canCopy;
    }
  }
  function schedule() {if (!scheduled) {scheduled = true; setTimeout(scan, 300);}}
  new MutationObserver(records => {
    if (records.some(r => [...r.addedNodes, ...r.removedNodes].some(n => n.nodeType === 1 && !n.matches?.('[data-xiaolu-copy],[data-xiaolu-ref-copy],#xiaolu-copy-notice')))) schedule();
  }).observe(document.body, {childList: true, subtree: true});
  // Generation status may change without adding an element.
  setInterval(schedule,2000);
  scan();
})();
