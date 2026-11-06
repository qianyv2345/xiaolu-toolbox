(function(root){
  'use strict';
  const types={人物:'characters',场景:'locations',道具:'items'};
  const imageFile=name=>/\.(png|jpe?g|webp|gif)$/i.test(name);
  const base=name=>name.replace(/\.[^.]+$/,'');
  const directory=path=>path.replace(/\\/g,'/').split('/').slice(0,-1).join('/');
  function folderType(name){
    const normalized=name.toLowerCase().replace(/^[\s\[【（(]*\d+[\s\]】）).、_\-]*/,'').replace(/[\s_\-【】\[\]（）()]/g,'').replace(/v\d+$/,'');
    const aliases={人物:['人物','角色','人物图','角色图','人物图片','角色图片','人物素材','角色素材','人物定妆','角色定妆','人物定妆图','角色定妆图','定妆照','人物参考图','角色参考图','characters','character'],场景:['场景','场景图','场景图片','场景素材','场景参考图','环境','环境图','地点','scenes','scene','locations','location'],道具:['道具','道具图','道具图片','道具素材','道具参考图','物品','物品图','props','prop','items','item']};
    return Object.keys(aliases).find(type=>aliases[type].includes(normalized))||'';
  }
  function pathType(path){const parts=directory(path).split('/');for(let i=parts.length-1;i>=0;i--){const type=folderType(parts[i]);if(type)return type;}return '';}
  function mapping(path,defaultType='人物',names=[],separator='-',folders={}){
    const parts=path.replace(/\\/g,'/').split('/'),file=parts.pop(),stem=base(file);
    const parent=parts.join('/'),type=Object.hasOwn(folders,parent)?folders[parent]:pathType(path)||(parent?'':defaultType);
    let name=stem,outfit=type==='人物'?'1':'';
    if(type==='人物'&&!names.includes(stem)){
      // Prefer the longest existing character name. Never strip Q版, brackets or _2.
      const delimiters=separator?[...new Set(['__',separator])]:[];
      const known=names.filter(n=>delimiters.some(d=>stem.startsWith(n+d)&&stem.length>n.length+d.length)).sort((a,b)=>b.length-a.length);
      if(known.length){name=known[0];const d=delimiters.find(d=>stem.startsWith(name+d));outfit=stem.slice(name.length+d.length);}
      else {const d=delimiters.find(d=>stem.indexOf(d)>0&&stem.indexOf(d)<stem.length-d.length);if(d){const at=stem.indexOf(d);name=stem.slice(0,at);outfit=stem.slice(at+d.length);}}
    }
    return {path,type,name,outfit,selected:true,replace:false};
  }
  function match(rows,name,label){const found=rows.filter(r=>r.name===name);if(found.length>1)throw Error(label+'同名重复，请先在网站处理：'+name);return found[0];}
  function target(row){return JSON.stringify([row.type,row.name,row.type==='人物'?row.outfit:'']);}
  function validate(rows,upload=true){
    const seen=new Map(),errors=new Map();
    for(const r of rows.filter(r=>r.selected)){
      if(!types[r.type])errors.set(r,'目录分类待确认，请指定人物／场景／道具');
      else if(!r.name?.trim()||(r.type==='人物'&&!r.outfit?.trim()))errors.set(r,'请填写完整的素材名和穿搭名');
      const k=upload?target(r):JSON.stringify([r.type,r.name]);
      if(upload&&seen.has(k)){errors.set(r,'多张图片指向同一素材／穿搭，请修改或取消勾选');errors.set(seen.get(k),'多张图片指向同一素材／穿搭，请修改或取消勾选');}seen.set(k,r);
    }return errors;
  }
  function inspect(row,catalogue,upload=true,allowCreate=true){
    try{
      if(!types[row.type])return {error:'目录分类待确认'};
      const item=match(catalogue[types[row.type]]||[],row.name,row.type);
      if(!item)return allowCreate?{text:upload?(row.type==='人物'?'新建人物及穿搭':'新建'+row.type+'并上传图片'):(row.type==='人物'?'新建人物及空穿搭':'新建名称')}:{error:'只上传模式：缺少'+row.type+'，请先创建或取消勾选'};
      if(row.type!=='人物'){
        if(!upload)return {text:'名称已存在'};
        if(item.hasImage&&!row.replace)return {text:'已有图片，将跳过',expected:item.version,expectedKey:item.key};
        if(!Number.isSafeInteger(item.version)||item.version<0)return {error:'素材版本缺失，暂不能上传'};
        if(['queued','processing','running','generating'].includes(item.status))return {error:'素材正在生成图片，请稍后再试'};
        return {text:item.hasImage?'替换该素材图片':'上传至现有素材',expected:item.version,expectedKey:item.key};
      }
      const boards=catalogue.boards.filter(b=>String(b.character_id)===String(item.id)&&b.label===row.outfit);
      if(boards.length>1)return {error:'网站已有多个同名穿搭'};
      const board=boards[0];if(!board)return allowCreate?{text:upload?'为已有人物新增穿搭':'为已有人物新建空穿搭'}:{error:'只上传模式：缺少穿搭“'+row.outfit+'”，请先创建或取消勾选'};
      if(!upload)return {text:'人物与穿搭已存在'};
      if(board.hasImage)return {text:row.replace?'替换该穿搭图片':'已有图片，将跳过',expected:board.version};
      if(board.status&&!['pending','done','failed'].includes(board.status))return {error:'该穿搭正在处理，请稍后再试'};
      return {text:'上传至现有空穿搭',expected:board.version};
    }catch(e){return {error:e.message};}
  }
  function mime(bytes){
    const b=new Uint8Array(bytes),str=(a,n)=>String.fromCharCode(...b.slice(a,a+n));
    if(b.length>=8&&[137,80,78,71,13,10,26,10].every((v,i)=>b[i]===v))return 'image/png';
    if(b.length>=3&&b[0]===255&&b[1]===216&&b[2]===255)return 'image/jpeg';
    if(str(0,4)==='RIFF'&&str(8,4)==='WEBP')return 'image/webp';
    if(['GIF87a','GIF89a'].includes(str(0,6)))return 'image/gif';
    throw Error('文件内容不是支持的 PNG/JPEG/WebP/GIF 图片');
  }
  const api={types,imageFile,base,directory,folderType,pathType,mapping,match,target,validate,inspect,mime};
  if(typeof module!=='undefined'&&module.exports)module.exports=api;else root.XiaoluMaterialCore=api;
})(typeof window==='undefined'?globalThis:window);
