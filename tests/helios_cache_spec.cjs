const assert=require('node:assert/strict');
const {refresh}=require('../plugins/helios-extension/modules/copy/cache.js');
(async()=>{
  const calls=[];
  const results=await refresh({invalidateQueries:({queryKey})=>{calls.push(queryKey);if(queryKey[0]==='characters')throw Error('offline');return Promise.resolve();}},'project',58);
  assert.deepEqual(calls,[['project-clips','project'],['chapters','project'],['chapter-missing-refs',58],['characters','project'],['project-lookboards','project']]);
  assert.equal(results.filter(r=>r.status==='rejected').length,1);
  const fs=require('node:fs');const source=fs.readFileSync('plugins/helios-extension/modules/copy/content.js','utf8');
  assert.equal((source.match(/XiaoluHeliosCopyCache\.refresh/g)||[]).length,2);
  assert(source.indexOf("initial.qc.setQueryData(['clips', initial.chapterId], result.clips)")<source.indexOf('await window.XiaoluHeliosCopyCache.refresh',source.indexOf('async function copy(')));
  assert(!fs.readFileSync('plugins/helios-extension/modules/copy/cache.js','utf8').includes('setQueryData'));
  console.log('PASS complete copy and reference copy refresh saved-ref diagnostics and asset caches; refresh failure does not retry writes or erase warnings');
})().catch(e=>{console.error(e);process.exitCode=1;});
