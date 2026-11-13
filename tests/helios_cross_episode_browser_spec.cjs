// Installed extension in isolated Edge; every request is intercepted.
'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),{chromium}=require('playwright');
(async()=>{
  const work=path.resolve('work/reference-cross-browser-'+Date.now());fs.mkdirSync(work,{recursive:true});
  const version=JSON.parse(fs.readFileSync('plugins/helios-extension/manifest.json')).version,ext=path.resolve('outputs/current/helios-extension-'+version);
  const source={id:10,chapter_id:500,clip_number:1,version:3,prompt:'100集原文',duration:10,generation_status:'draft',scene_name:'长中文场次名称用于检查换行与目标定位',detected_refs:[{type:'character',id:1,name:'人物甲',lookboard:'夜装',lookboardId:11},{type:'character',id:1,name:'人物甲',lookboard:'日装',lookboardId:12},{type:'location',id:2,name:'大殿'},{type:'item',id:3,name:'宝剑'}],manual_refs:[{type:'image',name:'站位草图',asset_uri:'asset://station'}],dismissed_refs:[]};
  const target=(id,chapter_id,clip_number)=>({id,chapter_id,clip_number,version:1,prompt:'目标原文',duration:30,generation_status:'draft',detected_refs:[],manual_refs:[],dismissed_refs:[]});
  const db={500:[source,target(11,500,2)],501:[target(20,501,1),{...target(21,501,2),generation_status:'generating'},...Array.from({length:40},(_,i)=>target(22+i,501,3+i))],502:[],503:[]};
  const chapterRows=[100,101,102,103].map((n,i)=>({id:500+i,chapter_number:n,project_id:'p1'}));
  const calls=[],errors=[];let holdWrites=false,releaseWrite;
  const context=await chromium.launchPersistentContext(path.join(work,'profile'),{executablePath:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',headless:process.env.HELIOS_REF_HEADED!=='1',viewport:{width:1280,height:900},args:['--disable-extensions-except='+ext,'--load-extension='+ext]});
  try{
    await context.route('**/*',async route=>{
      const req=route.request(),url=new URL(req.url()),p=url.pathname,method=req.method();
      const headers={'Access-Control-Allow-Origin':'https://helios-web.crazytalkai.com','Access-Control-Allow-Credentials':'true','Access-Control-Allow-Headers':'authorization,content-type','Access-Control-Allow-Methods':'GET,PUT,OPTIONS'};
      if(method==='OPTIONS')return route.fulfill({status:204,headers});
      if(url.hostname==='helios-web.crazytalkai.com')return route.fulfill({contentType:'text/html; charset=utf-8',body:`<!doctype html><html lang="zh-CN"><meta charset="utf-8"><title>跨集引用复制 · 隔离模拟</title><body style="font:14px Microsoft YaHei;background:#f6edf2;padding:20px"><h2>跨集引用复制 · 隔离模拟</h2><p>全部请求均为模拟，不连接真实项目。</p><div id="root"><main></main></div><div id="cards"></div><script>
        window.mockDB=${JSON.stringify(db)};window.activeChapter=500;window.cacheWrites=[];
        const queries=[{queryKey:['clips',500],getObserversCount:()=>1,state:{data:mockDB[500]}},{queryKey:['chapters','p1'],getObserversCount:()=>1,state:{data:${JSON.stringify(chapterRows)}}}];
        window.qc={getQueryCache:()=>({getAll:()=>queries}),setQueryData:(key,value)=>{cacheWrites.push(key);const q=queries.find(q=>JSON.stringify(q.queryKey)===JSON.stringify(key));if(q)q.state.data=value;},invalidateQueries:()=>Promise.resolve()};
        document.querySelector('#root').firstElementChild.__reactFiber$test={memoizedProps:{value:qc}};
        window.switchChapter=id=>{window.activeChapter=id;queries[0].queryKey=['clips',id];queries[0].state.data=mockDB[id];render();};
        function render(){const cards=document.querySelector('#cards');cards.replaceChildren();for(const c of mockDB[activeChapter]){const card=document.createElement('section');card.style='background:white;border-radius:12px;padding:16px;margin:12px 0';const span=document.createElement('span');span.textContent='#'+c.clip_number;card.append(span);for(const name of ['编辑','插入','引用','站位图','参考视频','生成视频','删除']){const b=document.createElement('button');b.textContent=name;card.append(b);}cards.append(card);}}render();
        localStorage.setItem('helios-auth',JSON.stringify({state:{token:'isolated-test-token'}}));
      </script></body></html>`});
      if(url.hostname!=='helios-srv.crazytalkai.com')return route.abort();
      calls.push({method,p});
      if(p==='/api/v1/projects/p1/chapters')return route.fulfill({headers,json:{chapters:chapterRows}});
      const m=p.match(/^\/api\/v1\/chapters\/(\d+)\/clips(?:\/(\d+))?$/);
      if(!m)return route.fulfill({status:404,headers,json:{}});
      if(method==='GET'){
        if(Number(m[1])===503)return route.fulfill({status:503,headers,json:{}});
        return route.fulfill({headers,json:{clips:db[m[1]]}});
      }
      assert.equal(method,'PUT');if(holdWrites)await new Promise(resolve=>releaseWrite=resolve);
      const body=req.postDataJSON(),row=db[m[1]].find(c=>c.id===Number(m[2]));assert(row);assert.equal(body.version,row.version);Object.assign(row,body,{version:row.version+1});return route.fulfill({headers,json:{}});
    });
    const page=await context.newPage();page.on('pageerror',e=>errors.push(e.message));
    await page.goto('https://helios-web.crazytalkai.com/projects/p1');
    const host=page.locator('#xiaolu-reference-dialog-host'),dialog=host.getByRole('dialog'),submit=dialog.getByRole('button',{name:'复制所选引用',exact:true});
    async function open(){await page.locator('[data-xiaolu-ref-copy]').first().click();await dialog.waitFor();}
    async function choose(name,label){await host.getByRole('combobox',{name,exact:true}).click();await host.getByRole('option',{name:label,exact:true}).click();await page.waitForFunction(()=>{const s=document.querySelector('#xiaolu-reference-dialog-host').shadowRoot;return !s.querySelector('select[aria-label="来源集数"]').disabled;});}
    await open();assert(await submit.isDisabled());assert.equal(await dialog.getByRole('checkbox',{name:'人物甲 · 夜装',exact:true}).isChecked(),false);
    await dialog.getByRole('checkbox',{name:'人物甲 · 夜装',exact:true}).check();assert(await submit.isEnabled());
    await choose('目标集数','第101集');assert(await dialog.getByRole('checkbox',{name:'人物甲 · 夜装',exact:true}).isChecked());assert(await submit.isDisabled());
    await dialog.getByRole('checkbox',{name:'分镜 #1',exact:true}).check();assert(await submit.isEnabled());assert(await dialog.getByRole('checkbox',{name:'分镜 #2（生成中）',exact:true}).isDisabled());
    await page.screenshot({path:path.join(work,'cross-push-default.png')});
    await submit.click();await dialog.waitFor({state:'hidden'});assert.equal(db[501][0].detected_refs.length,1);assert.equal(db[501][0].detected_refs[0].lookboardId,11);assert.equal(db[501][0].prompt,'目标原文');assert.equal(db[501][0].manual_refs.length,0);
    assert(await page.evaluate(()=>cacheWrites.some(k=>k[0]==='clips'&&k[1]===501)));
    // Pull from episode 100 while remaining on episode 101.
    await page.evaluate(()=>switchChapter(501));await page.waitForTimeout(400);await open();await choose('来源集数','第100集');
    assert(await dialog.getByRole('checkbox',{name:'分镜 #1',exact:true}).isChecked());assert(await submit.isDisabled());
    await dialog.getByRole('checkbox',{name:'场景（1）',exact:true}).check();await dialog.getByRole('checkbox',{name:'道具（1）',exact:true}).check();
    await page.setViewportSize({width:390,height:844});await page.emulateMedia({reducedMotion:'reduce'});
    await page.screenshot({path:path.join(work,'cross-pull-narrow.png')});
    const bounds=await dialog.boundingBox();assert(bounds.x>=0&&bounds.x+bounds.width<=390);assert(bounds.y>=0&&bounds.y+bounds.height<=844);
    const sourceSelect=host.getByRole('combobox',{name:'来源集数',exact:true});await sourceSelect.focus();await page.keyboard.press('ArrowDown');assert(await host.getByRole('listbox',{name:'来源集数',exact:true}).isVisible());await page.screenshot({path:path.join(work,'cross-dropdown-narrow.png')});await page.keyboard.press('Escape');assert(await dialog.isVisible());assert(!await host.getByRole('listbox').count());
    const menuBounds=await dialog.evaluate(e=>({scroll:e.scrollWidth,width:e.clientWidth}));assert(menuBounds.scroll<=menuBounds.width+1);
    await submit.click();await dialog.waitFor({state:'hidden'});assert.deepEqual(db[501][0].detected_refs.map(r=>r.type),['character','location','item']);
    // Switching source clip clears old selections; empty/failing reads cannot write stale data.
    await open();await choose('来源集数','第100集');await dialog.getByRole('checkbox',{name:'人物（2）',exact:true}).check();await choose('来源分镜','分镜 #2');assert(await submit.isDisabled());assert.match(await dialog.textContent(),/没有可复制/);
    await choose('来源集数','第102集');assert(await submit.isDisabled());assert.match(await dialog.textContent(),/来源集暂无分镜/);
    await choose('来源集数','第103集');assert(await submit.isDisabled());assert.match(await dialog.textContent(),/HTTP 503/);
    await choose('来源集数','第100集');assert.equal(await dialog.getByRole('checkbox',{name:'人物甲 · 夜装',exact:true}).isChecked(),false);
    // Per-item toggles update a category's indeterminate state, and long targets scroll to the end.
    await dialog.getByRole('checkbox',{name:'人物（2）',exact:true}).check();await dialog.getByRole('checkbox',{name:'人物甲 · 夜装',exact:true}).uncheck();assert(await dialog.getByRole('checkbox',{name:'人物（2）',exact:true}).evaluate(e=>e.indeterminate));
    const last=dialog.getByRole('checkbox',{name:'分镜 #42',exact:true});await last.scrollIntoViewIfNeeded();await last.check();await page.screenshot({path:path.join(work,'cross-targets-last.png')});
    await dialog.getByRole('button',{name:'取消',exact:true}).click();assert.equal(await page.locator('[data-xiaolu-ref-copy]').first().evaluate(e=>e===document.activeElement),true);
    // Stop completes the in-flight write and readback, leaving subsequent targets untouched.
    await open();await choose('来源集数','第100集');await dialog.getByRole('checkbox',{name:'人物甲 · 日装',exact:true}).check();await dialog.getByRole('checkbox',{name:'全选本集可用目标',exact:true}).check();
    const beforeStop=calls.filter(c=>c.method==='PUT').length;holdWrites=true;await submit.click();
    for(let i=0;!releaseWrite&&i<100;i++)await page.waitForTimeout(20);assert(releaseWrite);
    await dialog.getByRole('button',{name:'停止',exact:true}).click();assert.match(await dialog.textContent(),/等待当前请求/);holdWrites=false;releaseWrite();
    await dialog.getByRole('button',{name:'关闭',exact:true}).waitFor();assert.match(await dialog.textContent(),/已完成 1 条；已停止复制/);assert.equal(calls.filter(c=>c.method==='PUT').length,beforeStop+1);await dialog.getByRole('button',{name:'关闭',exact:true}).click();
    // Context change while the dialog is open must not write.
    const count=calls.filter(c=>c.method==='PUT').length;await open();await choose('来源集数','第100集');await dialog.getByRole('checkbox',{name:'道具（1）',exact:true}).check();await page.evaluate(()=>switchChapter(500));await submit.click();assert.match(await dialog.textContent(),/已切换/);assert.equal(calls.filter(c=>c.method==='PUT').length,count);await dialog.getByRole('button',{name:'关闭',exact:true}).click();
    assert.deepEqual(errors,[]);
    console.log('PASS installed extension: cross-episode push/pull, per-type/per-outfit selection, target cache, empty/error/stale source, generation guards, long scrolling, keyboard, 390px and reduced motion; all API traffic mocked');
    console.log('Screenshots: '+work);
  }finally{await context.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
