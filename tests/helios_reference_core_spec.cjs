const assert=require('node:assert/strict'),fs=require('node:fs');
const c=require('../plugins/helios-extension/modules/reference/core.js');let count=0;
const check=(name,fn)=>{fn();count++;console.log('PASS '+name);};
const scope=(s,ep,scene='',mode='scene')=>c.applies(c.parseScope(s,mode),ep,scene);
const sheets=[
 {name:'顺场表',rows:[['集数','场次','主场景','次场景','出场人物','重要道具','要求备注'],['1','1-1','王府','庭院','甲、Q版甲','茶杯','乙要穿红衣'],['1','1-2','王府','屋内','甲','无','备注道具不能引用']]},
 {name:'重要角色定妆表',rows:[['角色','形象','备注','图片'],['甲','','错角色','DISPIMG']]},
 {name:'全部角色服装表',rows:[['角色名称','服装要求','服装名称','出场集数','分配'],['甲','红衣备注','日常1','1-1','人名'],['甲','','日常2','1-2',''],['Q版甲','','Q版衣服','1-1~2-1','']]},
 {name:'场景表',rows:[['主场景','次场景','出场集数','场景要求备注'],['王府','庭院','1-1','请引用错误场景']]},
 {name:'道具表',rows:[['道具名称','出现集数','要求备注/使用场景'],['茶杯','1-1','附带另一个道具'],['红伞','1-2\n2-1',''],['错误道具','待确认','']]}
];
let data;
check('五表分类，定妆图页默认忽略',()=>assert.deepEqual(sheets.map(s=>c.detect(s).type),['continuity','ignore','character','location','item']));
check('原列名出场集数可作场次范围',()=>assert.equal(c.detect(sheets[2]).columns.scope,3));
check('备注、图片、分配均不进入解析规则',()=>{data=c.compile(sheets,sheets.map(c.detect));const json=JSON.stringify(data.rules);for(const t of ['错角色','红衣备注','人名','错误场景','附带另一个道具','DISPIMG'])assert(!json.includes(t));assert.equal(data.issues.length,1);});
for(const [label,value,ep,scene,expected,mode]of [
 ['单场','1-1',1,'1-1',true],['单场不跨场','1-1',1,'1-2',false],['整集候选','1-2',1,'',true],
 ['跨集范围','4-1~8-1',6,'6-2',true],['范围末尾','4-1~8-1',8,'8-2',false],['范围起点','4-2~8-1',4,'4-1',false],
 ['多项','2-1、3-1；4-1~8-1',3,'3-1',true],['换行列表','1-1\n2-1',2,'2-1',true],
 ['字母后缀','23-1b~24-2',23,'23-1a',false],['字母命中','23-1b~24-2',23,'23-1b',true],
 ['闪回独立','1-2闪回a',1,'1-2',false],['闪回命中','1-2闪回a',1,'1-2闪回a',true],
 ['中文范围','第1集至第3集',2,'',true,'episode'],['集数短横线','1-3',2,'',true,'episode'],
 ['场次短横线','1-3',2,'',false,'scene'],['全剧','全剧',999,'999-3',true]
])check('范围解析：'+label,()=>assert.equal(scope(value,ep,scene,mode),expected));
check('坏范围不静默采用有效的一半',()=>assert(c.parseScope('1-1、待确认').error));
check('倒序范围拒绝',()=>assert(c.parseScope('3-1~2-1').error));
const cat=[
 {name:'甲',label:'1-1',ref:{type:'character',id:1,name:'甲',lookboardId:10,lookboard:'1-1'},usable:true},
 {name:'甲',label:'1-2',ref:{type:'character',id:1,name:'甲',lookboardId:11,lookboard:'1-2'},usable:true},
 {name:'Q版甲',label:'1-1~2-1',ref:{type:'character',id:2,name:'Q版甲',lookboardId:12,lookboard:'1-1~2-1'},usable:true},
 {name:'1-1王府庭院',label:'',ref:{type:'location',id:3,name:'1-1王府庭院'},usable:true},
 {name:'茶杯',label:'',ref:{type:'item',id:4,name:'茶杯'},usable:true},
 {name:'红伞',label:'',ref:{type:'item',id:5,name:'红伞'},usable:false}
].map(a=>({...a,key:c.refKey(a.ref)}));
check('同名人物按适用范围选造型，不读服装备注',()=>{const p=c.makePlan(data,cat,1,'1-1').find(r=>r.name==='甲');assert.equal(p.choice,cat[0].key);});
check('真人与Q版人物独立',()=>{const p=c.makePlan(data,cat,1,'1-1');assert(p.some(r=>r.name==='Q版甲'&&r.choice===cat[2].key));assert(p.some(r=>r.name==='甲'));});
check('主次场景组合并匹配网站场次前缀',()=>assert(c.makePlan(data,cat,1,'1-1').some(r=>r.type==='location'&&r.choice===cat[3].key)));
check('无图素材不自动选中',()=>assert.equal(c.makePlan(data,cat,1,'1-2').find(r=>r.name==='红伞').choice,''));
check('同名素材重复时必须手动选',()=>assert.equal(c.makePlan(data,[...cat,{...cat[4],key:'item:99:base',ref:{...cat[4].ref,id:99}}],1,'1-1').find(r=>r.name==='茶杯').choice,''));
check('不存在的素材不模糊猜选',()=>assert.equal(c.makePlan({...data,rules:[{type:'item',name:'大茶杯',outfit:'',scope:c.parseScope('1'),scopeText:'1',source:'x'}]},cat,1)[0].choice,''));
check('只看集数，不从提示词推导场次',()=>assert(c.makePlan(data,cat,1).some(r=>r.outfit==='日常2')));
check('同集不同场次的服装不能互相替代',()=>{
 const d={rules:[{type:'character',name:'甲',outfit:'日常12',scope:c.parseScope('61-3~62-2'),scopeText:'61-3~62-2',source:'x'}]};
 const a={name:'甲',label:'日常8·59-2~61-2',usable:true,key:'character:1:10',ref:{type:'character',id:1,name:'甲',lookboardId:10}};
 assert.equal(c.makePlan(d,[a],61)[0].choice,'');
 a.label='59-2~61-2';assert.equal(c.makePlan(d,[a],61)[0].choice,'');
 a.label='61-3~62-2';assert.equal(c.makePlan(d,[a],61)[0].choice,a.key);
});
check('没有服装名称时也不回退到已知范围不符的唯一造型',()=>{
 const d={rules:[{type:'character',name:'甲',outfit:'',scope:c.parseScope('61-3'),scopeText:'61-3',source:'x'}]};
 const a={name:'甲',label:'59-2~61-2',usable:true,key:'character:1:10',ref:{type:'character',id:1,name:'甲',lookboardId:10}};
 assert.equal(c.makePlan(d,[a],61,'61-3')[0].choice,'');
});
check('refreshDelta长度快路径与不变判定',()=>{
 const a={project:'p1',chapter:1,clips:[{id:1,version:1,status:'draft',prompt:'a',refCount:0}],catalog:[cat[0]]};
 assert.equal(c.refreshDelta(a,JSON.parse(JSON.stringify(a))).changed,false);
 assert.equal(c.refreshDelta(a,{...a,clips:[...a.clips,{id:2,version:1,status:'draft',prompt:'b',refCount:0}]}).changed,true);
 assert.equal(c.refreshDelta(a,{...a,catalog:[...a.catalog,cat[1]]}).changed,true);
});
const source=process.argv[2];
if(source){const actual=JSON.parse(fs.readFileSync(source,'utf8')),mapped=actual.map(c.detect),result=c.compile(actual,mapped);check('真实项目表五张表按结构识别',()=>assert.deepEqual(mapped.map(m=>m.type),['continuity','ignore','character','location','item']));check('真实项目表可用规则超过500条',()=>assert(result.rules.length>500));check('真实表角色规则保留服装名称',()=>assert(result.rules.some(r=>r.type==='character'&&r.outfit==='日常2')));fs.writeFileSync('work/helios-ref-parsed-summary.json',JSON.stringify({sheets:mapped.map(m=>({name:m.sheet,type:m.type})),rules:result.rules.length,issues:result.issues,episode61:c.makePlan(result,[],61).map(r=>({type:r.type,name:r.name,outfit:r.outfit,scope:r.scope}))},null,2));}
async function testApply(){
 const original={id:1,version:2,generation_status:'draft',detected_refs:[],dismissed_refs:['item:茶杯'],manual_refs:[{type:'image',name:'站位草图'}],prompt:'原提示词'};
 let clips,writes;const reset=()=>{clips=[structuredClone(original)];writes=[];};reset();
 const options={targets:[{id:1,version:2}],refs:[cat[4].ref],assertContext:()=>{},read:async()=>structuredClone(clips),write:async(id,body)=>{writes.push(body);clips=[{...clips[0],...body,version:3}];}};
 let result=await c.apply(options);check('追加引用并回读核验',()=>{assert(result[0].ok);assert.equal(writes.length,1);assert.equal(clips[0].detected_refs.length,1);});
 check('保留站位图和提示词，仅写引用相关字段',()=>{assert.deepEqual(Object.keys(writes[0]).sort(),['version','detected_refs','dismissed_refs'].sort());assert.equal(clips[0].prompt,'原提示词');assert.equal(clips[0].manual_refs[0].name,'站位草图');});
 writes=[];result=await c.apply({...options,targets:[{id:1,version:3}]});check('重复添加跳过且不写入',()=>{assert(result[0].skipped);assert.equal(writes.length,0);});
 reset();clips[0].generation_status='generating';result=await c.apply(options);check('生成中不写',()=>{assert(!result[0].ok);assert.equal(writes.length,0);});
 reset();result=await c.apply({...options,targets:[{id:1,version:1}]});check('预览后版本变化不写',()=>{assert(!result[0].ok);assert.equal(writes.length,0);});
 reset();result=await c.apply({...options,write:async()=>{throw Error('网络断开');}});check('保存响应丢失不自动重试且标记待确认',()=>assert(result[0].uncertain));
 reset();result=await c.apply({...options,write:async()=>{}});check('回读不一致不假报成功',()=>assert(result[0].uncertain&&!result[0].ok));
 reset();clips[0].detected_refs=[cat[0].ref];result=await c.apply({...options,refs:[cat[1].ref]});check('已有同一人物另一造型时拒绝叠加',()=>{assert(!result[0].ok);assert.equal(writes.length,0);});
 reset();let ticks=0;result=await c.apply({...options,assertContext:()=>{if(++ticks===2)throw Error('切集');}});check('读取期间切集也不写',()=>{assert(!result[0].ok);assert.equal(writes.length,0);});
 reset();clips.push({...structuredClone(original),id:2});result=await c.apply({...options,targets:[{id:1,version:2},{id:2,version:2}],write:async()=>{throw Error('冲突');}});check('首个目标失败停止后续目标',()=>assert.equal(result.length,1));
 console.log('PASS '+count+' checks (local rules and simulated save/readback)');
}
testApply().catch(e=>{console.error(e);process.exitCode=1;});
