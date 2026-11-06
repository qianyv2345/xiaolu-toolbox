const assert=require('node:assert/strict'),fs=require('node:fs'),vm=require('node:vm');
(async()=>{
  const project='c0a24d83-1de0-49da-8745-327693e6a61f',events=[],posts=[],requests=[];let slow=false,releaseSlow;let tick,clock=100000,step=5000;class Clock extends Date{static now(){return clock;}}
  const queries=[{queryKey:['chapters',project],state:{data:[{id:59,chapter_number:59},{id:60,chapter_number:60}]}},{queryKey:['clips',59],getObserversCount:()=>1,state:{data:[]}}];
  const qc={getQueryCache:()=>({getAll:()=>queries})};const button={__reactFiber$test:{memoizedProps:{value:qc}}};
  const window={addEventListener:(_,f)=>events.push(f),postMessage:(value,origin)=>posts.push({value,origin})};
  const location={pathname:'/projects/'+project,origin:'https://helios-web.crazytalkai.com'};
  let clips=[{id:10,sort_order:0,generation_status:'completed',video_url:'signed-url',prompt:'提示词编号：60-03\nprivate-prompt'},{id:11,sort_order:1,generation_status:'generating',video_url:'old-video'}];
  vm.runInNewContext(fs.readFileSync('plugins/helios-extension/modules/download/watch.js','utf8'),{window,location,document:{querySelectorAll:()=>[button]},localStorage:{getItem:()=>JSON.stringify({state:{token:'login-secret'}})},Date:Clock,setInterval:f=>tick=async()=>{clock+=step;await f();},AbortSignal,fetch:async(url,options)=>{requests.push({url,options});if(slow&&url.endsWith('/chapters/60/clips'))await new Promise(r=>releaseSlow=r);return {ok:true,json:async()=>({clips})};}});
  const send=(type,payload)=>events[0]({source:window,origin:location.origin,data:{channel:'xiaolu-helios-download-v1',direction:'extension',type,payload}});
  await tick();assert.equal(requests.length,0);
  send('config',{enabled:true,project,watched:{60:60}});await tick();
  assert(requests[0].url.endsWith('/chapters/59/clips'));
  assert.equal(requests[0].options.headers.Authorization,'Bearer login-secret');
  let scan=posts.find(p=>p.value.type==='scan').value.payload;assert.equal(scan.episode,59);assert.equal(scan.clips[1].url,'');
  assert.equal(scan.namingVersion,2);assert.equal(scan.clips[0].shotNumber,'60-03');assert.equal(scan.clips[1].shotNumber,'');
  assert(!JSON.stringify(posts).includes('login-secret'));assert(!JSON.stringify(posts).includes('private-prompt'));
  const longBody='整段视频默认无文字无字幕；剧本明确要求的剧情内文字除外。\n\n【场景】\n9:16竖屏，夜，兵部尚书别院内。\n【镜头时间轴】\n**0-4.5秒｜61-09**\n'+('private-prompt\n【连续性限制】\n正文中的61-10、61-11保持原样。\n'.repeat(200));
  for(const [prompt,number,error]of [
    ['提示词编号：61-01\n'+longBody,'61-01',false],
    ['提示词编号：61-1A\n'+longBody,'61-1A',false],
    [longBody,'',false],
    ['\ufeff\r\n 提示词编号: 60-3a \r\nprivate-prompt','60-3a',false],
    ['\ufeff\r\n 【提示词编号: 60-3a】\r\nprivate-prompt','60-3a',false],
    ['提示词编号：60-03/evil\nprivate-prompt','',true],
    ['提示词编号：60-03 正文跟在同一行','',true],
    ['提示词编号：60-03】','',true],
    ['【提示词编号：60-03','',true],
    ['private-prompt\n提示词编号：60-03','',false],
    ['【镜头编号：60-03】\nprivate-prompt','',false],
    ['private-prompt\n【提示词编号：60-03】','',false],
    ['【提示词编号：60-03】 trailing-private-prompt','',true],
    ['【提示词编号：60-03/evil】','',true],
    ['【提示词编号：60-03】【提示词编号：60-04】','',true],
    ['【提示词编号：60-03A】\nprivate-prompt','60-03A',false]
  ]){clips=[{id:10,sort_order:0,generation_status:'completed',video_url:'signed-url',prompt}];await tick();const c=posts.filter(p=>p.value.type==='scan'&&p.value.payload.chapter===59).at(-1).value.payload.clips[0];assert.equal(c.shotNumber,number);assert.equal(!!c.numberError,error);assert(!('prompt' in c));}
  send('existing',{});await tick();scan=posts.filter(p=>p.value.type==='scan'&&p.value.payload.chapter===59).at(-1).value.payload;assert.equal(scan.chapter,59);assert.equal(scan.includeExisting,true);
  send('result',{ok:false,error:'toolbox unavailable'});await tick();assert.equal(posts.filter(p=>p.value.type==='scan'&&p.value.payload.chapter===59).at(-1).value.payload.includeExisting,true);
  send('result',{ok:true,includeExisting:true});await tick();assert.equal(posts.filter(p=>p.value.type==='scan'&&p.value.payload.chapter===59).at(-1).value.payload.includeExisting,false);
  step=1000;let beforeSwitch=requests.length;queries[1].queryKey[1]=60;await tick();
  assert(requests.slice(beforeSwitch).some(r=>r.url.endsWith('/chapters/60/clips')),'switch scans immediately before 5 second deadline');
  const activeCount=requests.filter(r=>r.url.endsWith('/chapters/60/clips')).length;
  await tick();assert.equal(requests.filter(r=>r.url.endsWith('/chapters/60/clips')).length,activeCount,'no rapid duplicate active scan');
  step=5000;await tick();assert(requests.filter(r=>r.url.endsWith('/chapters/60/clips')).length>activeCount,'active stays on 5 second cadence');
  queries[1].queryKey[1]=59;slow=true;const pendingTick=tick();for(let i=0;i<10;i++)await Promise.resolve();
  const countBeforeSlow=requests.filter(r=>r.url.endsWith('/chapters/59/clips')).length;
  await tick();assert(requests.filter(r=>r.url.endsWith('/chapters/59/clips')).length>countBeforeSlow,'slow background cannot hold active scan');
  slow=false;releaseSlow();await pendingTick;
  send('config',{enabled:false,project});const before=requests.length;await tick();assert.equal(requests.length,before);
  console.log('PASS website observer: plain first-line numbering, long prompt timeline isolation, supplement tags, legacy brackets, malformed tags, baseline/backfill, no login token or prompt body in bridge');
})().catch(e=>{console.error(e);process.exitCode=1;});
