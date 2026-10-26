const assert = require('node:assert/strict');
const {createNotifier, copyButton} = require('../plugins/helios-extension/modules/copy/ui.js');
const nodes = new Map(), jobs = new Map(); let serial = 0;
function element(tag) {return {tag, style:{}, dataset:{}, attrs:{}, children:[],
  setAttribute(k,v) {this.attrs[k]=v;}, append(...items) {this.children.push(...items);},
  remove() {nodes.delete(this.id);}};}
const doc = {getElementById:id=>nodes.get(id), createElement:element, createElementNS:(_,tag)=>element(tag), createTextNode:text=>({text}),
  body:{append:el=>nodes.set(el.id,el)}};
const timers = {setTimeout(fn,ms) {const id=++serial; jobs.set(id,{fn,ms}); return id;}, clearTimeout:id=>jobs.delete(id)};
const notice = createNotifier(doc,timers);
notice('成功');
assert.equal([...jobs.values()][0].ms,3500);
const stale = [...jobs.values()][0].fn;
notice('正在复制',{pending:true});
assert.equal(jobs.size,0);
stale(); assert.equal(nodes.get('xiaolu-copy-notice').textContent,'正在复制');
notice('错误',{failed:true});
assert.equal([...jobs.values()][0].ms,8000);
nodes.get('xiaolu-copy-notice').onclick(); assert.equal(jobs.size,0); assert.equal(nodes.size,0);
notice('自动关闭'); [...jobs.values()][0].fn(); assert.equal(nodes.size,0);
const button = copyButton(doc,{className:'native-footer-action'});
assert.equal(button.className,'native-footer-action');
assert.equal(button.attrs['aria-label'],'复制分镜');
assert.equal(button.title,undefined);
assert.equal(button.children[0].tag,'svg'); assert.equal(button.children[0].attrs['aria-hidden'],'true');
assert.equal(button.children[1].text,'复制分镜');
assert.equal(button.style.cssText.includes('margin:0'),true);
console.log('提示计时、替换防误关、点击关闭、图标和按钮样式检查通过');
