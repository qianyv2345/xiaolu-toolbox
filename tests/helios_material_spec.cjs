'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs'),vm=require('node:vm');
const core=require('../plugins/helios-extension/material-core.js'),engine=require('../plugins/helios-extension/material-engine.js');
const png=Uint8Array.from([137,80,78,71,13,10,26,10,1]).buffer;
let checks=0;const check=(value,message)=>{assert(value,message);checks++;};
function fixture(){
  const db={characters:[],locations:[],items:[],boards:[]},requests=[],messages=[],journal={};let next=1,activeProject='p1',listener,hook=null,authToken='never-log-this-token';
  const win={XiaoluHeliosProject:{id:()=>activeProject},addEventListener:(t,f)=>listener=f,postMessage:m=>messages.push(m)};
  const context={window:win,location:{origin:'https://helios-web.crazytalkai.com'},localStorage:{getItem:()=>JSON.stringify({state:{token:authToken}})},URL,AbortSignal,ArrayBuffer,crypto:require('node:crypto').webcrypto};
  context.fetch=async(url,options)=>{
    const method=options.method||'GET',p=new URL(url).pathname,body=typeof options.body==='string'?JSON.parse(options.body):options.body;
    const r={url,method,p,body,options};requests.push(r);let data={};
    const custom=hook?.(r,db);if(custom)return custom;
    if(method==='PUT'&&url.startsWith('https://storage.test/'))return {ok:true};
    if(p==='/api/v1/projects')data={projects:[{id:'p1',name:'模拟项目'}],total:1};
    else if(/\/(characters|locations|items)$/.test(p)){
      const type=p.split('/').at(-1);if(method==='POST'){const item={id:next++,name:body.name,version:1,description:'保留原描述'};db[type].push(item);data=item;}else data={[type]:structuredClone(db[type])};
    }else if(method==='PUT'&&/\/(locations|items)\/\d+$/.test(p)){const type=p.split('/').at(-2),item=db[type].find(x=>String(x.id)===p.split('/').at(-1));assert(item);assert.equal(body.version,item.version);assert.deepEqual(Object.keys(body).sort(),['img_url','version']);item.img_url=body.img_url;item.version++;data=structuredClone(item);
    }else if(p.endsWith('/lookboards'))data={items:structuredClone(db.boards.filter(b=>String(b.character_id)===p.split('/').at(-2)))};
    else if(p.endsWith('/lookboards-placeholder')){const id=next++,character_id=p.split('/').at(-2);db.boards.push({id,character_id,label:body.name,generation_status:'pending',current_panel_version_id:null});data={lookboard_id:id,status:'pending'};}
    else if(p.endsWith('/upload-url')){const key='p1/image-'+next++;data={key,put_url:'https://storage.test/'+key+'?signature=private-signed-url',content_type:body.content_type};}
    else if(p.endsWith('/upload-complete'))data={key:body.key,url:'https://storage.test/'+body.key+'?signature=private'};
    else if(p.endsWith('/panel-versions/upload')){const board=db.boards.find(b=>String(b.id)===p.split('/').at(-3));assert(board);board.panel_img_url=body.img_url;board.panel_img_url_full='https://storage.test/'+body.img_url+'?signature=private';board.generation_status='done';board.current_panel_version_id=next++;data={lookboard_id:board.id,panel_version_id:board.current_panel_version_id};}
    else throw Error('Unexpected route '+method+' '+p);
    return {ok:true,json:async()=>data};
  };
  vm.runInNewContext(fs.readFileSync('plugins/helios-extension/material-page.js','utf8'),context);
  async function api(operation,payload={}){const id='call-'+next++;await listener({source:win,origin:context.location.origin,data:{channel:'xiaolu-material-v1',direction:'panel',id,operation,payload:{project:'p1',...payload}}});const m=messages.findLast(m=>m.id===id);if(!m.ok){const e=Error(m.error);e.fatal=m.fatal;e.status=m.status;e.notWritten=m.notWritten;throw e;}return m.data;}
  const run=(row,extra={})=>engine.runRow({row:{...row,selected:true},project:'p1',bytes:png,hash:'hash-one',upload:true,api,journal,save:async()=>{},...extra});
  return {db,requests,messages,journal,api,run,setHook:f=>hook=f,switchProject:p=>activeProject=p,setToken:t=>authToken=t};
}
(async()=>{
  const a=core.mapping('人物/村民甲-祭祀服.png'),b=core.mapping('人物/村民甲-日常服.png');
  assert.deepEqual([a.name,a.outfit,b.name,b.outfit],['村民甲','祭祀服','村民甲','日常服']);checks++;
  for(const name of ['【狼人】','Q版沈茉莉','人物_2','角色（青年）',' 姓名 ']){const r=core.mapping(name+'.png');check(r.name===name&&r.outfit==='1','preserve exact name');}
  check(core.mapping('甲-乙-制服.png','人物',['甲','甲-乙']).name==='甲-乙');
  check(core.mapping('甲-乙.png','人物',['甲-乙']).outfit==='1');
  check(core.mapping('甲-乙.png','人物',[],'').name==='甲-乙');
  check(core.mapping('甲__冬装.png').outfit==='冬装');
  check(core.mapping('场景/院落-夜.png').name==='院落-夜');
  for(const [folder,type]of [['人物','人物'],['角色定妆图','人物'],['01_人物素材','人物'],['【角色参考图】','人物'],['人物图_v2','人物'],['02.场景素材','场景'],['场景参考图','场景'],['环境图','场景'],['03-道具图','道具'],['物品','道具'],['Props','道具']])check(core.mapping('总目录/'+folder+'/测试.png').type===type,folder);
  check(core.mapping('总目录/场景/第1集/院落-夜.png').type==='场景');
  check(core.mapping('总目录/未分类/院落-夜.png').type==='');
  check(core.mapping('人物与场景/图.png').type==='');
  check(core.validate([core.mapping('其他/图.png')]).size===1);
  const overridden=core.mapping('总目录/自定义/院落-夜.png','人物',[],'-',{'总目录/自定义':'场景'});check(overridden.type==='场景'&&overridden.name==='院落-夜');
  check(core.validate([a,b]).size===0);check(core.validate([a,{...a,path:'另一个.png'}]).size===2);check(core.validate([a,{...a}],false).size===0);
  let f=fixture();await f.run(a);await f.run(b);
  check(f.db.characters.length===1);check(f.db.boards.length===2);check(f.db.boards.every(b=>b.generation_status==='done'));
  const versions=f.db.boards.map(b=>b.current_panel_version_id);await f.run(a);check(f.db.boards.every((b,i)=>b.current_panel_version_id===versions[i]));
  check(f.requests.filter(r=>r.p.endsWith('/panel-versions/upload')).length===2);
  check(f.requests.filter(r=>r.method==='PUT').every(r=>!r.options.headers.Authorization&&r.options.credentials==='omit'&&r.body.byteLength===png.byteLength));
  check(!JSON.stringify(f.messages).includes('never-log-this-token'));check(!JSON.stringify(f.messages).includes('signature='));check(!JSON.stringify(f.journal).includes('https:'));
  check((await f.run(a,{hash:'different-file'})).includes('跳过'));check(f.db.boards[0].current_panel_version_id===versions[0]);
  await assert.rejects(()=>f.run({...a,replace:true,expected:'stale'},{hash:'replacement'}),/预览后已变化/);checks++;
  await f.run({...a,replace:true,expected:versions[0]},{hash:'replacement'});check(f.db.boards[0].current_panel_version_id!==versions[0]);check(f.db.boards[1].current_panel_version_id===versions[1]);
  const replacementVersion=f.db.boards[0].current_panel_version_id;await f.run({...a,replace:true,expected:versions[0]},{hash:'replacement'});check(f.db.boards[0].current_panel_version_id===replacementVersion);
  f.db.boards[0].current_panel_version_id=12345;f.db.boards[0].panel_img_url='p1/external';f.db.boards[0].panel_img_url_full='https://storage.test/p1/external';await f.run({...a,replace:true,expected:12345},{hash:'replacement'});check(f.db.boards[0].current_panel_version_id!==12345);
  const location=core.mapping('场景/院子.png');await f.run(location);check(f.db.locations.length===1);check(!!f.db.locations[0].img_url);check(f.db.boards.length===2);
  const before=f.requests.filter(r=>r.method==='POST').length;await f.run(core.mapping('人物/仅名称-制服.png'),{upload:false,bytes:null});check(f.requests.filter(r=>r.method==='POST').length===before+2);
  await assert.rejects(()=>f.run(core.mapping('坏图片.png'),{bytes:new Uint8Array([1,2]).buffer}),/不是支持/);check(!f.db.characters.some(c=>c.name==='坏图片'));
  f=fixture();f.db.characters.push({id:1,name:a.name},{id:2,name:a.name});await assert.rejects(()=>f.run(a),/同名重复/);check(f.requests.every(r=>r.method==='GET'));
  f=fixture();f.db.characters.push({id:100,name:a.name});f.db.boards.push({id:101,character_id:100,label:a.outfit},{id:102,character_id:100,label:a.outfit});await assert.rejects(()=>f.run(a),/同名重复/);checks++;
  f=fixture();f.setHook(r=>{if(r.method==='POST'&&r.p.endsWith('/characters')){f.db.characters.push({id:100,name:r.body.name});throw Error('response lost');}});await f.run(a);check(f.db.characters.length===1);check(f.db.boards.length===1);
  f=fixture();f.setHook(r=>{if(r.method==='POST'&&r.p.endsWith('/characters'))throw Error('offline');});await assert.rejects(()=>f.run(a),/创建后未能/);f.setHook(null);await assert.rejects(()=>f.run(a),/上次创建结果未确认/);check(f.requests.filter(r=>r.method==='POST').length===1);
  f=fixture();f.setHook(r=>{if(r.p.endsWith('/panel-versions/upload'))throw Error('lost');});await assert.rejects(()=>f.run(a),/尚未确认/);f.setHook(null);await assert.rejects(()=>f.run(a),/待确认/);check(f.requests.filter(r=>r.p.endsWith('/panel-versions/upload')).length===1);
  f=fixture();f.setHook(r=>{if(r.p.endsWith('/panel-versions/upload')){const b=f.db.boards[0];Object.assign(b,{generation_status:'done',panel_img_url:r.body.img_url,current_panel_version_id:999});throw Error('lost response after saved');}});await f.run(a);check(Object.values(f.journal)[0].stage==='done');
  f=fixture();f.setHook(r=>r.p.endsWith('/characters')?{ok:false,status:401}:null);await assert.rejects(()=>f.run(a),e=>e.fatal);check(!f.requests.some(r=>r.method==='POST'));
  f=fixture();f.setToken(null);await assert.rejects(()=>f.run(a),/请先登录/);check(f.requests.length===0);
  f.setToken('refreshed-session');await f.run(a);check(f.requests.filter(r=>r.url.includes('helios-srv')).every(r=>r.options.headers.Authorization==='Bearer refreshed-session'));check(!JSON.stringify(f.messages).includes('refreshed-session'));
  f=fixture();f.setHook(()=>({ok:false,status:403}));await assert.rejects(()=>f.run(a),e=>e.fatal&&e.message.includes('项目权限'));checks++;
  f=fixture();f.switchProject('p2');await assert.rejects(()=>f.run(a),/项目已切换/);check(f.requests.length===0);
  f=fixture();f.setHook(r=>r.method==='GET'&&r.p.endsWith('/characters')?{ok:true,json:async()=>({characters:[{id:1,name:'其他'}],total:2,has_more:false})}:null);await assert.rejects(()=>f.run(a),/分页不完整/);check(!f.requests.some(r=>r.method==='POST'));
  f=fixture();await assert.rejects(()=>f.api('put',{handle:'unknown',bytes:png}),/会话失效/);check(f.requests.length===0);
  await assert.rejects(()=>f.api('bind',{character:'1',board:'2',key:'foreign',expected:''}),/会话失效/);checks++;
  for(const [folder,type,semantic]of [['场景','locations','scene'],['道具','items','prop']]){
    const row=core.mapping(folder+'/素材-夜.png');f=fixture();await f.run(row);const item=f.db[type][0];check(item.name==='素材-夜');check(item.version===2&&!!item.img_url);check(item.description==='保留原描述');
    check(f.requests.filter(r=>r.p.endsWith('/upload-complete')).every(r=>r.body.semantic_type===semantic&&r.body.record_asset!==false));
    check(!JSON.stringify(f.messages).includes('signature='));check(!JSON.stringify(f.journal).includes('signature='));
    let writes=f.requests.filter(r=>r.method==='PUT'&&r.url.includes('helios-srv')).length;await f.run(row);check(f.requests.filter(r=>r.method==='PUT'&&r.url.includes('helios-srv')).length===writes);
    check((await f.run(row,{hash:'newfile'})).includes('跳过'));
    let normal=(await f.api('names',{type}))[0];await assert.rejects(()=>f.run({...row,replace:true,expected:0,expectedKey:normal.key},{hash:'newfile'}),/预览后已变化/);checks++;
    await f.run({...row,replace:true,expected:normal.version,expectedKey:normal.key},{hash:'newfile'});check(item.version===3);check(item.description==='保留原描述');
    f=fixture();f.db[type].push({id:100,name:row.name});await assert.rejects(()=>f.run(row),/版本缺失/);check(!f.requests.some(r=>r.method==='POST'));
    f=fixture();f.setHook(r=>{if(r.method==='PUT'&&r.url.includes('helios-srv'))throw Error('lost before save');});await assert.rejects(()=>f.run(row),/尚未确认/);f.setHook(null);await assert.rejects(()=>f.run(row),/待确认/);check(f.requests.filter(r=>r.method==='PUT'&&r.url.includes('helios-srv')).length===1);
    f=fixture();f.setHook(r=>{if(r.method==='PUT'&&r.url.includes('helios-srv')){Object.assign(f.db[type][0],{img_url:r.body.img_url,version:r.body.version+1});throw Error('lost after save');}});await f.run(row);check(Object.values(f.journal)[0].stage==='done');
    f=fixture();f.setHook(r=>{if(r.method==='PUT'&&r.url.includes('helios-srv')){f.db[type][0].version++;return {ok:false,status:409};}});await assert.rejects(()=>f.run(row),e=>e.status===409&&e.message.includes('重新核对'));check(Object.values(f.journal)[0].stage==='retryable');f.setHook(null);await f.run(row);check(!!f.db[type][0].img_url);
    f=fixture();let changed=false;f.setHook(r=>{if(r.p.endsWith('/upload-complete')&&!changed){f.db[type][0].version++;changed=true;}});await assert.rejects(()=>f.run(row),/上传期间素材发生变化/);check(!f.requests.some(r=>r.method==='PUT'&&r.url.includes('helios-srv')));
  }
  for(const row of [a,b,core.mapping('场景/院子.png'),core.mapping('道具/杯子.png')]){
    f=fixture();await assert.rejects(()=>f.run(row,{allowCreate:false}),/只上传模式/);check(f.requests.every(r=>r.method==='GET'));
    await f.run(row,{upload:false,bytes:null});check(!f.requests.some(r=>r.p.endsWith('/upload-url')));
    const countCreates=()=>f.requests.filter(r=>r.method==='POST'&&(/\/(characters|locations|items)$/.test(r.p)||r.p.endsWith('/lookboards-placeholder'))).length;
    const created=countCreates();await f.run(row,{allowCreate:false});check(countCreates()===created);check(f.requests.some(r=>r.p.endsWith('/upload-url')));
  }
  f=fixture();f.db.characters.push({id:100,name:a.name});await assert.rejects(()=>f.run(a,{allowCreate:false}),/缺少穿搭/);check(f.requests.every(r=>r.method==='GET'));
  f=fixture();await f.run(a,{upload:false,bytes:null});await f.run(b,{upload:false,bytes:null});check(f.db.characters.length===1&&f.db.boards.length===2);check(f.db.boards.every(b=>!b.panel_img_url));
  check(!!core.inspect(a,{characters:[],boards:[]},true,false).error);check(!!core.inspect(a,{characters:[{id:1,name:a.name}],boards:[]},true,false).error);
  console.log(`PASS ${checks} material checks: create-only, upload-only (no creates), combined mode, three image types, multi outfits, duplicates, replacement, recovery and auth/project guards`);
})().catch(e=>{console.error(e);process.exitCode=1;});
