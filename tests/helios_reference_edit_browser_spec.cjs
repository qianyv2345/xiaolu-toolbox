// Isolated Edge, simulated snapshots/backup, real packaged panel and dropdowns.
const assert=require('node:assert/strict'),path=require('node:path'),fs=require('node:fs');
const {chromium}=require('playwright');
const root=path.resolve('outputs/current/helios-extension-1.6.1');
(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'});
 try{
  const context=await browser.newContext();await context.route('**/*',r=>r.fulfill({contentType:'text/html',body:'<!doctype html><title>离线编辑保护检查</title>'}));
  const page=await context.newPage(),errors=[];page.on('pageerror',e=>errors.push(e.message));
  await page.goto('https://helios-web.crazytalkai.com/projects/test');
  await page.evaluate(()=>{
   window.store={};window.timers={};window.offset=0;window.loads=0;window.snapshotVersion=1;
   const now=Date.now;Date.now=()=>now()+window.offset;
   window.setInterval=(fn,ms)=>{window.timers[ms]=fn;return ms;};
   window.chrome={runtime:{getManifest:()=>({version:'1.6.1'}),onMessage:{addListener(){}},sendMessage:async()=>{
    window.loads++;if(window.holdBackup)await new Promise(resolve=>window.releaseBackup=resolve);
    return {ok:true,record:window.backupRecord||{version:'',state:{}}};
   }},storage:{onChanged:{addListener(){}},local:{get:async k=>({[k]:structuredClone(window.store[k])}),set:async v=>Object.assign(window.store,structuredClone(v))}}};
   window.addEventListener('message',event=>{const m=event.data;if(m?.direction!=='panel')return;
    const reply=()=>window.postMessage({channel:m.channel,direction:'page',id:m.id,ok:true,data:{project:'test',projectName:'离线测试',episode:1,chapter:1,clips:[{id:1,number:1,version:window.snapshotVersion,status:'draft',prompt:'杯子',refCount:0}],catalog:[]}},location.origin);
    if(window.holdSnapshot)window.releaseSnapshot=reply;else reply();
   });
  });
  await page.addScriptTag({path:path.join(root,'reference/panel.js')});
  await page.evaluate(()=>{
   window.XiaoluHeliosDownloadUI={mount:()=>({refresh(){}})};
   window.XiaoluHeliosAssetsUI={mount(){}};window.XiaoluHeliosMaterialUI={mount(){}};
  });
  await page.addScriptTag({path:path.join(root,'control.js')});
  assert.equal(await page.locator('.version').textContent(),JSON.parse(fs.readFileSync(path.join(root,'manifest.json'))).version);
  const idle=()=>page.waitForFunction(()=>!document.querySelector('#xiaolu-table-reference').shadowRoot.querySelector('#refresh').disabled);
  await page.locator('#open').click();await idle();
  await page.locator('#file').setInputFiles({name:'道具.csv',mimeType:'text/csv',buffer:Buffer.from('道具名称,出现集数,备用集数\n杯子,1-1,1-2')});await idle();
  await page.locator('#mapping-details > summary').click();
  const scope=page.locator('#mapping label').filter({hasText:'适用集数'}).locator('select');
  async function choose(value){await scope.evaluate((n,v)=>{n.value=v;n.dispatchEvent(new Event('change',{bubbles:true}));},value);}
  await choose('2');const before=await page.evaluate(()=>window.loads);
  await page.evaluate(async()=>{window.offset+=16000;await window.timers[3000]();window.timers[15000]();});
  assert.equal(await scope.inputValue(),'2');assert.equal(await page.evaluate(()=>window.loads),before);
  await page.locator('#refresh').click();await idle();assert.equal(await scope.inputValue(),'2');
  await page.locator('#parse').click();await idle();
  assert.equal(await page.evaluate(()=>window.store['xiaolu-ref-data:test'].mapping.mappings[0].columns.scope),2);
  // A snapshot already in flight must not reload the newly edited mapping.
  await page.evaluate(()=>{window.holdSnapshot=true;window.snapshotVersion++;window.timers[3000]();});
  await page.waitForFunction(()=>!!window.releaseSnapshot);await choose('1');
  await page.evaluate(()=>{window.holdSnapshot=false;window.releaseSnapshot();});
  await page.waitForFunction(()=>document.querySelector('#xiaolu-table-reference').shadowRoot.querySelector('#status').textContent.includes('尚未保存'));
  assert.equal(await scope.inputValue(),'1');await page.locator('#parse').click();await idle();
  // Opening a dropdown pauses polling without destroying its DOM or keyboard state.
  const button=scope.locator('..').locator('.xl-select-button');await button.click();
  await page.evaluate(async()=>{window.offset+=16000;await window.timers[3000]();window.timers[15000]();});
  assert.equal(await button.getAttribute('aria-expanded'),'true');await button.press('Escape');
  await button.click();await button.press('End');await button.press('Enter');assert.equal(await scope.inputValue(),'2');
  await page.locator('#parse').click();await idle();
  // Backup request may also finish after editing started.
  await page.evaluate(()=>{window.backupRecord={version:'remote-v2',state:{table:structuredClone(window.store['xiaolu-ref-data:test'])}};window.offset+=16000;window.holdBackup=true;window.timers[15000]();});
  await page.waitForFunction(()=>!!window.releaseBackup);await choose('1');
  await page.evaluate(()=>{window.holdBackup=false;window.releaseBackup();});
  await page.waitForFunction(()=>document.querySelector('#xiaolu-table-reference').shadowRoot.querySelector('#library-status').textContent.includes('已连接'));
  assert.equal(await scope.inputValue(),'1');
  await page.locator('#parse').click();await idle();
  const loads=await page.evaluate(()=>window.loads);
  await page.evaluate(async()=>{window.offset+=16000;await window.timers[3000]();});
  assert((await page.evaluate(()=>window.loads))>loads,'refresh resumes after parsing');
  await page.setViewportSize({width:390,height:844});
  await page.emulateMedia({reducedMotion:'reduce'});assert.equal(await scope.inputValue(),'1');
  fs.mkdirSync('work/helios-edit-check',{recursive:true});await page.screenshot({path:'work/helios-edit-check/narrow.png'});
  assert.deepEqual(errors,[]);
  console.log('PASS packaged panel: manifest version, dirty columns, automatic/manual refresh, in-flight snapshot/backup, dropdown/keyboard, save/resume, narrow reduced-motion layout; simulated APIs only');
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
