(function(root){
  'use strict';
  const core=typeof module!=='undefined'&&module.exports?require('./material-core.js'):root.XiaoluMaterialCore;
  const version=b=>String(b?.version??'');
  const same=(a,b)=>String(a??'')===String(b??'');
  async function runRow({row,project,upload=true,allowCreate=true,api,journal,save,bytes,hash}){
    const type=core.types[row.type];if(!type||!row.name?.trim())throw Error('素材映射无效');
    if(row.type==='人物'&&!row.outfit?.trim())throw Error('穿搭名为空');
    if(upload){core.mime(bytes);if(!hash)throw Error('图片校验缺失');}
    const id=JSON.stringify([project,row.type,row.name,row.type==='人物'?row.outfit:'',upload?hash:'names']);
    const j=journal[id]||(journal[id]={});
    async function record(fields){Object.assign(j,fields);await save();}
    async function uploadOriginal(){
      const contentType=core.mime(bytes),fileName=row.path.replace(/\\/g,'/').split('/').at(-1);
      const signed=await api('sign',{name:fileName,size:bytes.byteLength,contentType,assetType:row.type==='场景'?'scene':row.type==='道具'?'prop':'lookboard'});
      await record({stage:'signed',key:signed.key});
      await api('put',{handle:signed.handle,bytes});await record({stage:'uploaded'});
      await api('complete',{key:signed.key,name:fileName,size:bytes.byteLength,contentType,handle:signed.handle});await record({stage:'complete'});
    }
    async function ensure(list,create,field,label){
      let found=await list();if(found.length>1)throw Error(label+'同名重复，请在网站核对');
      if(found.length)return found[0];
      if(!allowCreate)throw Error('只上传模式：缺少'+label+'，请先创建或取消勾选');
      if(j[field]==='uncertain')throw Error(label+'上次创建结果未确认；请在网站核对并补建后重试');
      await record({[field]:'uncertain'});
      // Never repeat a POST on timeout. A readback may resolve a lost response.
      let failure;try{await create();}catch(e){failure=e;}
      if(failure?.fatal)throw failure;
      found=await list();if(found.length!==1)throw Error(label+'创建后未能唯一回读；请在网站核对后重试');
      await record({[field]:'confirmed'});return found[0];
    }
    const item=await ensure(async()=> (await api('names',{type})).filter(x=>x.name===row.name),()=>api('createName',{type,name:row.name}),'nameCreate',row.type);
    if(!upload&&row.type!=='人物'){await record({stage:'done',itemId:item.id});return '名称已就绪';}
    if(row.type!=='人物'){
      const itemId=String(item.id);
      const confirmed=x=>x?.hasImage&&x.key===j.key&&Number.isSafeInteger(x.version)&&x.version>Number(j.originalVersion)&&(!j.version||same(x.version,j.version));
      const read=async()=>{const all=(await api('names',{type})).filter(x=>x.name===row.name);if(all.length!==1||!same(all[0].id,itemId))throw Error('素材名称或条目已变化，请重新核对');return all[0];};
      if(j.stage==='done'&&same(j.itemId,itemId)&&confirmed(item))return '已完成，跳过重复上传';
      if(j.stage==='binding'){
        if(same(j.itemId,itemId)&&confirmed(item)){await record({stage:'done',version:item.version});return '已回读确认上传';}
        throw Error('上次图片保存结果待确认，已停止重复提交；请在网站核对');
      }
      if(item.hasImage&&!row.replace)return '已有图片，已跳过';
      if(!Number.isSafeInteger(item.version)||item.version<0)throw Error('素材版本缺失，无法安全保存图片');
      if(['queued','processing','running','generating'].includes(item.status))throw Error('素材图片正在生成，请稍后再试');
      if(row.replace&&item.hasImage&&(!same(row.expected,item.version)||row.expectedKey!==item.key))throw Error('素材图片在预览后已变化，请重新预览');
      if(j.itemId&&!same(j.itemId,itemId))throw Error('素材条目已变化，请重新核对映射');
      await record({itemId,originalVersion:item.version,originalKey:item.key,version:null});
      await uploadOriginal();
      const before=await read();if(before.version!==j.originalVersion||before.key!==j.originalKey||before.hasImage!==item.hasImage)throw Error('上传期间素材发生变化，未保存图片，请重新预览');
      await record({stage:'binding'});
      let response,failure;try{response=await api('bindEntity',{type,item:itemId,name:row.name,key:j.key,expected:j.originalVersion,expectedKey:j.originalKey});}catch(e){failure=e;}
      if(failure&&(failure.notWritten||[400,401,403,404,409,422].includes(failure.status))){await record({stage:'retryable'});throw failure;}
      if(failure?.fatal)throw failure;
      const after=await read();if(!confirmed(after)||(response?.version!=null&&!same(response.version,after.version)))throw Error('图片保存结果尚未确认，请在网站核对后重试');
      await record({stage:'done',version:after.version});return row.type+'图片已上传';
    }
    if(!row.outfit?.trim())throw Error('穿搭名为空');
    const character=String(item.id);
    let boards=null;
    const board=await ensure(async()=>{boards=await api('boards',{character});return boards.filter(x=>x.label===row.outfit);},()=>api('createBoard',{character,label:row.outfit}),'boardCreate','穿搭');
    if(!upload){await record({stage:'done',itemId:item.id,boardId:board.id});return '人物与穿搭已就绪（未上传图片）';}
    const boardId=String(board.id),hasImage=board.hasImage;
    const confirmed=b=>b?.status==='done'&&b.hasImage&&b.key===j.key&&b.version!=null&&(!j.version||same(b.version,j.version));
    function verifyOthers(all){for(const old of j.others||[]){const now=all.find(b=>same(b.id,old.id));if(!now||now.label!==old.label||version(now)!==old.version)throw Error('其他穿搭同时发生变化，请在网站核对');}}
    if(j.stage==='done'&&same(j.boardId,boardId)&&confirmed(board))return '已完成，跳过重复上传';
    if(j.stage==='binding'){
      if(confirmed(board)){verifyOthers(await api('boards',{character}));await record({stage:'done',version:board.version});return '已回读确认上传';}
      throw Error('上次图片绑定结果待确认，已停止重复提交；请在网站核对');
    }
    if(hasImage&&!row.replace)return '已有图片，已跳过';
    if(board.status&&!['pending','done','failed'].includes(board.status))throw Error('穿搭正在处理，已停止上传');
    if(row.replace&&hasImage&&!same(row.expected,board.version))throw Error('穿搭图片在预览后已变化，请重新预览');
    if(j.boardId&&!same(j.boardId,boardId))throw Error('穿搭档案已变化，请重新核对映射');
    await record({boardId,character,originalVersion:version(board),version:null});
    const others=(boards||await api('boards',{character})).filter(b=>!same(b.id,boardId)).map(b=>({id:b.id,label:b.label,version:version(b)}));
    await record({others});
    // Signatures and file bytes are not journalled; restart before complete gets a fresh upload slot.
    await uploadOriginal();
    const before=(await api('boards',{character})).find(b=>same(b.id,boardId));
    if(!before||before.label!==row.outfit||version(before)!==j.originalVersion||before.hasImage!==hasImage)throw Error('上传期间穿搭发生变化，未绑定图片，请重新预览');
    await record({stage:'binding'});
    let response,failure;
    try{response=await api('bind',{character,board:boardId,label:row.outfit,key:j.key,expected:j.originalVersion});}catch(e){failure=e;}
    if(failure?.fatal)throw failure;
    const after=await api('boards',{character}),current=after.find(b=>same(b.id,boardId));
    if(!confirmed(current)||(response?.version!=null&&!same(response.version,current?.version)))throw Error('图片绑定结果尚未确认，请在网站核对后重试');
    verifyOthers(after);
    await record({stage:'done',version:current.version});return '穿搭图片已上传';
  }
  const api={runRow};if(typeof module!=='undefined'&&module.exports)module.exports=api;else root.XiaoluMaterialEngine=api;
})(typeof window==='undefined'?globalThis:window);
