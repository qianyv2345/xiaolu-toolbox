const assert=require('node:assert/strict');
const {addedImage,applySaved,uploadOnce}=require('../plugins/helios-extension/modules/copy/upload.js');
const ref=id=>({type:'image',name:'站位草图',asset_uri:'asset://'+id,url:'projects/test/'+id+'.png'});
let passed=0;
async function test(name,fn){await fn();passed++;console.log('PASS '+name);}
function scenario({old=[ref('old')],savedAt=2,extra=false,fail=false,emptyResponse=false,readFail=false}={}){
  let t=0,reads=0,posts=0,aborts=0,published=null;
  return {
    counts:()=>({reads,posts,aborts,published}),
    options:{clipId:10,timeoutMs:16000,intervalMs:2000,now:()=>t,pause:async ms=>{t+=ms;},
      signalController:{abort:()=>aborts++},
      read:async()=>{reads++;if(readFail&&reads>1)throw new Error('network read failed');return[{id:10,prompt:'不改',manual_refs:reads>savedAt?[...old,ref('new'),...extra?[ref('other')]:[]]:old}];},
      post:()=>{posts++;if(fail)return Promise.reject(new Error('HTTP 504'));if(emptyResponse)return Promise.resolve({manual_refs:old});return new Promise(()=>{});},
      onSaved:clips=>{published=clips;}
    }
  };
}
(async()=>{
  await test('原有站位图不误报成功',async()=>{assert.deepEqual(addedImage([ref('old')],[ref('old')]),{});});
  await test('单张新增站位图可识别，签名缩略图变化不影响身份',async()=>{
    const d=addedImage([ref('old')],[{...ref('old'),display_url:'new signed'},ref('new')]);assert.equal(d.ref.asset_uri,'asset://new');
  });
  await test('并发新增多张或移除旧引用时拒绝确认',async()=>{
    assert.equal(addedImage([ref('old')],[ref('new')]).conflict,true);
    assert.equal(addedImage([],[ref('a'),ref('b')]).conflict,true);
    assert.equal(addedImage([],[{...ref('new'),name:'其他参考图'}]).conflict,true);
  });
  await test('接口一直等待但后台已保存：提前成功，只发一次 POST',async()=>{
    const s=scenario();const r=await uploadOnce(s.options);assert.equal(r.ref.asset_uri,'asset://new');assert.equal(r.elapsedMs,4000);
    assert.equal(s.counts().posts,1);assert.equal(s.counts().aborts,1);assert.equal(s.counts().published[0].manual_refs.length,2);
  });
  await test('504 后后台已保存：不重传，回读确认',async()=>{
    const s=scenario({fail:true});await uploadOnce(s.options);assert.equal(s.counts().posts,1);assert.equal(s.counts().aborts,1);
  });
  await test('504 且后台无新增：明确失败，不重复 POST',async()=>{
    const s=scenario({fail:true,savedAt:999});await assert.rejects(uploadOnce(s.options),/勿重复上传/);assert.equal(s.counts().posts,1);assert.equal(s.counts().published,null);
  });
  await test('接口返回成功但没有新图不能假报成功',async()=>{
    const s=scenario({emptyResponse:true,savedAt:999});await assert.rejects(uploadOnce(s.options),/未回读/);assert.equal(s.counts().published,null);
  });
  await test('回读中参考图发生并发变化时不更新页面',async()=>{
    const s=scenario({extra:true});await assert.rejects(uploadOnce(s.options),/多项变化/);assert.equal(s.counts().published,null);assert.equal(s.counts().posts,1);
  });
  await test('回读持续失败会超时结束，不重传',async()=>{
    const s=scenario({readFail:true});await assert.rejects(uploadOnce(s.options),/无法回读/);assert.equal(s.counts().aborts,1);assert.equal(s.counts().posts,1);
  });
  await test('分镜不存在时不发上传请求',async()=>{
    const s=scenario();s.options.read=async()=>[];await assert.rejects(uploadOnce(s.options),/分镜已移除/);assert.equal(s.counts().posts,0);
  });
  await test('上传完成只合并原分镜引用，保留正在编辑的内容和其他分镜',async()=>{
    const old=[{id:10,version:2,prompt:'正在编辑的文字',manual_refs:[]},{id:11,version:9,prompt:'其他分镜最新'}];
    const server=[{id:10,version:3,prompt:'旧文字',manual_refs:[ref('saved')]},{id:11,version:4,prompt:'旧值'}];
    const saved=applySaved(old,server,10);assert.equal(saved[0].prompt,'正在编辑的文字');assert.equal(saved[0].manual_refs.length,1);assert.equal(saved[1],old[1]);assert.equal(old[0].manual_refs.length,0);
  });
  await test('迟到的上传回读不降低目标分镜版本',async()=>{
    const latest=[{id:10,version:8,prompt:'新保存',manual_refs:[ref('newer')]}];
    assert.equal(applySaved(latest,[{id:10,version:3,manual_refs:[ref('old')]}],10)[0],latest[0]);
  });
  console.log(passed+' 项站位图上传流程检查通过（模拟后台）');
})().catch(e=>{console.error(e);process.exitCode=1;});
