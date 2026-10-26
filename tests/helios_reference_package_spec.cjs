const fs=require('node:fs'),path=require('node:path'),vm=require('node:vm'),assert=require('node:assert/strict');
const root=path.resolve(__dirname,'../plugins/helios-extension/modules/reference');
const manifest={content_scripts:[{world:'MAIN',js:['bridge.js']},{js:['panel.js']}]};
const paths=manifest.content_scripts.flatMap(s=>s.js);
assert.equal(new Set(paths).size,paths.length,'Execution worlds must have distinct entrypoints');
for(const script of manifest.content_scripts){
  const window={addEventListener(){}};
  const context={window,TextDecoder,TextEncoder,Uint8Array,ArrayBuffer,DataView,Blob,
    document:{getElementById:()=>({})}};
  for(const file of script.js)vm.runInNewContext(fs.readFileSync(path.join(root,file),'utf8'),context,{filename:file});
  assert.equal(typeof window.XiaoluRefCore?.detect,'function');
  const sheets=[{name:'道具表',rows:[['道具名称','出现集数'],['杯子','61-2']]}];
  const mappings=sheets.map(window.XiaoluRefCore.detect);
  assert.equal(mappings[0].type,'item');
  if(script.world==='MAIN')assert(window.__xiaoluTableRefPage);
  else {
    assert.equal(typeof window.XiaoluRefFile?.readXLSX,'function');assert.equal(typeof window.XiaoluSelectUI?.install,'function');
    assert.equal(window.XiaoluRefFile.parseDelimited('名称,场次\n杯子,61-2',',')[1][0],'杯子');
  }
}
console.log('PASS packaged MAIN and ISOLATED entrypoints independently expose parser; sheet detection and CSV work');
