const assert=require('node:assert/strict'),fs=require('node:fs'),vm=require('node:vm');
(async()=>{
 const posts=[],calls=[];let listener,release;
 const window={addEventListener:(_,f)=>listener=f,postMessage:v=>posts.push(v)};
 const chrome={runtime:{sendMessage:async m=>{
   if(m.type==='config')return {};
   calls.push(m.payload);
   if(calls.length===1)await new Promise(r=>release=r);
   return {ok:true};
 },onMessage:{addListener(){}}},storage:{onChanged:{addListener(){}}}};
 vm.runInNewContext(fs.readFileSync('plugins/helios-extension/modules/download/bridge.js','utf8'),{window,chrome,location:{origin:'https://helios-web.crazytalkai.com'},setInterval(){}});
 const send=payload=>listener({source:window,origin:'https://helios-web.crazytalkai.com',data:{channel:'xiaolu-helios-download-v1',direction:'page',type:'scan',payload}});
 const first=send({chapter:1,version:1});
 await send({chapter:2,version:1,includeExisting:true});
 await send({chapter:2,version:2,includeExisting:false});
 await send({chapter:3,version:1});
 assert.equal(calls.length,1,'requests stay serial while receiver waits');
 release();await first;
 assert.deepEqual(calls.map(c=>c.chapter),[1,2,3],'different chapters are not dropped');
 assert.equal(calls[1].version,2,'pending chapter uses latest snapshot');
 assert.equal(calls[1].includeExisting,true,'coalescing retains explicit backfill');
 assert(posts.some(p=>p.type==='result'&&p.payload.chapter===2&&p.payload.includeExisting),'ack identifies actual backfill');
 console.log('PASS serial bridge, per-chapter coalescing, latest snapshot and backfill acknowledgement');
})().catch(e=>{console.error(e);process.exitCode=1;});
