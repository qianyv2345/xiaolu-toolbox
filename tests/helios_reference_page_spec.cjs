const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const core=require('../plugins/helios-extension/modules/reference/core.js');
const project='c0a24d83-1de0-49da-8745-327693e6a61f',chapter=99;let listener,fetches=[],posts=[],activeChapter=chapter;
let clips=[{id:10,chapter_id:chapter,clip_number:1,version:2,prompt:'@角色甲 手持杯子',generation_status:'draft',detected_refs:[],manual_refs:[{type:'image',name:'站位草图'}]}];
const data={characters:[{id:1,name:'角色甲',project_id:project,img_url:'picture',outfits:[]},{id:2,name:'无图角色',project_id:project,outfits:[]}],locations:[{id:3,name:'房间',project_id:project,img_url:'picture'}],items:[{id:4,name:'杯子',project_id:project,img_url:'picture'}],'project-lookboards':{items:[{id:11,character_id:1,label:'1-1',panel_img_url:'picture'}]},chapters:[{id:chapter,project_id:project,chapter_number:1}],projects:{name:'测试项目'}};
const qc={getQueryData:([k])=>data[k],setQueryData:([k,id],v)=>{assert.equal(k,'clips');assert.equal(id,chapter);clips=v;},getQueryCache:()=>({getAll:()=>[{queryKey:['clips',activeChapter],getObserversCount:()=>1,state:{data:clips}}]})};
const window={XiaoluRefCore:core,addEventListener:(_,fn)=>listener=fn,postMessage:v=>posts.push(v)};
const context={window,location:{pathname:'/projects/'+project,origin:'https://helios-web.crazytalkai.com'},document:{querySelectorAll:()=>[{__reactFiber$test:{memoizedProps:{value:qc}}}]},localStorage:{getItem:()=>JSON.stringify({state:{token:'test-secret'}})},AbortController,setTimeout,clearTimeout,fetch:async(url,options)=>{
 fetches.push({url,options});assert(url.startsWith('https://helios-srv.crazytalkai.com:8080/api/v1/chapters/99/clips'));if(options.method==='PUT'){const body=JSON.parse(options.body);assert.deepEqual(Object.keys(body).sort(),['version','detected_refs','dismissed_refs'].sort());clips=[{...clips[0],...body,version:clips[0].version+1}];}
 return {ok:true,status:200,json:async()=>({clips:structuredClone(clips)})};
}};
vm.runInNewContext(fs.readFileSync('plugins/helios-extension/modules/reference/page.js','utf8'),context);
const call=async(operation,payload)=>{const id=String(posts.length);await listener({source:window,origin:context.location.origin,data:{channel:'xiaolu-table-reference-v1',direction:'panel',id,operation,payload}});return posts.at(-1);};
(async()=>{
 let result=await call('snapshot');assert(result.ok);assert.equal(result.data.clips[0].prompt,'@角色甲 手持杯子');assert.equal(result.data.catalog.length,5);assert.equal(result.data.catalog.filter(c=>c.usable).length,4);assert(!JSON.stringify(result).includes('test-secret'));assert(!JSON.stringify(result).includes('picture'));
 const payload={project,chapter,targets:[{id:10,version:2}],keys:['character:1:11','item:4:base']};
 result=await call('apply',{...payload,keys:['item:999:base']});assert(!result.ok);assert.equal(fetches.length,0);
 result=await call('apply',{...payload,project:'another'});assert(!result.ok);assert.equal(fetches.length,0);
 result=await call('apply',payload);assert(result.ok);assert(result.data.results[0].ok);assert.equal(fetches.filter(f=>f.options.method==='PUT').length,1);assert.equal(clips[0].manual_refs[0].name,'站位草图');assert.equal(clips[0].detected_refs[0].lookboardId,11);
 result=await call('apply',{...payload,targets:[{id:10,version:3}]});assert(result.data.results[0].skipped);assert.equal(fetches.filter(f=>f.options.method==='PUT').length,1);
 const before=fetches.length;result=await call('apply',payload);assert(!result.ok);assert.equal(fetches.length,before);
 result=await call('apply',{...payload,mode:'clear',keys:[],targets:[{id:10,version:3}]});assert(result.ok);assert(result.data.results[0].ok);assert.equal(clips[0].detected_refs.length,0);assert(clips[0].dismissed_refs.includes('character:角色甲'));assert.equal(clips[0].manual_refs[0].name,'站位草图');assert.equal(clips[0].prompt,'@角色甲 手持杯子');
 result=await call('stop');assert(result.ok);assert.equal(result.data.stopping,false);
 const clearBefore=fetches.length;result=await call('apply',{...payload,mode:'clear'});assert(!result.ok);assert.equal(fetches.length,clearBefore);
 clips=[{...clips[0],version:9,prompt:'服务器更新后的提示词'}];result=await call('snapshot',{fresh:true});assert(result.ok);assert.equal(result.data.clips[0].version,9);assert.equal(result.data.clips[0].prompt,'服务器更新后的提示词');assert.equal(fetches.at(-1).options.method,'GET');
 data.items=undefined;result=await call('snapshot');assert(!result.ok);assert(result.error.includes('尚未完整加载'));
 assert(!JSON.stringify(posts).includes('test-secret'));console.log('PASS page bridge: local metadata only, unavailable assets rejected, project/version guards, canonical IDs, reference-only save/readback, dedup, manual refs retained, incomplete catalogue rejected (simulated server)');
})().catch(e=>{console.error(e);process.exitCode=1;});
