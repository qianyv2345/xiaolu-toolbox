// Isolated Chromium + real DOM/File/parser + local C# store. No Helios requests.
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const {spawn}=require('node:child_process'),{once}=require('node:events');
const {chromium}=require('playwright');
const project='c0a24d83-1de0-49da-8745-327693e6a61f';
(async()=>{
 const folder=path.resolve('work/library-browser-'+Date.now());
 const server=spawn(path.resolve('work/HeliosDownloadsSpec.exe'),[folder,'--serve'],{windowsHide:true,stdio:['pipe','pipe','inherit']});let browser;
 try{
  const token=await new Promise((resolve,reject)=>{let text='';server.on('error',reject);server.stdout.on('data',b=>{text+=b;if(text.includes('\n'))resolve(JSON.parse(text.split('\n')[0]).token);});});
  const root=path.join(folder,'state','Helios顺场表');fs.mkdirSync(root,{recursive:true});
  const fixture=process.argv[2],ext=fixture?'.xlsx':'.csv',revision='b'.repeat(32),bytes=fixture?fs.readFileSync(fixture):Buffer.from('道具名称,出现集数\n杯子,1-1');
  fs.writeFileSync(path.join(root,project+'-'+revision+ext),bytes);
  fs.writeFileSync(path.join(root,project+'.json'),JSON.stringify({project,name:'离线测试剧',version:'initial',source:{revision,file:'顺场表'+ext,extension:ext,bytes:bytes.length},state:{}}));
  browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
  const context=await browser.newContext({serviceWorkers:'block'});
  await context.route('**/*',route=>route.abort());
  await context.route('https://helios-web.crazytalkai.com/projects/'+project,route=>route.fulfill({contentType:'text/html',body:'<!doctype html><title>离线顺场表恢复测试</title>'}));
  await context.exposeFunction('__desktopMessage',async message=>{
   const route={'reference-load':'load','reference-chunk':'chunk','reference-save':'save'}[message.type];assert(route);
   const response=await fetch('http://127.0.0.1:18801/reference/'+route,{method:'POST',headers:{Origin:'chrome-extension://'+'a'.repeat(32),'X-Xiaolu-Token':token,'Content-Type':'application/json'},body:JSON.stringify(message.payload)});return response.json();
  });
  await context.addInitScript(({project})=>{
   window.libraryStore={};window.chrome={runtime:{sendMessage:message=>window.__desktopMessage(message)},storage:{local:{get:async k=>({[k]:structuredClone(window.libraryStore[k])}),set:async v=>Object.assign(window.libraryStore,structuredClone(v))}}};
   window.addEventListener('message',event=>{const m=event.data;if(m?.direction!=='panel')return;window.postMessage({channel:m.channel,direction:'page',id:m.id,ok:true,data:{project,projectName:'离线测试剧',episode:1,chapter:1,clips:[{id:1,number:1,version:1,status:'draft',prompt:'杯子放在桌上',refCount:0}],catalog:[]}},location.origin);});
  },{project});
  const page=await context.newPage();const errors=[];page.on('pageerror',e=>errors.push(e.message));
  async function open(){await page.goto('https://helios-web.crazytalkai.com/projects/'+project);await page.addScriptTag({path:path.resolve('plugins/helios-extension/modules/reference/panel.js')});await page.locator('#open').click();await page.locator('#refresh').click();await page.waitForFunction(project=>window.libraryStore['xiaolu-ref-data:'+project]?.data?.rules?.length>0,project);await page.waitForFunction(()=>!document.querySelector('#xiaolu-table-reference').shadowRoot.querySelector('#refresh').disabled);}
  await open();let saved=JSON.parse(fs.readFileSync(path.join(root,project+'.json')));assert.equal(saved.state.table.data.rules[0].name,'杯子');assert(saved.state.table.source.sheets.length);
  await page.locator('.xl-select:has(#prompt-clip) .xl-select-button').click();await page.locator('.xl-select-option').filter({hasText:/^#1$/}).click();await page.locator('#sync-toolbox').click();await page.waitForFunction(()=>!document.querySelector('#xiaolu-table-reference').shadowRoot.querySelector('#sync-toolbox').disabled);
  saved=JSON.parse(fs.readFileSync(path.join(root,project+'.json')));assert.equal(saved.state.selections.views['1'].clip,'1');
  // Reload with an empty extension store: only desktop data remains.
  await open();assert.equal(await page.locator('#prompt-clip').inputValue(),'1');assert.equal(await page.evaluate(project=>window.libraryStore['xiaolu-ref-data:'+project].source.sheets[0].rows[1][0],project),'杯子');
  assert.deepEqual(errors,[]);console.log('PASS isolated browser '+ext+': chunked source, actual parser, durable backup, selected clip restore after empty-store reload; no website requests');
 }finally{if(browser)await browser.close();server.stdin.end('\n');await once(server,'exit');}
})().catch(error=>{console.error(error);process.exitCode=1;});
