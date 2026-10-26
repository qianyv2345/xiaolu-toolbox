const assert=require('node:assert/strict'),fs=require('node:fs'),vm=require('node:vm');
const code=fs.readFileSync('plugins/helios-extension/modules/reference/orb.js','utf8');
function fixture(saved){
 const events={},windowEvents={},style={},classes=new Set(),values={},writes=[];let capture=false;
 const window={innerWidth:1280,innerHeight:720,addEventListener:(t,f)=>windowEvents[t]=f};
 const button={style,classList:{add:v=>classes.add(v),remove:v=>classes.delete(v)},addEventListener:(t,f)=>events[t]=f,getBoundingClientRect:()=>({left:style.left?parseFloat(style.left):1200,top:style.top?parseFloat(style.top):640,width:56,height:56}),setPointerCapture:()=>capture=true,hasPointerCapture:()=>capture,releasePointerCapture:()=>capture=false};
 const storage={get:async()=>({'xiaolu-helios-orb-position':saved}),set:async v=>{writes.push(v);Object.assign(values,v);}};
 vm.runInNewContext(code,{window});window.XiaoluOrbDrag.install(button,{storage});
 function send(type,args={}){const e={button:0,isPrimary:true,pointerId:1,clientX:1220,clientY:660,detail:1,preventDefault(){this.prevented=true;},stopImmediatePropagation(){this.stopped=true;},...args};events[type](e);return e;}
 return {button,window,windowEvents,style,values,writes,classes,send};
}
(async()=>{
 let f=fixture();await Promise.resolve();f.send('pointerdown');f.send('pointermove',{clientX:1020,clientY:460});assert.equal(f.style.left,'1000px');assert.equal(f.style.top,'440px');f.send('pointerup');assert.equal(f.writes.length,1);assert(f.send('click').stopped);assert(!f.classes.has('dragging'));
 f.send('pointerdown');f.send('pointerup');assert(!f.send('click').stopped);assert.equal(f.writes.length,1);
 let g=fixture(f.values['xiaolu-helios-orb-position']);await Promise.resolve();assert.equal(g.style.left,'1000px');assert.equal(g.style.top,'440px');
 g.window.innerWidth=400;g.window.innerHeight=300;g.windowEvents.resize();assert(parseFloat(g.style.left)<=336);assert(parseFloat(g.style.top)<=236);
 f=fixture();f.send('pointerdown');f.send('pointermove',{clientX:1223,clientY:662});f.send('pointerup');assert.equal(f.writes.length,0);assert(!f.send('click').stopped);
 f.send('pointerdown');f.send('pointermove',{clientX:-1000,clientY:-1000});f.send('pointercancel');assert.equal(f.style.left,'8px');assert.equal(f.style.top,'8px');assert(!f.classes.has('dragging'));assert(!f.send('click',{detail:0}).stopped);
 f=fixture();f.send('pointerdown',{button:2});f.send('pointermove',{clientX:20});assert.equal(f.writes.length,0);assert.equal(f.style.left,undefined);
 f=fixture({x:NaN,y:Infinity});await Promise.resolve();assert.equal(f.style.left,undefined);
 console.log('PASS orb drag: movement, click suppression, ordinary/keyboard click, 5px threshold, persistence/reload, resize bounds, cancellation, right-click rejection, invalid storage');
})().catch(e=>{console.error(e);process.exitCode=1;});
