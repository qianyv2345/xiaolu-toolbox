(function(root,factory){
  const api=factory();
  if(typeof module==='object'&&module.exports)module.exports=api;
  else root.XiaoluHeliosSite=api;
})(typeof window==='undefined'?globalThis:window,()=>{
  'use strict';
  function label(button){
    return (button.getAttribute('aria-label')||button.textContent||'').trim();
  }
  function cards(doc){
    const found=new Set();
    for(const button of doc.querySelectorAll('button')){
      if(label(button)!=='生成视频')continue;
      let element=button.parentElement;
      for(let depth=0;element&&depth<10;depth++,element=element.parentElement){
        const names=Array.from(element.querySelectorAll('button'),label);
        // Keep the single-card boundary even when controls become icon-only.
        if(['插入','引用','站位图','参考视频','生成视频','删除'].every(n=>names.includes(n))&&
          names.filter(n=>n==='插入').length===1&&names.filter(n=>n==='生成视频').length===1){
          found.add(element);break;
        }
      }
    }
    return [...found];
  }
  return {label,cards};
});
