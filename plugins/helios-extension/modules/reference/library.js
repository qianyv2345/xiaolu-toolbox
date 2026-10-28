/* Durable per-project library. No website credentials or generated media are sent. */
(() => {
  'use strict';
  function create({local,send,parseSource,onStatus=()=>{}}){
    let queue=Promise.resolve();
    const fields={table:'xiaolu-ref-data:',names:'xiaolu-ref-names:',selections:'xiaolu-ref-selections:',mapping:'xiaolu-ref-mapping:'};
    const metaKey=p=>'xiaolu-ref-library:'+p;
    const get=async k=>(await local.get(k))[k];
    const enqueue=fn=>{const next=queue.catch(()=>{}).then(fn);queue=next;return next;};
    const storage={get:k=>local.get(k),set:values=>enqueue(async()=>{
      const extra={};
      for(const key of Object.keys(values))for(const [field,prefix]of Object.entries(fields))if(key.startsWith(prefix)){
        const project=key.slice(prefix.length),mk=metaKey(project),meta=extra[mk]||await get(mk)||{};
        meta.dirty={...meta.dirty,[field]:true};extra[mk]=meta;
      }
      await local.set({...values,...extra});
      if(Object.keys(extra).length)onStatus('变更已存本机缓存，等待工具箱备份');
    })};
    async function sync(project,name='',force=false){return enqueue(async()=>{
      const mk=metaKey(project),meta=await get(mk)||{},reply=await send('reference-load',{project});
      if(!reply.ok)throw Error(reply.error||'工具箱顺场表读取失败');
      let record=reply.record,dirty=meta.dirty||{},changed=false;
      const remote=record.state||{},empty=!record.version;
      if(force&&empty)throw Error('工具箱尚无此项目备份，请先同步本页表格');
      if(force)dirty={};
      if(!force&&record.version&&meta.version&&meta.version!==record.version&&Object.keys(dirty).length){
        throw Error('工具箱备份已被其他页面修改，本页选择仍保留。请先导出本页规则，再点“恢复工具箱备份”或刷新后核对。');
      }
      const values={};
      if(force){values[fields.table+project]=null;values[fields.names+project]={};values[fields.selections+project]={scopes:{},clips:{},views:{}};values[fields.mapping+project]=null;changed=true;}
      // A new extension has no local version; the durable library is authoritative.
      if(force||!meta.version&&record.version||meta.version!==record.version){
        for(const [field,prefix]of Object.entries(fields))if(remote[field]!==undefined)values[prefix+project]=remote[field];
        if(record.version&&!meta.version)dirty={};
        changed=Object.keys(values).length>0;
      }
      if(!force&&(!meta.version||empty)){for(const [field,prefix]of Object.entries(fields)){if(remote[field]!==undefined)continue;const value=await get(prefix+project);if(value!==undefined&&value!==null)dirty[field]=true;}}
      let table=values[fields.table+project]||await get(fields.table+project);
      if(dirty.table&&table&&!table.sourceRevision&&record.source&&meta.sourceRevision===record.source.revision){table={...table,sourceRevision:meta.sourceRevision};values[fields.table+project]=table;}
      if(record.source&&table?.sourceRevision!==record.source.revision){
        const source=record.source,parts=[];
        for(let offset=0;offset<source.bytes;){
          const part=await send('reference-chunk',{project,revision:source.revision,offset});
          if(!part.ok)throw Error(part.error||'表格读取失败');
          const bytes=Uint8Array.from(atob(part.base64),c=>c.charCodeAt(0));
          if(!bytes.length||offset+bytes.length>source.bytes)throw Error('工具箱表格读取不完整');
          parts.push(bytes);offset+=bytes.length;
        }
        table=await parseSource(new File(parts,source.file),values[fields.mapping+project]||remote.mapping);
        table={...table,boundProject:project,sourceRevision:source.revision};
        values[fields.table+project]=table;dirty.table=true;changed=true;
        if(table.mapping){values[fields.mapping+project]=table.mapping;dirty.mapping=true;}
      }
      // Keep the source revision when editing columns of the same desktop table.
      if(table&&!table.sourceRevision&&record.source&&meta.sourceRevision===record.source.revision){table={...table,sourceRevision:meta.sourceRevision};values[fields.table+project]=table;}
      if(Object.keys(values).length)await local.set(values);
      // Retain pending uploads across browser restarts or a failed HTTP save.
      await local.set({[mk]:{version:record.version||'',sourceRevision:record.source?.revision||'',dirty}});
      const state={};
      for(const field of Object.keys(dirty)){const value=values[fields[field]+project]??await get(fields[field]+project);if(value!==undefined&&value!==null)state[field]=value;}
      if(Object.keys(state).length){
        const saved=await send('reference-save',{project,name,version:record.version||'',state});
        if(!saved.ok)throw Error(saved.error||'顺场表备份失败');
        if(saved.conflict)throw Error('工具箱表格刚刚发生变化，本页数据已保留，请重新恢复备份后核对。');
        record=saved.record;
      }
      await local.set({[mk]:{version:record.version||'',sourceRevision:record.source?.revision||'',dirty:{}}});
      onStatus(record.version?'已连接工具箱备份 · '+(record.updated||''):'工具箱已连接，尚未保存表格');
      return {changed,record};
    });}
    return {storage,sync,flush:()=>queue};
  }
  if(typeof module!=='undefined')module.exports={create};
  else window.XiaoluRefLibrary={create};
})();
