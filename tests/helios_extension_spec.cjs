const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const root=path.resolve('outputs/current/helios-extension-'+JSON.parse(fs.readFileSync('plugins/helios-extension/manifest.json','utf8')).version),manifest=JSON.parse(fs.readFileSync(path.join(root,'manifest.json'),'utf8'));
const project='c0a24d83-1de0-49da-8745-327693e6a61f',url='https://helios-web.crazytalkai.com/projects/'+project;
const shared=require('../plugins/helios-extension/project.js');
assert.equal(shared.fromURL(url),project);assert.equal(shared.fromURL('https://example.com/projects/'+project),'');assert.equal(shared.fromURL(url+'/other'),'');
assert.equal(manifest.name,'Helios 功能扩展');assert.deepEqual(manifest.permissions,['storage','activeTab']);
const entries=manifest.content_scripts.flatMap(s=>s.js);assert.equal(entries.length,new Set(entries).size);
for(const group of manifest.content_scripts){
  const window={location:{href:url},__xiaoluHeliosCopyLoaded:true,__xiaoluHeliosDownload:true,addEventListener(){},postMessage(){}};
  const chrome={runtime:{sendMessage:async()=>({ok:true,project,enabled:false}),onMessage:{addListener(){}}},storage:{onChanged:{addListener(){}}}};
  const context={window,URL,chrome,TextDecoder,TextEncoder,Uint8Array,ArrayBuffer,DataView,Blob,setInterval(){},document:{getElementById:()=>({})},location:{origin:'https://helios-web.crazytalkai.com',pathname:'/projects/'+project}};
  for(const file of group.js)vm.runInNewContext(fs.readFileSync(path.join(root,file),'utf8'),context,{filename:file});
  assert.equal(typeof window.XiaoluRefCore.detect,'function');
  if(group.world==='MAIN'){assert.equal(window.XiaoluHeliosProject.id(),project);assert(window.XiaoluHeliosCopyCore);assert(window.XiaoluHeliosReferences);assert(window.__xiaoluTableRefPage);}
  else {assert.equal(typeof window.XiaoluRefFile.readXLSX,'function');assert.equal(typeof window.XiaoluSelectUI.install,'function');assert.equal(typeof window.XiaoluHeliosDownloadUI.mount,'function');}
}
const store={project,token:'private-local-token',enabled:true,watched:{}};let listener;const requests=[],messages=[];
const chrome={runtime:{id:'extension-test',onMessage:{addListener:f=>listener=f}},storage:{local:{get:async keys=>typeof keys==='string'?{[keys]:store[keys]}:Object.fromEntries(keys.map(k=>[k,store[k]])),set:async v=>Object.assign(store,v)}},tabs:{query:async()=>[{id:1,url}],sendMessage:async(...v)=>messages.push(v)}};
const sandbox=vm.createContext({chrome,URL,AbortSignal,setTimeout,Uint8Array,crypto:require('node:crypto').webcrypto,fetch:async(url,options)=>{requests.push({url,options});return {ok:true,json:async()=>({ok:true,namingVersion:2,project,enabled:true,root:'test-root',queued:0,completed:0,failed:0})};}});
sandbox.importScripts=(...files)=>files.forEach(f=>vm.runInContext(fs.readFileSync(path.join(root,f),'utf8'),sandbox,{filename:f}));
vm.runInContext(fs.readFileSync(path.join(root,'background.js'),'utf8'),sandbox);
const call=(message,sender={id:chrome.runtime.id,tab:{id:1,url}})=>new Promise(resolve=>listener(message,sender,resolve));
(async()=>{
 let r=await call({type:'status'});assert(r.ok);assert.equal(r.project,project);assert.equal(r.activeProject,project);assert(!JSON.stringify(r).includes(store.token));
 r=await call({type:'config'});assert.equal(r.project,project);assert.equal(r.enabled,true);
 r=await call({type:'existing'});assert(r.ok);assert.equal(messages[0][1].type,'existing');
 r=await call({type:'open-panel'});assert(r.ok);assert.equal(messages[1][1].type,'open-panel');
 r=await call({type:'toggle',enabled:false});assert(r.ok);assert.equal(store.enabled,false);
 r=await call({type:'toggle',enabled:true},{id:chrome.runtime.id,tab:{id:2,url:'https://helios-web.crazytalkai.com/projects/another'}});assert(!r.ok);assert.equal(store.enabled,false);
 r=await call({type:'status'},{id:chrome.runtime.id,tab:{url:'https://example.com'}});assert(!r.ok);
 r=await call({type:'status'},{id:'wrong',tab:{url}});assert(!r.ok);
 assert(requests.every(r=>r.url.startsWith('http://127.0.0.1:18797/')));
 console.log('PASS unified installed manifest/worlds/shared project, popup + page controls, no token disclosure, wrong project/site/origin guards');
})().catch(e=>{console.error(e);process.exitCode=1;});
