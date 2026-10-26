const assert=require('node:assert/strict');
global.XiaoluHeliosCopyCore=require('../plugins/helios-extension/modules/copy/core.js');
const {merge,transfer}=require('../plugins/helios-extension/modules/copy/references.js');
const character={type:'character',id:30,name:'角色',lookboardId:41,lookboard:'夜装'};
const station={type:'image',name:'站位草图',asset_uri:'asset://station',url:'projects/station.png',display_url:'signed-old'};
const source={id:10,chapter_id:5,clip_number:10,version:3,detected_refs:[character,{type:'location',id:31,name:'院子'},{type:'item',id:32,name:'剑'}],manual_refs:[station],dismissed_refs:['item:旧道具'],prompt:'来源提示词',generation_status:'completed'};
const target={id:11,chapter_id:5,clip_number:11,version:5,detected_refs:[character],manual_refs:[station],dismissed_refs:['location:院子','item:其他'],prompt:'目标原文',duration:29,voice_direction:'声音原值',ref_video_url:'video-original.mp4',video_url:'generated.mp4',generation_status:'draft'};
let count=0;
async function test(name,fn){await fn();count++;console.log('PASS '+name);}
function backend({conflict=false,mismatch=false,generating=false,sourceChanged=false}={}){
  const rows=structuredClone([source,target,{...target,id:12,clip_number:12,version:1}]);
  if(generating)rows[1].generation_status='generating';if(sourceChanged)rows[0].version++;
  const calls=[];return {rows,calls,request:async(method,path,body)=>{
    calls.push({method,path,body:structuredClone(body)});
    if(method==='GET')return{clips:structuredClone(rows)};
    if(method==='PUT'){
      if(conflict)throw new Error('HTTP 409');
      const row=rows.find(r=>r.id===Number(path.split('/').at(-1)));assert.equal(body.version,row.version);
      Object.assign(row,structuredClone(body));row.version++;
      if(mismatch)row.detected_refs=[];return{};
    }
    throw new Error('Unexpected request '+method);
  }};
}
function run(b,more={}){return transfer({request:b.request,chapterId:5,sourceId:10,targetIds:[11],expectedSourceVersion:3,assertContext:()=>{},...more});}
(async()=>{
  await test('追加角色造型、场景、道具与站位图，并去重',async()=>{
    const p=merge(source,target);assert.equal(p.detected_refs.length,3);assert.equal(p.manual_refs.length,1);assert.deepEqual(p.dismissed_refs,['item:其他']);assert.deepEqual(target.detected_refs,[character]);
  });
  await test('相同人物不同造型独立保留',async()=>{const p=merge(source,{...target,detected_refs:[{...character,lookboardId:42,lookboard:'日装'}]});assert.equal(p.detected_refs.filter(r=>r.type==='character').length,2);});
  await test('目标已有另一张站位图时保留并追加',async()=>{
    const p=merge(source,{...target,manual_refs:[{...station,asset_uri:'asset://other',url:'projects/other.png'}]});assert.equal(p.manual_refs.length,2);
  });
  await test('站位图依据稳定标识去重，不受签名URL变化影响',async()=>{
    assert.equal(merge(source,{...target,manual_refs:[{...station,display_url:'signed-new'}]}).manual_refs.length,1);
  });
  await test('只复制站位草图，不带入来源其他手动素材或排除记录',async()=>{
    const p=merge({...source,manual_refs:[station,{type:'image',name:'其他图',asset_uri:'asset://other'}]},target);assert.equal(p.manual_refs.length,1);assert.equal(p.dismissed_refs.includes('item:旧道具'),false);
  });
  await test('只PUT目标引用，不新建分镜或修改提示词、时长、声音及视频',async()=>{
    const b=backend(),before=structuredClone(b.rows);const result=await run(b);assert.equal(result[0].ok,true);assert.deepEqual(b.rows[0],before[0]);
    const body=b.calls.find(c=>c.method==='PUT').body;assert.deepEqual(Object.keys(body).sort(),['version','detected_refs','manual_refs','dismissed_refs'].sort());
    for(const f of ['prompt','duration','voice_direction','ref_video_url','video_url','generation_status'])assert.deepEqual(b.rows[1][f],before[1][f]);assert.equal(b.calls.some(c=>c.method==='POST'),false);
  });
  await test('重复复制不再次写入',async()=>{const b=backend();await run(b);b.calls.length=0;const r=await run(b);assert.equal(r[0].skipped,true);assert.equal(b.calls.some(c=>c.method==='PUT'),false);});
  await test('批量目标去重并逐条保存',async()=>{const b=backend();const r=await run(b,{targetIds:[11,12,11]});assert.equal(r.length,2);assert.equal(b.calls.filter(c=>c.method==='PUT').length,2);});
  await test('来源版本变化、复制到自身或目标不存在时不写入',async()=>{
    const b=backend({sourceChanged:true});await assert.rejects(run(b),/来源分镜已变化/);assert.equal(b.calls.some(c=>c.method==='PUT'),false);
    await assert.rejects(run(backend(),{targetIds:[10]}),/来源以外/);await assert.rejects(run(backend(),{targetIds:[999]}),/不属于当前集/);
  });
  await test('生成中的目标不修改',async()=>{const b=backend({generating:true});const r=await run(b);assert.equal(r[0].ok,false);assert.equal(r[0].uncertain,false);assert.equal(b.calls.some(c=>c.method==='PUT'),false);});
  await test('版本冲突不自动重试或继续后续目标',async()=>{const b=backend({conflict:true});const r=await run(b,{targetIds:[11,12]});assert.equal(r.length,1);assert.equal(r[0].uncertain,true);assert.equal(b.calls.filter(c=>c.method==='PUT').length,1);});
  await test('回读失败保留待确认结果，不假报成功',async()=>{const b=backend({mismatch:true});const r=await run(b);assert.equal(r[0].ok,false);assert.match(r[0].error,/回读不一致/);});
  await test('切集后不保存',async()=>{const b=backend();await assert.rejects(run(b,{assertContext:()=>{throw new Error('已切集');}}),/已切集/);assert.equal(b.calls.length,0);});
  console.log(count+' 项引用复制检查通过（模拟后台）');
})().catch(e=>{console.error(e);process.exitCode=1;});
