const assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const {spawn}=require('node:child_process');
const {once}=require('node:events');
(async()=>{
  const folder=path.resolve('work/helios-http-'+Date.now());
  const process=spawn(path.resolve('work/HeliosDownloadsSpec.exe'),[folder,'--serve'],{windowsHide:true,stdio:['pipe','pipe','inherit']});
  try{
    let output='';const firstLine=new Promise((resolve,reject)=>{process.stdout.on('data',chunk=>{output+=chunk;if(output.includes('\n'))resolve(output.split('\n')[0]);});process.on('error',reject);});
    const {token}=JSON.parse(await firstLine),origin='chrome-extension://'+'a'.repeat(32),base='http://127.0.0.1:18801';
    const request=async(route,body,headers={})=>fetch(base+route,{method:body===undefined?'GET':'POST',headers:{Origin:origin,'X-Xiaolu-Token':token,'Content-Type':'application/json',...headers},body:body===undefined?undefined:JSON.stringify(body)});
    assert.equal((await request('/status',undefined,{'X-Xiaolu-Token':'wrong'})).status,403);
    assert.equal((await request('/status',undefined,{Origin:'https://helios-web.crazytalkai.com'})).status,403);
    const preflight=await fetch(base+'/scan',{method:'OPTIONS',headers:{Origin:origin,'Access-Control-Request-Headers':'x-xiaolu-token,content-type'}});assert.equal(preflight.status,200);assert.equal(preflight.headers.get('access-control-allow-origin'),origin);
    const store={},events=[];let listener;
    const chrome={runtime:{id:'a'.repeat(32),onMessage:{addListener:f=>listener=f}},storage:{local:{get:async keys=>typeof keys==='string'?{[keys]:store[keys]}:Object.fromEntries(keys.map(k=>[k,store[k]])),set:async value=>Object.assign(store,value)}},tabs:{query:async()=>[{id:1,url:'https://helios-web.crazytalkai.com/projects/c0a24d83-1de0-49da-8745-327693e6a61f'}],sendMessage:async(...args)=>events.push(args)}};
    let oldDesktop=false,scanRequests=0;
    vm.runInNewContext(fs.readFileSync('plugins/helios-extension/modules/download/background.js','utf8'),{chrome,URL,AbortSignal,crypto:require('node:crypto').webcrypto,Uint8Array,setTimeout,fetch:async(url,options)=>{
      if(url.endsWith('/scan'))scanRequests++;
      // Model actual Chromium extension behavior: GET has no Origin.
      const response=await fetch(url.replace(':18797',':18801'),{...options,headers:{...options.headers,...options.method==='POST'?{Origin:origin}:{}}});
      if(oldDesktop&&url.endsWith('/status')){const data=await response.json();delete data.namingVersion;return {ok:true,json:async()=>data};}return response;
    }});
    const call=(message,sender={id:chrome.runtime.id})=>new Promise(resolve=>listener(message,sender,resolve));
    const connect=await call({type:'connect'});assert.equal(connect.ok,true);assert.equal(connect.pending,true);
    for(let i=0;i<60&&!store.enabled;i++)await new Promise(r=>setTimeout(r,20));assert.equal(store.enabled,true);assert.equal(store.pendingPair,null);
    const sender={id:chrome.runtime.id,tab:{url:chrome.tabs.query? 'https://helios-web.crazytalkai.com/projects/c0a24d83-1de0-49da-8745-327693e6a61f':''}};
    const project=store.project;
    const snapshot={namingVersion:2,chapter:59,episode:59,clips:[{id:10,order:0,status:'completed',shotNumber:'59-03A',url:`https://helios.tos-cn-beijing.volces.com/projects/${project}/videos/run/file.mp4?secret=not-persisted`}]};
    assert.equal((await call({type:'scan',payload:{...snapshot,namingVersion:undefined}},sender)).ok,false);
    oldDesktop=true;const refused=await call({type:'scan',payload:snapshot},sender);assert.equal(refused.ok,false);assert(refused.error.includes('v6.4.10'));assert.equal(scanRequests,0);oldDesktop=false;
    assert.equal((await call({type:'scan',payload:snapshot},sender)).accepted,0);
    assert.equal((await call({type:'scan',payload:{...snapshot,includeExisting:true}},sender)).accepted,1);
    let status;for(let i=0;i<50;i++){status=await call({type:'status'});if(status.desktop.completed===1)break;await new Promise(r=>setTimeout(r,20));}
    assert.equal(status.desktop.completed,1);const files=fs.readdirSync(path.join(folder,'videos','59'));assert(files.some(n=>/^59-03A-01-[a-f0-9]{8}\.mp4$/.test(n)));
    const bad={...snapshot,clips:[{...snapshot.clips[0],id:11,shotNumber:''}]};const skipped=await call({type:'scan',payload:{...bad,includeExisting:true}},sender);assert.equal(skipped.accepted,0);assert.equal(skipped.skipped,1);assert(store.last.includes('跳过 1 个'));
    assert.equal((await call({type:'scan',payload:{...snapshot,includeExisting:true}},sender)).accepted,0);
    assert.equal((await call({type:'scan',payload:snapshot},{...sender,tab:{url:'https://example.com'}})).ok,false);
    await call({type:'toggle',enabled:false});assert.equal((await call({type:'scan',payload:snapshot},sender)).ok,false);
    assert.equal((await call({type:'existing'})).ok,false);await call({type:'toggle',enabled:true});await call({type:'existing'});assert.equal(events.length,1);
    const loaded=await call({type:'reference-load',payload:{project}},sender);assert(loaded.ok);assert.equal(loaded.record.project,project);
    const saved=await call({type:'reference-save',payload:{project,version:loaded.record.version,state:{table:{file:'表.csv',boundProject:project,data:{rules:[{name:'杯子'}]}}}}},sender);assert(saved.ok);assert(saved.record.version);
    const restored=await call({type:'reference-load',payload:{project}},sender);assert.equal(restored.record.state.table.file,'表.csv');
    const stale=await call({type:'reference-save',payload:{project,version:'',state:{names:{bad:true}}}},sender);assert(stale.conflict);
    assert.equal((await call({type:'reference-load',payload:{project:'d0a24d83-1de0-49da-8745-327693e6a61f'}},sender)).ok,false);
    assert.equal((await call({type:'reference-load',payload:{project}},{id:'b'.repeat(32),tab:sender.tab})).ok,false);
    assert.equal(store.token,token);assert(!JSON.stringify(store).includes('secret=not-persisted'));
    console.log('PASS actual loopback HTTP + extension worker: pairing, origin/token rejection, preflight, baseline, backfill, numeric folder, completed dedup, wrong-site/pause rejection, rescan signal, no signed URL persistence');
  }finally{process.stdin.end('\n');await once(process,'exit');}
})().catch(error=>{console.error(error);process.exitCode=1;});
