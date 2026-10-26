'use strict';
async function call(message){const result=await chrome.runtime.sendMessage(message);if(!result?.ok)throw Error(result?.error||'扩展未响应');return result;}
const ui=window.XiaoluHeliosDownloadUI.mount(document.getElementById('download'),{call,openPanel:async()=>{try{await call({type:'open-panel'});window.close();}catch(e){document.getElementById('download').append(document.createTextNode(e.message));}}});
setInterval(()=>ui.refresh(),3000);
