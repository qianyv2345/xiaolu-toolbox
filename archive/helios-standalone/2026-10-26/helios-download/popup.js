'use strict';
const el=id=>document.getElementById(id);let enabled=false;
async function call(message){const result=await chrome.runtime.sendMessage(message);if(!result.ok)throw Error(result.error);return result;}
async function refresh(){
  const data=await call({type:'status'});enabled=!!data.enabled;el('toggle').textContent=enabled?'暂停监测':'开启监测';
  el('connect').disabled=!!data.pendingPair;el('connect').textContent=data.pendingPair?'等待工具箱确认…':'连接工具箱';
  if(data.pendingPair){el('status').textContent='请在工具箱弹出的窗口点击“允许连接”。\n如果没有看到，请打开工具箱 Helios 页面。\n关闭此弹窗不会取消连接请求。';return;}
  const desktop=data.desktop;el('status').textContent=(enabled?'网页监测已开启':'网页监测已暂停')+'\n'+(desktop.error?'工具箱：'+desktop.error:'工具箱：'+(desktop.enabled?'接收已启用':'接收已暂停')+'\n目录：'+desktop.root+'\n排队：'+desktop.queued+'　完成：'+desktop.completed+'　失败：'+desktop.failed)+'\n'+(data.last||'')+(data.lastScan?'\n上次检查：'+new Date(data.lastScan).toLocaleTimeString():'')+(data.lastError?'\n'+data.lastError:'');
}
for(const [id,action]of Object.entries({connect:async()=>{await call({type:'connect'});await refresh();},toggle:async()=>{await call({type:'toggle',enabled:!enabled});await refresh();},existing:async()=>{await call({type:'existing'});el('status').textContent='已请求补下载当前集，稍候刷新状态查看结果。';},refresh}))el(id).onclick=()=>action().catch(e=>el('status').textContent=e.message);
refresh().catch(e=>el('status').textContent=e.message);
setInterval(()=>refresh().catch(()=>{}),1500);
