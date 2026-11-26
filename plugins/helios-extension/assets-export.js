(function(root){
  'use strict';
  const core=root.XiaoluAssetsCore||(typeof require==='function'?require('./assets-core.js'):null);
  const digest=async bytes=>Array.from(new Uint8Array(await root.crypto.subtle.digest('SHA-256',bytes)),b=>b.toString(16).padStart(2,'0')).join('');
  async function directory(root,parts,create=true){let d=root;for(const p of parts){if(!p||p!==core.safe(p,200))throw Error('导出路径无效');d=await d.getDirectoryHandle(p,{create});}return d;}
  async function read(root,parts){try{const d=await directory(root,parts.slice(0,-1),false);return await (await d.getFileHandle(parts.at(-1))).getFile();}catch(e){if(e.name==='NotFoundError')return null;throw e;}}
  async function write(root,parts,bytes){const d=await directory(root,parts.slice(0,-1)),h=await d.getFileHandle(parts.at(-1),{create:true}),w=await h.createWritable();try{await w.write(bytes);await w.close();}catch(e){try{await w.abort();}catch{}throw e;}}
  async function run({folder,rows,configs,missing=[],fetchImage,concurrency=3,stopped=()=>false,progress=()=>{}}){
    const indexPath=['_导出清单','资产索引.json'];let index={schema:1,records:[]};const old=await read(folder,indexPath);if(old){try{index=JSON.parse(await old.text());if(index.schema!==1||!Array.isArray(index.records))throw Error();}catch{throw Error('资产索引损坏，请选择新目录或检查 _导出清单/资产索引.json');}}
    const report={schema:1,started:new Date().toISOString(),missing:missing.map(core.record),results:[]},urls=new Map(),hashes=new Map(),verified=new Map();
    for(const r of index.records){if(typeof r.hash==='string'&&Array.isArray(r.path))hashes.set(r.project+'|'+r.type+'|'+r.hash,r);}
    const exists=async r=>{const key=r.path.join('/');if(!verified.has(key)){const f=await read(folder,r.path);verified.set(key,!!f&&await digest(await f.arrayBuffer())===r.hash);}return verified.get(key);};
    const identity=r=>r.project+'|'+r.type+'|'+r.id,positions=new Map(index.records.map((r,i)=>[identity(r),i]));let dirty=0,lastSave=Date.now();
    const save=async()=>{await write(folder,indexPath,JSON.stringify(index,null,2));dirty=0;lastSave=Date.now();};
    const width=Math.max(1,Math.min(4,Math.floor(Number(concurrency)||3))),pending=new Map(),inflight=new Map();let next=0;
    function fill(current){while(!stopped()&&next<Math.min(rows.length,current+width)){const n=next++,row=rows[n],key=row.project+'|'+row.type+'|'+row.url;let job=inflight.get(key);if(!job){job={refs:0,promise:urls.has(key)?Promise.resolve({cached:true}):Promise.resolve().then(async()=>{const previous=index.records[positions.get(identity(row))],ext=previous?.path?.at(-1)?.split('.').at(-1);if(previous?.original===true&&['png','jpg','webp','gif'].includes(ext)&&row.version!==undefined&&row.version!==null&&String(row.version)!==''&&String(previous.version)===String(row.version)&&JSON.stringify(previous.path)===JSON.stringify(core.path(row,configs[row.project],ext))&&await exists(previous))return {existing:previous};return {bytes:await fetchImage(row)};}).catch(error=>({error}))};inflight.set(key,job);}job.refs++;pending.set(n,{key,job});}}
    fill(0);
    let processed=0;
    for(let n=0;n<rows.length;n++){if(stopped())break;const row=rows[n],slot=pending.get(n);let result=core.record(row);
      try{
        const group=row.project+'|'+row.type+'|',urlKey=group+row.url;
        let target=urls.get(urlKey),bytes,hash;
        if(target&&!await exists(target))target=null;
        if(!target){const fetched=await slot.job.promise;if(fetched.error)throw fetched.error;if(fetched.existing){target=fetched.existing;result.status='已存在';}else{bytes=fetched.cached?await fetchImage(row):fetched.bytes;if(stopped())break;const ext=core.extension(bytes);hash=await digest(bytes);target=hashes.get(group+hash);if(target&&!await exists(target))target=null;
          if(!target){let parts=core.path(row,configs[row.project],ext),existing=await read(folder,parts);
            if(existing){const same=await digest(await existing.arrayBuffer())===hash;if(!same){const name=parts.at(-1);parts=[...parts.slice(0,-1),name.slice(0,-ext.length-1)+'_v'+hash.slice(0,12)+'.'+ext];existing=await read(folder,parts);if(existing&&await digest(await existing.arrayBuffer())!==hash)throw Error('文件名冲突，已保留原文件');} }
            if(!existing)await write(folder,parts,bytes);
            target={...core.record(row),hash,path:parts};verified.set(parts.join('/'),true);hashes.set(group+hash,target);result.status=existing?'已存在':'已下载';
          }else result.status='重复图片';}
          urls.set(urlKey,target);
        }else result.status='重复图片';
        Object.assign(result,{hash:target.hash,path:target.path,original:true,duplicateOf:result.status==='重复图片'?{id:target.id,name:target.name}:undefined});
        const at=positions.get(identity(row));if(at!==undefined)index.records[at]=result;else{positions.set(identity(row),index.records.length);index.records.push(result);}dirty++;
      }catch(error){result.status='失败';result.error=error.name==='NotAllowedError'?'目录写入权限已失效':error.message;}
      report.results.push(result);progress({processed:++processed,total:rows.length,result});
      pending.delete(n);if(--slot.job.refs===0)inflight.delete(slot.key);if(dirty>=10||(dirty&&Date.now()-lastSave>=1500))await save();fill(n+1);
    }
    if(dirty)await save();
    report.stopped=stopped();report.finished=new Date().toISOString();report.total=rows.length;
    await write(folder,['_导出清单','导出记录_'+Date.now()+'.json'],JSON.stringify(report,null,2));return report;
  }
  const api={run,digest};root.XiaoluAssetsExport=api;if(typeof module!=='undefined')module.exports=api;
})(typeof window!=='undefined'?window:globalThis);
