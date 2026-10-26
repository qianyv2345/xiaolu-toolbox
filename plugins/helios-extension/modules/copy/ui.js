(function (root) {
  'use strict';
  function createNotifier(doc, timers = root) {
    let timer = null, revision = 0;
    return function notice(message, {failed = false, pending = false} = {}) {
      const current = ++revision;
      if (timer !== null) timers.clearTimeout(timer);
      timer = null;
      let el = doc.getElementById('xiaolu-copy-notice');
      if (!el) {
        el = doc.createElement('div'); el.id = 'xiaolu-copy-notice';
        el.setAttribute('role', 'status');
        el.style.cssText = 'position:fixed;right:24px;bottom:24px;z-index:2147483647;box-sizing:border-box;max-width:min(460px,calc(100vw - 48px));padding:12px 16px;border-radius:10px;background:var(--popover,#fff8fa);color:var(--popover-foreground,#33252b);box-shadow:0 4px 24px #0003;font:14px/1.6 sans-serif;white-space:pre-wrap;overflow-wrap:anywhere;cursor:pointer';
        el.title = '点击关闭'; doc.body.append(el);
      }
      el.onclick = () => {++revision; if (timer !== null) timers.clearTimeout(timer); timer = null; el.remove();};
      el.style.border = '1px solid ' + (failed ? '#da6b56' : '#FC6C85');
      el.textContent = message;
      if (!pending) timer = timers.setTimeout(() => {
        if (revision === current) {el.remove(); timer = null;}
      }, failed ? 8000 : 3500);
    };
  }
  function copyButton(doc, anchor, label = '复制分镜') {
    const button = doc.createElement('button'); button.type = 'button';
    if(label==='引用复制')button.dataset.xiaoluRefCopy='1';else button.dataset.xiaoluCopy = '1';
    button.className = anchor.className;
    // The action footer wraps at narrow card widths; the model toolbar does not.
    button.style.cssText = 'flex:0 0 auto;max-width:100%;margin:0;';
    button.setAttribute('aria-label', label);
    const icon = doc.createElementNS('http://www.w3.org/2000/svg', 'svg');
    for (const [key, value] of Object.entries({width:'14',height:'14',viewBox:'0 0 24 24',fill:'none',stroke:'currentColor','stroke-width':'1.7','stroke-linecap':'round','stroke-linejoin':'round','aria-hidden':'true'})) icon.setAttribute(key, value);
    icon.style.cssText = 'flex:none;';
    const back = doc.createElementNS('http://www.w3.org/2000/svg', 'path'); back.setAttribute('d','M9 5H5a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2v-2');
    const front = doc.createElementNS('http://www.w3.org/2000/svg', 'rect');
    for (const [key,value] of Object.entries({x:'9',y:'3',width:'12',height:'12',rx:'2'})) front.setAttribute(key,value);
    icon.append(back, front); button.append(icon, doc.createTextNode(label));
    return button;
  }
  const api = {createNotifier, copyButton};
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.XiaoluHeliosCopyUI = api;
})(typeof window === 'undefined' ? globalThis : window);
