(function(root){
  'use strict';
  function install(button,{storage,onError=()=>{}}){
    const key='xiaolu-helios-orb-position';let drag=null,suppress=false,saved=null,touched=false;
    function bounds(){const r=button.getBoundingClientRect(),w=root.innerWidth,h=root.innerHeight;return {r,x:Math.max(8,w-r.width-8),y:Math.max(8,h-r.height-8)};}
    const clamp=(n,max)=>Math.min(max,Math.max(8,n));
    function place(x,y){const b=bounds();button.style.left=clamp(x,b.x)+'px';button.style.top=clamp(y,b.y)+'px';button.style.right='auto';button.style.bottom='auto';}
    function restore(){if(!saved)return;const b=bounds();place(8+saved.x*Math.max(0,b.x-8),8+saved.y*Math.max(0,b.y-8));}
    function persist(){const b=bounds();saved={x:(clamp(b.r.left,b.x)-8)/Math.max(1,b.x-8),y:(clamp(b.r.top,b.y)-8)/Math.max(1,b.y-8)};storage.set({[key]:saved}).catch(onError);}
    function finish(event){if(!drag||event.pointerId!==drag.id)return;const previous=drag;drag=null;button.classList.remove('dragging');if(previous.moved){suppress=true;persist();}if(button.hasPointerCapture?.(event.pointerId))button.releasePointerCapture(event.pointerId);}
    button.addEventListener('pointerdown',event=>{if(event.button!==0||event.isPrimary===false)return;touched=true;suppress=false;const r=button.getBoundingClientRect();drag={id:event.pointerId,x:event.clientX,y:event.clientY,left:r.left,top:r.top,moved:false};button.setPointerCapture?.(event.pointerId);});
    button.addEventListener('pointermove',event=>{if(!drag||event.pointerId!==drag.id)return;const x=event.clientX-drag.x,y=event.clientY-drag.y;if(!drag.moved&&Math.hypot(x,y)<5)return;drag.moved=true;button.classList.add('dragging');event.preventDefault();place(drag.left+x,drag.top+y);});
    for(const event of ['pointerup','pointercancel','lostpointercapture'])button.addEventListener(event,finish);
    button.addEventListener('click',event=>{if(suppress&&event.detail!==0){suppress=false;event.preventDefault();event.stopImmediatePropagation();}},true);
    root.addEventListener('resize',()=>{if(!drag)restore();});
    root.addEventListener('blur',()=>{if(drag){drag=null;button.classList.remove('dragging');}});
    storage.get(key).then(value=>{const p=value?.[key];if(touched||!p||!Number.isFinite(p.x)||!Number.isFinite(p.y))return;saved={x:Math.max(0,Math.min(1,p.x)),y:Math.max(0,Math.min(1,p.y))};restore();}).catch(onError);
  }
  root.XiaoluOrbDrag={install};if(typeof module!=='undefined')module.exports={install};
})(typeof window!=='undefined'?window:globalThis);
