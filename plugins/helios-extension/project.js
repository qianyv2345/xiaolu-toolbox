(function(root){
  'use strict';
  function fromURL(value){try{const u=new URL(value);return u.origin==='https://helios-web.crazytalkai.com'?u.pathname.match(/^\/projects\/([\w-]+)\/?$/)?.[1]||'':'';}catch{return '';}}
  const api={fromURL,id:()=>fromURL(root.location?.href||'')};
  root.XiaoluHeliosProject=api;if(typeof module!=='undefined')module.exports=api;
})(typeof window!=='undefined'?window:globalThis);
