'use strict';
const assert=require('node:assert/strict');
global.XiaoluHeliosCopyCore=require('../plugins/helios-extension/modules/copy/core.js');
const {transfer,choices,selectedSource,chapters,merge}=require('../plugins/helios-extension/modules/copy/references.js');
const ref=(type,id,name,extra={})=>({type,id,name,...extra});
const source={id:10,chapter_id:500,clip_number:1,version:3,prompt:'100集原文',detected_refs:[ref('character',1,'人物甲',{lookboardId:11,lookboard:'夜装'}),ref('character',1,'人物甲',{lookboardId:12,lookboard:'日装'}),ref('location',2,'大殿'),ref('item',3,'宝剑')],manual_refs:[{type:'image',name:'站位草图',asset_uri:'asset://station',display_url:'old'},{type:'image',name:'其他图',asset_uri:'asset://other'}]};
const target={id:20,chapter_id:501,clip_number:1,version:8,prompt:'101集保留原文',duration:30,voice_direction:'保留声音',video_url:'保留视频',detected_refs:[ref('item',9,'玉佩')],manual_refs:[],dismissed_refs:['item:玉佩','item:宝剑','character:人物甲'],generation_status:'draft'};
function backend(){
  const db={500:structuredClone([source]),501:structuredClone([target,{...target,id:21,clip_number:2}])},calls=[];
  const state={db,calls,chapterRows:[{id:500,chapter_number:100,project_id:'p'},{id:501,chapter_number:101,project_id:'p'}],hook:()=>{}};
  state.request=async(method,path,body)=>{
    calls.push({method,path,body:structuredClone(body)});await state.hook(method,path,body);
    if(path==='/api/v1/projects/p/chapters')return {chapters:structuredClone(state.chapterRows)};
    const match=path.match(/^\/api\/v1\/chapters\/(\d+)\/clips(?:\/(\d+))?$/);assert(match,'unexpected path '+path);
    const rows=db[match[1]];assert(rows);
    if(method==='GET')return {clips:structuredClone(rows)};
    assert.equal(method,'PUT');const row=rows.find(c=>c.id===Number(match[2]));assert(row);
    assert.equal(row.version,body.version,'optimistic version');assert.deepEqual(Object.keys(body).sort(),['version','detected_refs','manual_refs','dismissed_refs'].sort());
    Object.assign(row,structuredClone(body),{version:row.version+1});return {};
  };return state;
}
const run=(b,extra={})=>transfer({request:b.request,projectId:'p',sourceChapterId:500,targetChapterId:501,sourceId:10,targetIds:[20],expectedSourceVersion:3,selectedKeys:['detected:0'],assertContext:()=>{},...extra});
const writes=b=>b.calls.filter(c=>c.method==='PUT');let count=0;
async function test(name,fn){await fn();count++;console.log('PASS '+name);}
(async()=>{
  await test('候选只包含人物穿搭、场景、道具与站位草图',()=>{assert.equal(choices(source).length,5);assert.deepEqual(choices(source).map(c=>c.type),['character','character','location','item','station']);});
  await test('100→101只复制指定人物的指定穿搭，保留其他内容',async()=>{const b=backend(),before=structuredClone(b.db);const result=await run(b);assert(result[0].ok);assert.equal(writes(b)[0].path,'/api/v1/chapters/501/clips/20');assert.deepEqual(b.db[500],before[500]);assert.deepEqual(b.db[501][0].detected_refs,[target.detected_refs[0],source.detected_refs[0]]);assert.deepEqual(b.db[501][0].manual_refs,[]);assert.deepEqual(b.db[501][0].dismissed_refs,['item:玉佩','item:宝剑']);for(const f of ['prompt','duration','voice_direction','video_url'])assert.equal(b.db[501][0][f],target[f]);});
  await test('101拉取100使用同一复制路径，方向不依赖当前页面集数',async()=>{const b=backend();assert((await run(b,{chapterId:501}))[0].ok);assert.equal(writes(b)[0].path,'/api/v1/chapters/501/clips/20');});
  await test('支持反向101→100',async()=>{const b=backend();assert((await run(b,{sourceChapterId:501,targetChapterId:500,sourceId:20,targetIds:[10],expectedSourceVersion:8}))[0].ok);assert.equal(writes(b)[0].path,'/api/v1/chapters/500/clips/10');});
  await test('可仅复制场景和道具，不带人物及站位图',async()=>{const b=backend();await run(b,{selectedKeys:['detected:2','detected:3']});assert.deepEqual(b.db[501][0].detected_refs,[target.detected_refs[0],...source.detected_refs.slice(2)]);assert.equal(b.db[501][0].manual_refs.length,0);assert.deepEqual(b.db[501][0].dismissed_refs,['item:玉佩','character:人物甲']);});
  await test('可仅复制站位图，不带其他引用',async()=>{const b=backend();await run(b,{selectedKeys:['manual:0']});assert.deepEqual(b.db[501][0].detected_refs,target.detected_refs);assert.deepEqual(b.db[501][0].dismissed_refs,target.dismissed_refs);assert.deepEqual(b.db[501][0].manual_refs,[source.manual_refs[0]]);});
  await test('空选择、失效选择不能写入',async()=>{for(const keys of [[],['manual:1'],['detected:99']]){const b=backend();await assert.rejects(run(b,{selectedKeys:keys}),/选择|已变化/);assert.equal(writes(b).length,0);}});
  await test('重复选项去重、重复复制不写入',async()=>{const b=backend();await run(b,{selectedKeys:['detected:0','detected:0']});assert.equal(writes(b).length,1);assert((await run(b))[0].skipped);assert.equal(writes(b).length,1);});
  await test('跨集必须给出项目，禁止跨项目目标',async()=>{const b=backend();await assert.rejects(run(b,{projectId:undefined}),/缺少项目/);await assert.rejects(run(b,{targetChapterId:999}),/不属于当前项目/);assert.equal(writes(b).length,0);});
  await test('项目列表混入其他项目或重复集ID时拒绝',async()=>{for(const bad of [{...backend().chapterRows[0],project_id:'other'},backend().chapterRows[0]]){const b=backend();b.chapterRows.push(bad);await assert.rejects(run(b),/集数列表异常/);assert.equal(writes(b).length,0);}});
  await test('网络错误与缺少chapters字段不当作空列表',async()=>{await assert.rejects(chapters(async()=>{throw Error('HTTP 403');},'p'),/403/);await assert.rejects(chapters(async()=>({}),'p'),/列表异常/);});
  await test('目标列表混入其他集分镜时拒绝',async()=>{const b=backend();b.db[501][0].chapter_id=999;await assert.rejects(run(b),/所属集数异常/);assert.equal(writes(b).length,0);});
  await test('目标ID不在选定集时拒绝，不能按相同编号猜测',async()=>{const b=backend();await assert.rejects(run(b,{targetIds:[10]}),/所选目标集/);assert.equal(writes(b).length,0);});
  await test('打开后来源版本变化时拒绝',async()=>{const b=backend();b.db[500][0].version++;await assert.rejects(run(b),/来源分镜已变化/);assert.equal(writes(b).length,0);});
  await test('批次中来源变化时停止后续目标',async()=>{const b=backend();const r=await run(b,{targetIds:[20,21],onTarget:r=>{if(r.ok)b.db[500][0].version++;}});assert(r[0].ok);assert.equal(r[1].ok,false);assert.match(r[1].error,/来源分镜已变化/);assert.equal(writes(b).length,1);});
  await test('签名缩略地址更新不误报来源变化',async()=>{const b=backend();b.hook=(method,path)=>{if(method==='GET'&&path.includes('/500/clips'))b.db[500][0].manual_refs[0].display_url='signed-'+b.calls.length;};assert((await run(b,{selectedKeys:['manual:0']}))[0].ok);});
  await test('来源同版本引用变化时仍拦截',async()=>{const b=backend();let reads=0;b.hook=(m,p)=>{if(m==='GET'&&p.includes('/500/clips')&&++reads===2)b.db[500][0].detected_refs=[];};const r=await run(b);assert.equal(r[0].uncertain,false);assert.match(r[0].error,/来源分镜已变化/);assert.equal(writes(b).length,0);});
  await test('生成中目标拦截并停止后续条目',async()=>{const b=backend();b.db[501][0].generation_status='generating';const r=await run(b,{targetIds:[20,21]});assert.match(r[0].error,/正在生成/);assert.equal(writes(b).length,0);});
  await test('读取期间切集，不会写入',async()=>{const b=backend();let moved=false;b.hook=(m,p)=>{if(p.includes('/501/clips'))moved=true;};const r=await run(b,{assertContext:()=>{if(moved)throw Error('页面已切集');}});assert.match(r[0].error,/已切集/);assert.equal(writes(b).length,0);});
  await test('写入响应丢失不重发，保留结果待核对',async()=>{const b=backend();const request=b.request;b.request=async(...args)=>{const result=await request(...args);if(args[0]==='PUT')throw Error('网络中断');return result;};const r=await run(b,{targetIds:[20,21]});assert.equal(r.length,1);assert.equal(r[0].uncertain,true);assert.equal(writes(b).length,1);assert.equal(b.db[501][0].detected_refs.length,2);});
  await test('回读内容不一致不宣称成功',async()=>{const b=backend();let written=false;b.hook=(m,p)=>{if(m==='PUT')written=true;else if(written&&p.includes('/501/clips'))b.db[501][0].detected_refs=[];};const r=await run(b);assert.equal(r[0].uncertain,true);assert.match(r[0].error,/回读不一致/);});
  console.log(count+' 项跨集与按引用选择检查通过（模拟后台）');
})().catch(e=>{console.error(e);process.exitCode=1;});
