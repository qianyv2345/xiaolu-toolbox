(function(root){
  'use strict';
  async function refresh(qc,projectId,chapterId){
    // The missing-image warning has its own query, separate from the clips list.
    // Invalidate it rather than clearing warnings: genuine missing assets must
    // remain visible, and late diagnostics must be recomputed from saved refs.
    const keys=[['project-clips',projectId],['chapters',projectId],
      ['chapter-missing-refs',chapterId],['characters',projectId],['project-lookboards',projectId]];
    return Promise.allSettled(keys.map(queryKey=>Promise.resolve().then(()=>qc.invalidateQueries({queryKey}))));
  }
  const api={refresh};
  if(typeof module!=='undefined'&&module.exports)module.exports=api;else root.XiaoluHeliosCopyCache=api;
})(typeof window==='undefined'?globalThis:window);
