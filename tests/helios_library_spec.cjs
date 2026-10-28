const assert=require('node:assert/strict');
const {create}=require('../plugins/helios-extension/modules/reference/library.js');
const project='c0a24d83-1de0-49da-8745-327693e6a61f',tableKey='xiaolu-ref-data:'+project,namesKey='xiaolu-ref-names:'+project;
const copy=x=>JSON.parse(JSON.stringify(x));
const table={file:'旧表.csv',boundProject:project,data:{rules:[{name:'杯子'}],issues:[]}};
let record={project,version:'',state:{},source:null},counter=0,failSave=false,race=false;
function client(initial={}){
 const values=copy(initial),local={get:async k=>({[k]:values[k]===undefined?undefined:copy(values[k])}),set:async v=>Object.assign(values,copy(v))};
 const api=create({local,parseSource:async file=>({file:file.name,data:{rules:[{name:'新杯子'}],issues:[]}}),send:async(type,p)=>{
  assert.equal(p.project,project);
  if(type==='reference-load')return {ok:true,record:copy(record)};
  if(type==='reference-chunk')return {ok:true,base64:Buffer.from('名称,范围\n新杯子,1-1').toString('base64')};
  if(failSave)throw Error('offline');
  if(race){record.version='race';race=false;}
  if(p.version!==record.version)return {ok:true,conflict:true,record:copy(record)};
  Object.assign(record.state,copy(p.state));record.version='v'+(++counter);return {ok:true,record:copy(record)};
 }});return {...api,values};
}
(async()=>{
 let a=client({[tableKey]:table,[namesKey]:{杯子:'item:1'}});
 await a.sync(project);assert.equal(record.state.table.file,'旧表.csv');assert.deepEqual(record.state.names,{杯子:'item:1'});
 let b=client();assert.equal((await b.sync(project)).changed,true);assert.deepEqual(b.values[tableKey],table);
 await b.storage.set({[namesKey]:{杯子:'item:2'}});failSave=true;await assert.rejects(b.sync(project),/offline/);failSave=false;
 b=client(b.values);await b.sync(project);assert.equal(record.state.names.杯子,'item:2');
 await a.storage.set({[namesKey]:{杯子:'stale'}});await assert.rejects(a.sync(project),/其他页面/);assert.equal(record.state.names.杯子,'item:2');assert.equal(a.values[namesKey].杯子,'stale');
 await a.sync(project,'',true);assert.equal(a.values[namesKey].杯子,'item:2');
 await a.storage.set({[namesKey]:{杯子:'race-local'}});race=true;await assert.rejects(a.sync(project),/刚刚发生变化/);assert.equal(a.values[namesKey].杯子,'race-local');await a.sync(project,'',true);
 // A desktop replacement compiles raw source, and failed saves remain pending.
 const bytes=Buffer.from('名称,范围\n新杯子,1-1');record.source={revision:'source2',file:'新版.csv',bytes:bytes.length};record.version='replacement';delete record.state.table;
 failSave=true;await assert.rejects(a.sync(project),/offline/);assert.equal(a.values[tableKey].file,'新版.csv');failSave=false;
 a=client(a.values);await a.sync(project);assert.equal(record.state.table.sourceRevision,'source2');
 const c=client();await c.sync(project);assert.equal(c.values[tableKey].data.rules[0].name,'新杯子');
 // Re-importing inside the plugin must not be replaced by the old desktop raw file.
 await c.storage.set({[tableKey]:{...table,file:'手动新表.csv'}});await c.sync(project);assert.equal(record.state.table.file,'手动新表.csv');
 console.log('PASS library: migration, new extension restore, offline retry/restart, conflict protection, source replacement, local re-import');
})().catch(e=>{console.error(e);process.exitCode=1;});
