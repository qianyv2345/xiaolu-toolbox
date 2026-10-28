(function(root){
  'use strict';
  const reduced=()=>!!root.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
  const ease='cubic-bezier(.22,1,.36,1)';
  function enter(node,{duration=180,distance=6,scale=1}={}){
    if(reduced()||!node.animate)return null;
    const previous=node.__xiaoluEnter;previous?.cancel();
    const animation=node.animate([{opacity:0,transform:`translateY(${distance}px) scale(${scale})`},{opacity:1,transform:'translateY(0) scale(1)'}],{duration,easing:ease});
    node.__xiaoluEnter=animation;animation.onfinish=()=>{if(node.__xiaoluEnter===animation)delete node.__xiaoluEnter;};return animation;
  }
  function panel(node){
    let wanted=!node.hidden,animation=null;
    function set(open){
      open=!!open;if(open===wanted&&(!node.hidden||!open))return;wanted=open;
      const current=animation&&root.getComputedStyle?root.getComputedStyle(node):null;
      const from=current?{opacity:current.opacity,transform:current.transform}:null;
      animation?.cancel();animation=null;node.inert=!open;
      if(reduced()||!node.animate){node.hidden=!open;return;}
      node.hidden=false;node.style.transformOrigin='bottom right';
      const closed={opacity:0,transform:'translateY(18px) scale(.975)'},opened={opacity:1,transform:'translateY(0) scale(1)'};
      const next=node.animate([from||(open?closed:opened),open?opened:closed],{duration:open?260:170,easing:ease,fill:'both'});animation=next;
      next.onfinish=()=>{if(animation!==next)return;node.hidden=!wanted;next.cancel();animation=null;};
    }
    return {set,isOpen:()=>wanted};
  }
  const api={enter,panel,reduced};root.XiaoluMotion=api;if(typeof module!=='undefined')module.exports=api;
})(typeof window!=='undefined'?window:globalThis);
