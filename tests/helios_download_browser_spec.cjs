// Real isolated Chromium extension + C# loopback server; no production project.
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const {spawn}=require('node:child_process'),{once}=require('node:events'),{chromium}=require('playwright');
(async()=>{
 const folder=path.resolve('work/download-browser-'+Date.now()),ext=path.join(folder,'extension');fs.mkdirSync(ext,{recursive:true});
 fs.writeFileSync(path.join(ext,'manifest.json'),JSON.stringify({manifest_version:3,name:'Offline Download Regression',version:'1.0',permissions:['storage','tabs'],host_permissions:['http://127.0.0.1:18801/*'],background:{service_worker:'worker.js'}}));
 fs.writeFileSync(path.join(ext,'worker.js'),fs.readFileSync('plugins/helios-extension/modules/download/background.js','utf8').replace('127.0.0.1:18797','127.0.0.1:18801'));
 const server=spawn(path.resolve('work/HeliosDownloadsSpec.exe'),[folder,'--serve'],{windowsHide:true,stdio:['pipe','pipe','inherit']});let context;
 try{
  await new Promise((resolve,reject)=>{let output='';server.on('error',reject);server.stdout.on('data',chunk=>{output+=chunk;if(output.includes('\n'))resolve();});});
  context=await chromium.launchPersistentContext(path.join(folder,'profile'),{executablePath:process.env.HELIOS_TEST_BROWSER||'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',headless:true,args:['--disable-extensions-except='+ext,'--load-extension='+ext]});
  const worker=context.serviceWorkers()[0]||await context.waitForEvent('serviceworker');
  const result=await worker.evaluate(async()=>{
   const project='c0a24d83-1de0-49da-8745-327693e6a61f',sender={id:chrome.runtime.id,tab:{url:'https://helios-web.crazytalkai.com/projects/'+project}};
   await handle({type:'connect'},sender);
   for(let i=0;i<100;i++){if((await chrome.storage.local.get('token')).token)break;await new Promise(r=>setTimeout(r,50));}
   const {token}=await chrome.storage.local.get('token');if(!token)throw Error('Pairing did not finish');
   const headers={'X-Xiaolu-Token':token,'Content-Type':'application/json'};
   const oldGet=await fetch('http://127.0.0.1:18801/status',{headers});
   const oldError=await oldGet.json();
   const status=await handle({type:'status'},sender);
   const snapshot={namingVersion:2,chapter:59,episode:59,clips:[{id:10,order:0,status:'completed',shotNumber:'59-03A',url:'https://helios.tos-cn-beijing.volces.com/projects/'+project+'/videos/run/test.mp4'}]};
   const baseline=await handle({type:'scan',payload:snapshot},sender);
   const backfill=await handle({type:'scan',payload:{...snapshot,includeExisting:true}},sender);
   let completed;for(let i=0;i<100;i++){completed=await handle({type:'status'},sender);if(completed.desktop.completed===1)break;await new Promise(r=>setTimeout(r,30));}
   const duplicate=await handle({type:'scan',payload:{...snapshot,includeExisting:true}},sender);
   const wrongToken=await fetch('http://127.0.0.1:18801/status',{method:'POST',headers:{...headers,'X-Xiaolu-Token':'wrong'},body:'{}'});
   return {oldCode:oldGet.status,oldError:oldError.error,status:status.desktop,baseline:baseline.accepted,backfill:backfill.accepted,completed:completed.desktop.completed,duplicate:duplicate.accepted,wrongToken:wrongToken.status};
  });
  assert.equal(result.oldCode,403);assert.equal(result.oldError,'仅接受浏览器扩展连接');assert.equal(result.status.ok,true);assert.equal(result.baseline,0);assert.equal(result.backfill,1);assert.equal(result.completed,1);assert.equal(result.duplicate,0);assert.equal(result.wrongToken,403);
  assert(fs.readdirSync(path.join(folder,'videos','59')).some(n=>/^59-03A-01-[a-f0-9]{8}\.mp4$/.test(n)));
  console.log('PASS real Edge extension: old GET rejection reproduced; POST status, pairing, baseline, completed backfill, dedup and token rejection; simulated MP4 transfer only');
 }finally{if(context)await context.close();server.stdin.end('\n');await once(server,'exit');}
})().catch(error=>{console.error(error);process.exitCode=1;});
