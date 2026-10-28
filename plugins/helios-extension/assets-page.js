(() => {
  'use strict';
  const channel='xiaolu-assets-v1',core=window.XiaoluAssetsCore,allowed=new Map();let working=false;
  async function get(path){const token=JSON.parse(localStorage.getItem('helios-auth')||'{}').state?.token;if(!token)throw Error('请先登录Helios');const r=await fetch('https://helios-srv.crazytalkai.com:8080/api/v1/'+path,{headers:{Authorization:'Bearer '+token},credentials:'include',redirect:'error',signal:AbortSignal.timeout(30000)});if(!r.ok)throw Error('Helios读取失败 HTTP '+r.status);return r.json();}
  async function list(path,key){
    // Project asset endpoints return a complete collection without pagination metadata.
    // In particular /items can return >500 rows and ignores limit/offset.
    const fullCollection=/^projects\/[\w-]+\/(characters|lookboards|locations|items)$/.test(path);
    const label={projects:'项目',characters:'人物',locations:'场景',items:'道具/穿搭'}[key]||key;
    let result=[],seen=new Set();
    for(let page=0;page<1000;page++){
      const d=await get(path+(fullCollection&&page===0?'':'?limit=500&offset='+result.length)),a=Array.isArray(d)?d:d[key];
      if(!Array.isArray(a))throw Error(label+'目录结构变化，请刷新后重试');
      let added=0;for(const o of a){if(o.id===undefined||o.id===null)throw Error(label+'目录缺少资产ID');const id=String(o.id);if(!seen.has(id)){seen.add(id);result.push(o);added++;}}
      const total=d.total??d.total_count??d.pagination?.total,more=d.has_more??d.pagination?.has_more;
      const paginated=total!==undefined||more!==undefined||d.offset!==undefined||d.limit!==undefined||d.pagination!==undefined;
      if(fullCollection&&!paginated)return result;
      if(total!==undefined&&(!Number.isFinite(Number(total))||Number(total)<0))throw Error(label+'目录总数无效');
      if(total!==undefined&&result.length>=Number(total))return result;
      if(more===false){if(total!==undefined&&result.length<Number(total))throw Error(label+'目录总数与分页结果不一致');return result;}
      if(!a.length){if(more===true||(total!==undefined&&result.length<Number(total)))throw Error(label+'目录分页不完整，请稍后重试');return result;}
      if(!added)throw Error(label+'接口分页重复，未导出不完整目录');
      const limit=Number(d.limit??d.pagination?.limit??500);
      if(total===undefined&&more!==true&&a.length<limit)return result;
    }
    throw Error(label+'目录过大，请分批处理');
  }
  window.addEventListener('message',async e=>{
    if(e.source!==window||e.origin!==location.origin||e.data?.channel!==channel||e.data.direction!=='panel')return;
    const {id,operation,payload={}}=e.data;if(typeof id!=='string'||id.length>100)return;
    try{let data;
      if(operation==='projects'){if(working)throw Error('正在读取，请稍候');working=true;try{data=(await list('projects','projects')).map(p=>({id:String(p.id),name:p.name||p.title||String(p.id),style:core.projectStyle(p)}));}finally{working=false;}}
      else if(operation==='catalogue'){if(working)throw Error('正在读取，请稍候');working=true;try{if(!/^[\w-]{1,80}$/.test(payload.project))throw Error('项目ID无效');const types=payload.types||['人物','场景','道具'];if(!Array.isArray(types)||!types.length||types.some(t=>!['人物','场景','道具'].includes(t)))throw Error('请选择有效资产类型');const base='projects/'+payload.project;const projects=await list('projects','projects'),p=projects.find(x=>String(x.id)===payload.project);if(!p)throw Error('项目不存在或无权访问');const c=types.includes('人物')?await list(base+'/characters','characters'):[],b=types.includes('人物')?await list(base+'/lookboards','items'):[],l=types.includes('场景')?await list(base+'/locations','locations'):[],i=types.includes('道具')?await list(base+'/items','items'):[];data=core.catalogue(p,c,b,l,i);for(const r of data.rows)allowed.set(r.url,r.project);}finally{working=false;}}
      else if(operation==='image'){if(!allowed.has(payload.url))throw Error('图片不在已读取目录中');let url=payload.url;const parsed=new URL(url);if(parsed.searchParams.has('x-tos-process')||parsed.searchParams.has('x-oss-process')){const signed=await get('projects/'+allowed.get(url)+'/storage/sign?key='+encodeURIComponent(parsed.pathname.replace(/^\/+/,'')));if(typeof signed.url!=='string'||new URL(signed.url).protocol!=='https:')throw Error('原图地址无效');url=signed.url;}const r=await fetch(url,{credentials:'omit',referrerPolicy:'no-referrer',signal:AbortSignal.timeout(60000)});if(!r.ok)throw Error('原图读取失败 HTTP '+r.status);const blob=await r.blob();if(blob.size>80*1024*1024)throw Error('图片超过80MB限制');const bytes=await blob.arrayBuffer();core.extension(bytes);data={bytes};}
      else throw Error('未知资产操作');
      window.postMessage({channel,direction:'page',id,ok:true,data},location.origin);
    }catch(error){window.postMessage({channel,direction:'page',id,ok:false,error:error.name==='TimeoutError'?'请求超时，请重试':error.message},location.origin);}
  });
})();
