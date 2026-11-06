(() => {
  'use strict';
  const channel='xiaolu-material-v1',origin='https://helios-web.crazytalkai.com',server='https://helios-srv.crazytalkai.com:8080/api/v1/';
  const uploads=new Map(),keys=new Map();let busy=false;
  const validId=x=>typeof x==='string'&&/^[\w-]{1,100}$/.test(x);
  const validName=x=>typeof x==='string'&&!!x.trim()&&x.length<=300;
  const fail=message=>{throw Error(message);};
  function check(project){if(location.origin!==origin||!validId(project)||window.XiaoluHeliosProject.id()!==project)fail('当前项目已切换，请重新读取并预览');}
  function objectKey(value){if(typeof value!=='string')return '';try{return /^https:\/\//.test(value)?decodeURIComponent(new URL(value).pathname.replace(/^\/+/,'')):value.replace(/^\/+/, '');}catch{return '';}}
  function board(b){if(b.id==null||typeof b.label!=='string')fail('穿搭接口结构变化');return {id:String(b.id),character_id:String(b.character_id??''),label:b.label,status:b.generation_status||'',version:b.current_panel_version_id??null,hasImage:!!(b.panel_img_url||b.panel_img_url_full),key:objectKey(b.panel_img_url_full||b.panel_img_url)};}
  function entity(x){if(x.id==null||typeof x.name!=='string')fail('素材名称结构变化');const image=x.img_url||x.original_url||(Array.isArray(x.images)?x.images.find(i=>i?.url)?.url:'')||'';return {id:String(x.id),name:x.name,version:x.version??null,key:objectKey(image),hasImage:!!image,status:x.last_image_task?.status||x.generation_status||''};}
  async function request(project,method,path,body){
    check(project);let token;try{token=JSON.parse(localStorage.getItem('helios-auth')||'{}').state?.token;}catch{}
    if(typeof token!=='string'||!token){const e=Error('请先登录 Helios');e.fatal=true;throw e;}
    const r=await fetch(server+path,{method,headers:{Authorization:'Bearer '+token,'Content-Type':'application/json'},credentials:'include',redirect:'error',signal:AbortSignal.timeout(45000),...(body===undefined?{}:{body:JSON.stringify(body)})});
    if(!r.ok){const e=Error(r.status===401?'Helios 登录已失效，请在网页重新登录后再核对':r.status===403?'当前账号无权访问此项目或操作，请检查项目权限':r.status===409?'素材发生冲突，请重新核对后再试':'Helios 请求失败 HTTP '+r.status);e.fatal=[401,403].includes(r.status)||r.status>=500;e.status=r.status;throw e;}
    const d=await r.json();check(project);return d;
  }
  async function list(project,path,key,full=true){
    const out=[],seen=new Set();
    for(let page=0;page<1000;page++){
      const d=await request(project,'GET',path+(page?'?limit=500&offset='+out.length:'')),rows=Array.isArray(d)?d:d[key];
      if(!Array.isArray(rows))fail('列表接口结构变化，请停止并检查');
      let added=0;for(const r of rows){if(r.id==null)fail('列表缺少 ID');if(r.project_id!=null&&String(r.project_id)!==project&&path!=='projects')fail('素材所属项目不一致');const id=String(r.id);if(!seen.has(id)){seen.add(id);out.push(r);added++;}}
      const total=d.total??d.total_count??d.pagination?.total,more=d.has_more??d.pagination?.has_more;
      const paginated=total!==undefined||more!==undefined||d.offset!==undefined||d.limit!==undefined||d.pagination!==undefined;
      if(total!==undefined&&(!Number.isInteger(Number(total))||Number(total)<out.length))fail('列表总数无效');
      if(total!==undefined&&out.length===Number(total))return out;
      if(more===false){if(total!==undefined&&out.length<Number(total))fail('列表分页不完整');return out;}
      if(full&&!paginated)return out;
      if(!rows.length){if(more===true||total!==undefined&&out.length<Number(total))fail('列表分页不完整');return out;}
      if(!added)fail('列表分页重复，已停止创建');
      const limit=Number(d.limit??d.pagination?.limit??500);if(!Number.isInteger(limit)||limit<=0)fail('分页大小无效');
      if(total===undefined&&more!==true&&rows.length<limit)return out;
    }fail('列表超出处理范围');
  }
  async function perform(operation,p){
    check(p.project);const project=p.project,base='projects/'+project;
    const type=()=>{if(!['characters','locations','items'].includes(p.type))fail('素材类型无效');return p.type;};
    const charPath=()=>{if(!validId(p.character))fail('人物 ID 无效');return base+'/characters/'+p.character;};
    const getBoards=async()=> (await list(project,charPath()+'/lookboards','items')).map(board);
    if(operation==='catalogue'){
      const projects=await list(project,'projects','projects',false),current=projects.find(x=>String(x.id)===project);if(!current)fail('未找到当前项目');
      const data={project,name:current.name||current.title||project};
      for(const t of ['characters','locations','items'])data[t]=(await list(project,base+'/'+t,t)).map(entity);
      data.boards=(await list(project,base+'/lookboards','items')).map(board);return data;
    }
    if(operation==='names')return (await list(project,base+'/'+type(),type())).map(entity);
    if(operation==='boards')return getBoards();
    if(operation==='createName'){if(!validName(p.name))fail('素材名无效');await request(project,'POST',base+'/'+type(),{name:p.name});return {};}
    if(operation==='createBoard'){if(!validName(p.label))fail('穿搭名无效');await request(project,'POST',charPath()+'/lookboards-placeholder',{name:p.label});return {};}
    if(operation==='sign'){
      if(p.assetType!==undefined&&!['scene','prop','lookboard'].includes(p.assetType))fail('上传素材类型无效');
      if(!validName(p.name)||!Number.isInteger(p.size)||p.size<=0||p.size>80*1024*1024||!['image/png','image/jpeg','image/webp','image/gif'].includes(p.contentType))fail('图片参数无效（最大 80MB）');
      const d=await request(project,'POST',base+'/upload-url',{name:p.name,size:p.size,content_type:p.contentType,kind:'image'});
      let url;try{url=new URL(d.put_url);}catch{fail('上传地址无效');}
      if(url.protocol!=='https:'||url.username||url.password||typeof d.key!=='string'||!d.key||d.content_type!==p.contentType)fail('上传响应结构变化');
      for(const [id,u]of uploads)if(Date.now()-u.created>3600000)uploads.delete(id);
      const handle=crypto.randomUUID();uploads.set(handle,{project,url:url.href,key:d.key,size:p.size,name:p.name,contentType:p.contentType,assetType:p.assetType||'lookboard',created:Date.now(),stage:'signed'});
      return {handle,key:d.key};
    }
    if(operation==='put'||operation==='complete'){
      const u=uploads.get(p.handle);if(!u||u.project!==project)fail('上传会话失效，请重新选择图片并重试');
      if(operation==='put'){
        if(u.stage!=='signed'||!(p.bytes instanceof ArrayBuffer)||p.bytes.byteLength!==u.size)fail('图片字节或上传步骤不一致');
        u.stage='putting';const r=await fetch(u.url,{method:'PUT',headers:{'Content-Type':u.contentType},body:p.bytes,credentials:'omit',referrerPolicy:'no-referrer',redirect:'error',signal:AbortSignal.timeout(120000)});
        if(!r.ok)fail('原图上传失败 HTTP '+r.status);check(project);u.stage='uploaded';return {};
      }
      if(u.stage!=='uploaded'||p.key!==u.key)fail('上传登记步骤不一致');
      u.stage='completing';const d=await request(project,'POST',base+'/upload-complete',{key:u.key,original_name:u.name,content_type:u.contentType,file_size:u.size,duration_ms:0,kind:'image',...(u.assetType==='lookboard'?{record_asset:false}:{semantic_type:u.assetType})});
      if(d.key!==u.key)fail('上传登记返回的图片不一致');
      if(u.assetType!=='lookboard'&&(typeof d.url!=='string'||!d.url.startsWith('https://')||objectKey(d.url)!==u.key))fail('场景／道具上传登记缺少匹配的图片地址');
      keys.set(u.key,{project,assetType:u.assetType,url:d.url,used:false});uploads.delete(p.handle);return {};
    }
    if(operation==='bindEntity'){
      const t=type(),entry=keys.get(p.key);if(!['locations','items'].includes(t)||!validId(p.item)||!validName(p.name)||!entry||entry.project!==project||entry.used||entry.assetType!==(t==='locations'?'scene':'prop'))fail('素材图片绑定会话失效或不匹配');
      const all=(await list(project,base+'/'+t,t)).map(entity),matches=all.filter(x=>x.name===p.name),current=matches[0];
      if(matches.length!==1||current.id!==p.item||!Number.isSafeInteger(current.version)||current.version!==p.expected||current.key!==p.expectedKey||['queued','processing','running','generating'].includes(current.status)){const e=Error('目标素材已变化，未保存图片，请重新核对');e.notWritten=true;throw e;}
      entry.used=true;
      const d=await request(project,'PUT',base+'/'+t+'/'+p.item,{img_url:entry.url,version:current.version});
      return {version:d?.version??null};
    }
    if(operation==='bind'){
      const entry=keys.get(p.key);if(!entry||entry.project!==project||entry.used||entry.assetType!=='lookboard')fail('图片绑定会话失效或已经提交，请重新核对');
      if(!validId(p.board))fail('穿搭 ID 无效');
      const b=(await getBoards()).find(b=>b.id===p.board);if(!b||b.label!==p.label||String(b.version??'')!==String(p.expected??'')||b.status&&!['pending','done','failed'].includes(b.status))fail('目标穿搭已变化，未写入图片');
      entry.used=true;
      const d=await request(project,'POST',charPath()+'/lookboards/'+p.board+'/panel-versions/upload',{img_url:p.key,description_text:'用户上传：素材上传插件'});
      if(String(d.lookboard_id)!==p.board||d.panel_version_id==null)fail('绑定响应结构变化，请回读确认');return {version:d.panel_version_id};
    }
    fail('未知素材上传操作');
  }
  window.addEventListener('message',async e=>{
    const m=e.data;if(e.source!==window||e.origin!==origin||m?.channel!==channel||m.direction!=='panel'||typeof m.id!=='string'||m.id.length>100)return;
    let acquired=false;
    try{if(busy)fail('素材接口正在处理，请稍候');busy=true;acquired=true;const data=await perform(m.operation,m.payload||{});window.postMessage({channel,direction:'page',id:m.id,ok:true,data},origin);}
    catch(error){window.postMessage({channel,direction:'page',id:m.id,ok:false,error:error.name==='TimeoutError'?'请求超时，结果需要回读核对':error.message,fatal:!!error.fatal,status:error.status,notWritten:!!error.notWritten},origin);}
    finally{if(acquired)busy=false;}
  });
})();
