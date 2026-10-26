const assert=require('node:assert/strict');
const {label,cards}=require('../plugins/helios-extension/modules/copy/site.js');
function button(text,aria){return {textContent:text,getAttribute:n=>n==='aria-label'?aria:null};}
function container(buttons,parentElement=null){const node={parentElement,querySelectorAll:()=>buttons};for(const b of buttons)b.parentElement=node;return node;}
function fixture(iconOnly){
  const buttons=['插入','引用','站位图','参考视频','生成视频','删除','编辑'].map(n=>button(iconOnly&&n==='插入'?'':n,iconOnly&&n==='插入'?n:null));
  return {buttons,node:container(buttons)};
}
for(const icons of [false,true]){
  const a=fixture(icons),b=fixture(icons),all=[...a.buttons,...b.buttons];
  assert.deepEqual(cards({querySelectorAll:()=>all}),[a.node,b.node]);
}
assert.equal(label(button('','插入')),'插入');
assert.equal(label(button(' 编辑 ')), '编辑');
const incomplete=fixture(true);incomplete.buttons.splice(2,1);
assert.deepEqual(cards({querySelectorAll:()=>incomplete.buttons}),[]);
const a=fixture(true),b=fixture(true),combined=container([...a.buttons,...b.buttons]);
assert.deepEqual(cards({querySelectorAll:()=>combined.querySelectorAll()}),[]);
console.log('旧版文字、新版图标、缺失控件、禁止跨卡片误定位检查通过');
