(function(root){
  'use strict';
  const str=v=>String(v??'');
  function safe(v,max=64){let s=str(v).normalize('NFC').replace(/[<>:"/\\|?*\u0000-\u001f]/g,'_').replace(/[. ]+$/g,'').trim();if(!s||s==='.'||s==='..')s='未命名';if(/^(con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|$)/i.test(s))s='_'+s;return Array.from(s).slice(0,max).join('').replace(/[. ]+$/g,'')||'未命名';}
  function image(o,board=false){const values=board?[o.panel_img_url_full,o.panel_img_url]:[o.original_url,o.img_url,...(Array.isArray(o.images)?o.images.map(x=>x.url):[])];return values.find(v=>{try{return new URL(v).protocol==='https:';}catch{return false;}})||'';}
  function gender(v){return /^(男|男性|male|m)$/i.test(str(v).trim())?'男':/^(女|女性|female|f)$/i.test(str(v).trim())?'女':'待确认';}
  function projectStyle(project){return str(project?.mode).trim().toLowerCase()==='3d'?'3D':'仿真人';}
  function projectConfig(existing,detectedStyle){const style=detectedStyle==='3D'?'3D':'仿真人',config=existing||{era:'古代',characters:{},overrides:{}};const valid=['仿真人','3D'].includes(config.style);if(!['auto','manual'].includes(config.styleMode))config.styleMode=valid?'manual':'auto';config.detectedStyle=style;if(config.styleMode==='auto'||!valid)config.style=style;config.characters||={};config.overrides||={};return config;}
  function catalogue(project,characters,boards,locations,items){
    const rows=[],missing=[],chars=new Map(characters.map(c=>[str(c.id),c]));
    function add(type,o,name,url,extra={}){if(o.id===undefined||o.id===null)throw Error('资产缺少ID，已停止');if(o.project_id&&str(o.project_id)!==str(project.id))throw Error('接口返回了其他项目的资产，已停止');const r={project:str(project.id),projectName:project.name||str(project.id),type,id:str(o.id),name:name||'未命名',url,version:o.current_panel_version_id||o.version||'',...extra};(url?rows:missing).push(r);}
    for(const b of boards){const c=chars.get(str(b.character_id));if(!c)throw Error('穿搭无法对应角色，请刷新目录后重试');add('人物',b,c.name+'_'+(b.label||b.scene_title||'未命名穿搭'),image(b,true),{characterId:str(c.id),characterName:c.name,gender:gender(c.gender)});}
    for(const [type,list] of [['场景',locations],['道具',items]])for(const o of list)add(type,o,o.name,image(o));
    return {rows,missing,projectStyle:projectStyle(project),characters:characters.map(c=>({id:str(c.id),name:c.name,gender:gender(c.gender)}))};
  }
  function path(row,config,ext){const override=config.overrides?.[row.type+':'+row.id]||{},character=config.characters?.[row.characterId]||{};const style=override.style||character.style||config.style,era=override.era||config.era;if(!['仿真人','3D'].includes(style)||!['古代','现代','海外'].includes(era))throw Error('请设置项目风格和分类');let folders=[style,row.type];if(row.type!=='道具')folders.push(era);if(row.type==='人物'){const role=character.role||'配角',g=character.gender||row.gender;folders.push(role==='主要角色'?(g==='男'?'主要角色男':g==='女'?'主要角色女':'待确认'):'配角');}return [...folders,safe(row.name,48)+'_'+safe(row.projectName,38)+'_'+safe(row.id,40)+'.'+ext];}
  function extension(bytes){const b=new Uint8Array(bytes);if(b[0]===137&&b[1]===80&&b[2]===78&&b[3]===71)return 'png';if(b[0]===255&&b[1]===216&&b[2]===255)return 'jpg';if(String.fromCharCode(...b.slice(0,4))==='RIFF'&&String.fromCharCode(...b.slice(8,12))==='WEBP')return 'webp';if(String.fromCharCode(...b.slice(0,6)).match(/^GIF8[79]a$/))return 'gif';throw Error('图片格式不支持或返回内容不是图片（支持 PNG/JPEG/WebP/GIF）');}
  function record(row){const {url,...clean}=row;return clean;}
  const api={safe,image,gender,projectStyle,projectConfig,catalogue,path,extension,record};root.XiaoluAssetsCore=api;if(typeof module!=='undefined')module.exports=api;
})(typeof window!=='undefined'?window:globalThis);
