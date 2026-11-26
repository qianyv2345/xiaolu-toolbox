'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path'),vm=require('node:vm');
const core=require('../plugins/helios-extension/assets-core.js'),exporter=require('../plugins/helios-extension/assets-export.js');
const png=Uint8Array.from([137,80,78,71,13,10,26,10,1]),other=Uint8Array.from([...png,2]);
const row=(id,url='https://cdn.test/'+id)=>({project:'p1',projectName:'项目',type:'场景',id,name:'场景'+id,url});
function handle(dir){return {async getDirectoryHandle(name,{create}={}){const p=path.join(dir,name);if(create)await fs.mkdir(p,{recursive:true});return handle(p);},async getFileHandle(name,{create}={}){const p=path.join(dir,name);try{await fs.access(p);}catch(e){if(!create){e.name='NotFoundError';throw e;}}return {async getFile(){const b=await fs.readFile(p);return {text:async()=>b.toString(),arrayBuffer:async()=>b};},async createWritable(){let bytes;return {write:async v=>{bytes=v;},close:async()=>fs.writeFile(p,bytes),abort:async()=>{}};}};}};}
(async()=>{
  assert.equal(core.safe('CON'),'_CON');assert.equal(core.safe('../a:b.'),'.._a_b');assert.equal(core.safe('..'),'未命名');
  assert.equal(core.projectStyle({mode:'3d'}),'3D');assert.equal(core.projectStyle({mode:'normal'}),'仿真人');assert.equal(core.projectStyle({}),'仿真人');
  let automatic=core.projectConfig(undefined,'3D');assert.equal(automatic.style,'3D');assert.equal(automatic.styleMode,'auto');automatic=core.projectConfig(automatic,'仿真人');assert.equal(automatic.style,'仿真人');
  const legacy={style:'仿真人',era:'现代',characters:{c:{style:'3D'}},overrides:{'场景:1':{style:'3D'}}};core.projectConfig(legacy,'3D');assert.equal(legacy.style,'仿真人');assert.equal(legacy.styleMode,'manual');assert.equal(legacy.detectedStyle,'3D');assert.equal(legacy.overrides['场景:1'].style,'3D');
  assert.equal(core.extension(png),'png');assert.throws(()=>core.extension(new Uint8Array([1,2,3])));
  const c=core.catalogue({id:'p1',name:'剧'},[{id:2,name:'主角',gender:'female'}],[{id:3,character_id:2,label:'1/2',panel_img_url_full:'https://cdn.test/1'}],[{id:4,name:'无图'},{id:5,name:'有图',original_url:'https://cdn.test/2'}],[]);
  assert.equal(c.rows.length,2);assert.equal(c.missing.length,1);assert.equal(c.rows[0].gender,'女');assert.equal(c.rows[0].id,'3');assert(!JSON.stringify(core.record(c.rows[0])).includes('https:'));
  assert.throws(()=>core.catalogue({id:'p1'},[],[],[{id:1,project_id:'p2'}],[]));
  const configs={p1:{style:'仿真人',era:'古代',characters:{2:{role:'主要角色',gender:'女'}},overrides:{}}};
  assert.equal(core.path(c.rows[0],configs.p1,'png').join('/'),'仿真人/人物/古代/主要角色女/主角_1_2_剧_3.png');configs.p1.overrides['人物:3']={style:'3D'};assert.equal(core.path(c.rows[0],configs.p1,'png')[0],'3D');
  const dir=await fs.mkdtemp(path.resolve('work/assets-test-')),folder=handle(dir);let fetches=0;
  const rows=[row('1','https://cdn.test/shared?secret=x'),row('2','https://cdn.test/shared?secret=x'),row('3'),{...row('4'),type:'道具'},{...row('5'),project:'p2'}];configs.p2={style:'3D',era:'现代'};
  let report=await exporter.run({folder,rows,configs,fetchImage:async()=>{fetches++;return png;}});
  assert.equal(fetches,4);assert.deepEqual(report.results.map(r=>r.status),['已下载','重复图片','重复图片','已下载','已下载']);assert.equal(report.results[1].duplicateOf.id,'1');
  const indexPath=path.join(dir,'_导出清单/资产索引.json');assert(!String(await fs.readFile(indexPath)).includes('secret'));assert(!JSON.stringify(report).includes('cdn.test'));
  report=await exporter.run({folder,rows:[row('1')],configs,fetchImage:async()=>png});assert.equal(report.results[0].status,'重复图片');
  const first=report.results[0].path;await fs.writeFile(path.join(dir,...first),other);
  report=await exporter.run({folder,rows:[row('1')],configs,fetchImage:async()=>png});assert.equal(report.results[0].status,'已下载');assert.match(report.results[0].path.at(-1),/_v[0-9a-f]{12}\.png$/);assert.deepEqual(new Uint8Array(await fs.readFile(path.join(dir,...first))),other);
  report=await exporter.run({folder,rows:[row('1'),row('bad')],configs,fetchImage:async r=>r.id==='bad'?new Uint8Array([1]):png});assert.equal(report.results[1].status,'失败');
  const emptyDir=await fs.mkdtemp(path.resolve('work/assets-nocreate-'));
  await exporter.run({folder:handle(emptyDir),rows:[{...row('fail-read'),'project':'p1'}],configs,fetchImage:async()=>new Uint8Array([1])});
  assert.deepEqual(await fs.readdir(emptyDir),['_导出清单']);
  await fs.rm(emptyDir,{recursive:true,force:true});await fs.rm(dir,{recursive:true,force:true});
  let stopped=false;report=await exporter.run({folder,rows:[row('cancel')],configs,fetchImage:async()=>{stopped=true;return png;},stopped:()=>stopped});assert(report.stopped);assert.equal(report.results.length,0);
  let active=0,peak=0;const speedRows=Array.from({length:20},(_,i)=>row('speed'+i));report=await exporter.run({folder,rows:speedRows,configs,fetchImage:async r=>{active++;peak=Math.max(peak,active);await new Promise(resolve=>setTimeout(resolve,5));active--;return Uint8Array.from([...png,Number(r.id.slice(5))]);}});assert.equal(peak,3);assert.equal(active,0);assert.equal(report.results.length,20);assert(report.results.every(r=>r.status==='已下载'&&r.path.at(-1).endsWith('.png')));
  // Exercise the actual MAIN bridge: only read requests, pagination and authorized catalogue images.
  let listener;const messages=[],requests=[];const win={XiaoluAssetsCore:core,addEventListener:(event,f)=>listener=f,postMessage:m=>messages.push(m)};
  const context={window:win,location:{origin:'https://helios-web.crazytalkai.com'},localStorage:{getItem:()=>JSON.stringify({state:{token:'private-test-token'}})},AbortSignal,URL,FileReader:class{readAsDataURL(){this.result='data:image/png;base64,'+Buffer.from(png).toString('base64');this.onload();}},Blob,fetch:async(url,options)=>{requests.push({url,options});const p=new URL(url);let data;if(p.pathname==='/api/v1/projects')data={projects:[{id:'p1',name:'项目'}],total:1};else if(p.pathname.endsWith('/characters'))data={characters:[{id:2,name:'角色'}]};else if(p.pathname.endsWith('/lookboards'))data={items:[{id:3,character_id:2,label:'1',panel_img_url_full:'https://cdn.test/ok'}]};else if(p.pathname.endsWith('/locations'))data={locations:[]};else if(p.pathname.endsWith('/items'))data={items:[]};else return {ok:true,blob:async()=>new Blob([png])};return {ok:true,json:async()=>data};}};
  vm.runInNewContext(await fs.readFile('plugins/helios-extension/assets-page.js','utf8'),context);
  const call=async(operation,payload={})=>{await listener({source:win,origin:context.location.origin,data:{channel:'xiaolu-assets-v1',direction:'panel',id:'test',operation,payload}});return messages.at(-1);};
  assert((await call('projects')).ok);assert((await call('catalogue',{project:'p1'})).ok);assert(!(await call('catalogue',{project:'other'})).ok);assert(!(await call('image',{url:'https://untrusted.test'})).ok);assert((await call('image',{url:'https://cdn.test/ok'})).ok);
  assert(!JSON.stringify(messages).includes('private-test-token'));assert(requests.filter(r=>!r.url.includes('/api/')).every(r=>!r.options.headers&&r.options.credentials==='omit'));
  for(const [type,endpoint]of [['场景','locations'],['道具','items']]){requests.length=0;assert((await call('catalogue',{project:'p1',types:[type]})).ok);assert.deepEqual(requests.map(r=>new URL(r.url).pathname),['/api/v1/projects','/api/v1/projects/p1/'+endpoint]);}
  assert(!(await call('catalogue',{project:'p1',types:[]})).ok);
  const oldFetch=context.fetch;
  context.fetch=async(url,options)=>{const u=new URL(url);if(u.pathname.endsWith('/items'))return {ok:true,json:async()=>({items:[{id:9,name:'原图',img_url:'https://cdn.test/source.png?x-tos-process=thumbnail'}]})};if(u.pathname.endsWith('/storage/sign')){assert.equal(u.searchParams.get('key'),'source.png');return {ok:true,json:async()=>({url:'https://cdn.test/full.png'})};}return oldFetch(url,options);};
  assert((await call('catalogue',{project:'p1',types:['道具']})).ok);const signedImage=await call('image',{url:'https://cdn.test/source.png?x-tos-process=thumbnail'});assert(signedImage.ok);assert.equal(signedImage.data.bytes.byteLength,png.length);context.fetch=oldFetch;
  // Asset collection endpoints ignore offset and return their complete list, even above 500.
  for(const count of [500,706])for(const [type,key]of [['场景','locations'],['道具','items']]){
    const paths=[];context.fetch=async(url,options)=>{const pathname=new URL(url).pathname;if(pathname.endsWith('/'+key)){paths.push(url);return {ok:true,json:async()=>({[key]:Array.from({length:count},(_,id)=>({id,name:'资产'+id,original_url:'https://cdn.test/'+id}))})};}return oldFetch(url,options);};
    const result=await call('catalogue',{project:'p1',types:[type]});assert(result.ok,result.error);assert.equal(result.data.rows.length,count);assert.equal(paths.length,1);assert(!paths[0].includes('?'));
  }
  // A genuinely paginated collection must still reject repeats and contradictory totals.
  context.fetch=async(url,options)=>new URL(url).pathname.endsWith('/items')?{ok:true,json:async()=>({items:Array.from({length:500},(_,id)=>({id,name:'资产'+id})),total:706,limit:500,offset:0})}:oldFetch(url,options);
  assert(!(await call('catalogue',{project:'p1',types:['道具']})).ok);
  context.fetch=async(url,options)=>new URL(url).pathname.endsWith('/items')?{ok:true,json:async()=>({items:[{id:1}],total:2,has_more:false})}:oldFetch(url,options);
  assert(!(await call('catalogue',{project:'p1',types:['道具']})).ok);
  context.fetch=async()=>({ok:true,json:async()=>({projects:Array.from({length:500},(_,id)=>({id})) ,total:600})});assert(!(await call('projects')).ok);context.fetch=oldFetch;
  console.log('PASS assets: naming, classification, missing-image skip, type/project scoping, URL/hash dedup, aliases, repeat run, file preservation, cancellation, format failure, bridge auth guards and pagination');
})().catch(e=>{console.error(e);process.exitCode=1;});
