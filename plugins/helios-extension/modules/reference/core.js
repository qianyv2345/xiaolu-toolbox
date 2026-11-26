(function(root){
  'use strict';
  const text=v=>String(v??'').trim();
  const norm=v=>text(v).normalize('NFKC').replace(/[\s·，。、；：,.;:（）()【】\[\]“”"']/g,'').toLowerCase();
  const useful=v=>text(v)&&!['无','暂无','无道具','无人物','无次场景','不涉及','/','—','-'].includes(text(v));
  const names=v=>text(v).split(/[、，,；;\n]+/).map(text).filter(useful);
  const aliases={name:['角色名称','人物名称','角色','人物','姓名','场景名称','地点','道具名称'],outfit:['服装名称','造型名称','穿搭名称'],scope:['出场集数','出现集数','出现场次','适用集数','适用场次','集数/场次','场次范围','适用范围'],episode:['集数','集','episode'],scene:['场次','场号','场次编号'],main:['主场景','场景名称','场景地点','地点'],sub:['次场景','子场景'],characters:['出场人物','在场人物','人物','角色'],props:['重要道具','关键道具','道具']};
  function detect(sheet){
    let best={header:0,columns:{},score:-1};
    for(let i=0;i<Math.min(20,sheet.rows.length);i++){
      const cells=sheet.rows[i].map(norm),columns={};let score=0;
      for(const [key,terms]of Object.entries(aliases)){columns[key]=cells.findIndex(c=>terms.some(t=>norm(t)===c));if(columns[key]>=0)score++;}
      if(score>best.score)best={header:i,columns,score};
    }
    const c=best.columns;let type='ignore';
    if(c.episode>=0&&c.scene>=0&&c.characters>=0)type='continuity';
    else if(c.name>=0&&c.outfit>=0&&c.scope>=0)type='character';
    else if(c.scope>=0&&c.main>=0)type='location';
    else if(c.scope>=0&&c.name>=0&&/道具/i.test(sheet.name+' '+sheet.rows[best.header][c.name]))type='item';
    if(type==='location')c.name=c.main;
    return {sheet:sheet.name,header:best.header,type,mode:'scene',columns:c};
  }
  function cleanScope(value){return text(value).normalize('NFKC').toLowerCase().replace(/第|集|场景|场次/g,'').replace(/[－–—]/g,'-').replace(/[～至到]/g,'~').replace(/[ \t\r]/g,'').replace(/(\d+-\d+[a-z]?)\.(?=\d+-)/g,'$1、').replace(/[·.]$/,'');}
  function point(s){const m=s.match(/^(\d{1,5})(?:-(\d{1,5})(闪回[a-z]?|[a-z])?)?$/);return m?{ep:Number(m[1]),scene:m[2]?Number(m[2]):null,suffix:m[3]||''}:null;}
  const compare=(a,b)=>a.ep-b.ep||(a.scene??0)-(b.scene??0)||a.suffix.localeCompare(b.suffix);
  function parseScope(value,mode='scene'){
    const v=cleanScope(value);if(/^(全集|全剧|全部|全程)$/.test(v))return {all:true,parts:[]};
    if(!v)return {error:'缺少适用集数/场次'};
    const parts=[];
    for(const term of v.split(/[、，,；;\n]+/).filter(Boolean)){
      if(mode==='episode'){
        const m=term.match(/^(\d{1,5})(?:[-~](\d{1,5}))?$/);if(!m||Number(m[1])>Number(m[2]??m[1]))return {error:'无法解析集数范围：'+term};
        parts.push({a:{ep:Number(m[1]),scene:null,suffix:''},b:{ep:Number(m[2]??m[1]),scene:null,suffix:''},episodeOnly:true});continue;
      }
      const span=term.split('~');if(span.length>2)return {error:'无法解析场次范围：'+term};
      const a=point(span[0]),b=point(span[1]??span[0]);
      if(!a||!b||compare(a,b)>0)return {error:'无法解析场次范围：'+term};
      parts.push({a,b,episodeOnly:a.scene===null&&b.scene===null});
    }
    return parts.length?{parts}:{error:'缺少适用范围'};
  }
  function applies(scope,episode,scene=''){
    if(scope.error)return false;if(scope.all)return true;
    const p=scene?point(cleanScope(scene)):null;
    return scope.parts.some(({a,b,episodeOnly})=>{
      if(episode<a.ep||episode>b.ep)return false;
      if(!p||episodeOnly)return true;
      const lower={...a,scene:a.scene??0},upper={...b,scene:b.scene??99999};
      return compare(p,lower)>=0&&compare(p,upper)<=0;
    });
  }
  function compile(sheets,mappings){
    const rules=[],issues=[],scenes=[];let ignored=0;
    for(const mapping of mappings){
      const sheet=sheets.find(s=>s.name===mapping.sheet);if(!sheet||mapping.type==='ignore'){ignored++;continue;}
      const columns=mapping.columns,get=(row,k)=>columns[k]>=0?text(row[columns[k]]):'';
      const need=mapping.type==='continuity'?['episode','scene']:['name','scope'];
      if(need.some(k=>!(columns[k]>=0))){issues.push({sheet:sheet.name,row:0,message:'请指定必需列：'+need.join('、')});continue;}
      let previousEp='';
      const add=(type,name,outfit,raw,row,mode)=>{
        if(!useful(name))return;const scope=parseScope(raw,mode);
        if(scope.error){if(!issues.some(i=>i.sheet===sheet.name&&i.row===row&&i.message===scope.error))issues.push({sheet:sheet.name,row,message:scope.error});return;}
        rules.push({type,name:text(name),outfit:text(outfit),scope,scopeText:text(raw),source:sheet.name+' 第'+row+'行'});
      };
      sheet.rows.slice(Number(mapping.header)+1).forEach((row,offset)=>{
        const line=Number(mapping.header)+offset+2;if(!row.some(useful))return;
        if(mapping.type==='continuity'){
          const explicit=get(row,'episode');if(explicit){const m=explicit.match(/^(?:第\s*)?(\d{1,5})\s*集?$/);previousEp=m?m[1]:'';}
          const scene=get(row,'scene'),p=point(cleanScope(scene));
          if(p&&previousEp&&p.ep!==Number(previousEp)){issues.push({sheet:sheet.name,row:line,message:'集数与场次不一致'});return;}
          const raw=scene||previousEp;if(!raw)return;
          if(p)scenes.push({episode:p.ep,scene});
          for(const name of names(get(row,'characters')))add('character',name,'',raw,line,'scene');
          for(const name of names(get(row,'props')))add('item',name,'',raw,line,'scene');
          const main=get(row,'main'),sub=get(row,'sub');if(useful(main))add('location',main+(useful(sub)&&norm(sub)!==norm(main)?sub:''),'',raw,line,'scene');
        }else{
          const name=get(row,'name'),outfit=get(row,'outfit'),scope=get(row,'scope');
          if(!useful(name)&&!scope&&!outfit)return;
          const sub=mapping.type==='location'?get(row,'sub'):'';
          add(mapping.type,name+(useful(sub)&&norm(sub)!==norm(name)?sub:''),mapping.type==='character'?outfit:'',scope,line,mapping.mode);
        }
      });
    }
    return {schema:1,rules,issues,scenes:[...new Map(scenes.map(s=>[s.episode+':'+s.scene,s])).values()],ignored};
  }
  function labelScope(label){
    const matches=cleanScope(label).match(/\d{1,5}-\d{1,5}(?:闪回[a-z]?|[a-z])?(?:~\d{1,5}-\d{1,5}(?:闪回[a-z]?|[a-z])?)?/g);
    return matches?parseScope(matches.join('、')):{error:'造型名称没有场次范围'};
  }
  function overlap(a,b,ep,scene=''){
    if(a.error||b.error)return false;if(scene)return applies(a,ep,scene)&&applies(b,ep,scene);
    if(a.all)return applies(b,ep);if(b.all)return applies(a,ep);
    const at=p=>p.ep<ep?{ep,scene:0,suffix:''}:p.ep>ep?{ep,scene:99999,suffix:'\uffff'}:{...p,scene:p.scene??0};
    const end=p=>p.ep>ep||p.scene===null?{ep,scene:99999,suffix:'\uffff'}:p;
    return a.parts.some(x=>b.parts.some(y=>ep>=x.a.ep&&ep<=x.b.ep&&ep>=y.a.ep&&ep<=y.b.ep&&compare(at(x.a),end(y.b))<=0&&compare(at(y.a),end(x.b))<=0));
  }
  function ruleKey(r){return r.type+':'+norm(r.name)+':'+norm(r.outfit);}
  function refKey(r){return r.type+':'+r.id+':'+(r.lookboardId??r.outfitIdx??'base');}
  function coreName(value){return norm(value).replace(/^\d{1,5}-\d{1,5}(?:闪回[a-z]?|[a-z])?[·_\-]*/,'');}
  function makePlan(data,catalog,episode,scene=''){
    let active=data.rules.filter(r=>applies(r.scope,episode,scene));
    const dressed=new Set(active.filter(r=>r.type==='character'&&r.outfit).map(r=>norm(r.name)));
    active=active.filter(r=>!(r.type==='character'&&!r.outfit&&dressed.has(norm(r.name))));
    const grouped=new Map();for(const r of active){const k=ruleKey(r);if(!grouped.has(k))grouped.set(k,{...r,sources:[],scopes:[],ranges:[]});grouped.get(k).sources.push(r.source);grouped.get(k).scopes.push(r.scopeText);grouped.get(k).ranges.push(r.scope);}
    const byExact=new Map(),byLocCore=new Map(),scopes=new Map();
    const getScope=label=>{if(!scopes.has(label))scopes.set(label,labelScope(label));return scopes.get(label);};
    for(const c of catalog){
      if(!c.usable)continue;
      const tk=c.ref.type+':'+norm(c.name);
      let list=byExact.get(tk);if(!list){list=[];byExact.set(tk,list);}list.push(c);
      if(c.ref.type==='location'){
        const ck=coreName(c.name);let cl=byLocCore.get(ck);if(!cl){cl=[];byLocCore.set(ck,cl);}cl.push(c);
      }
    }
    return [...grouped.entries()].map(([key,r])=>{
      const rNorm=norm(r.name);
      let exact=byExact.get(r.type+':'+rNorm)||[];
      if(r.type==='location'){
        const coreHits=byLocCore.get(coreName(r.name))||[];
        if(coreHits.length)exact=exact.length?[...new Set([...exact,...coreHits])]:coreHits;
      }
      let hits=exact,reason='';
      if(r.type==='character'){
        const clothes=exact.filter(c=>c.ref.lookboardId!=null||c.ref.outfitIdx!=null);
        if(r.outfit){
          const outfitNorm=norm(r.outfit);
          const named=clothes.filter(c=>norm(c.label)===outfitNorm||text(c.label).split(/[·、；;,\s]+/).some(x=>norm(x)===outfitNorm));
          const scoped=clothes.filter(c=>r.scopes.some(s=>cleanScope(s)===cleanScope(c.label)));
          const tag=outfitNorm.match(/(?:日常|特殊)\d+/)?.[0];
          const ranged=clothes.filter(c=>{
            const other=norm(c.label).match(/(?:日常|特殊)\d+/)?.[0];if(tag&&other&&tag!==other)return false;
            return r.ranges.some(s=>overlap(s,getScope(c.label),episode,scene));
          });
          hits=named.length?named:scoped.length?scoped:ranged;
          if(!hits.length)reason='未按服装名称或适用范围找到造型，请手动选';
        }else{
          const ranged=clothes.filter(c=>applies(getScope(c.label),episode,scene));
          const unscoped=clothes.filter(c=>getScope(c.label).error);
          hits=ranged.length?ranged:unscoped.length?unscoped:clothes.length?[]:exact;
          if(!hits.length&&clothes.length)reason='同名人物的造型范围不适用，请手动核对';
        }
      }
      const unique=[...new Map(hits.map(c=>[c.key,c])).values()];
      if(!reason)reason=unique.length===1?'唯一匹配，勾选后可引用':unique.length?'本集有多个候选，请选择具体素材':'未找到同名素材，请手动选择或检查网站上传';
      return {key,type:r.type,name:r.name,outfit:r.outfit,scope:r.scopes.join('；'),sources:r.sources,choice:unique.length===1?unique[0].key:'',suggested:unique.map(c=>c.key),reason};
    });
  }
  function analyzePrompt(data,catalog,episode,prompt,scene=''){
    if(!text(prompt))throw Error('该分镜没有提示词，请先填写或刷新网页');
    // Segment numbering and timeline shot IDs are not production scene IDs.
    const body=text(prompt).replace(/^\s*[【\[]?提示词编号[^\n]*\n?/,'');
    const sceneBlock=body.match(/【场景】([^]*?)(?=【|$)/)?.[1]||'';
    const marks=[...sceneBlock.matchAll(/(?:^|[\s，,：:])(\d{1,5}-\d{1,5}(?:闪回[a-z]?|[a-z])?)(?=$|[\s，,、；;：:])/gi)].map(m=>m[1]);
    const inferred=[...new Set(marks)].filter(s=>Number(s.split('-')[0])===Number(episode));
    const chosenScene=scene||(inferred.length===1?inferred[0]:'');
    const entries=new Map();
    for(const r of data.rules){const cn=coreName(r.name),k=r.type+':'+cn;if(cn)entries.set(k,{type:r.type,name:r.name,core:cn,key:k});}
    for(const c of catalog){const cn=coreName(c.name),k=c.ref.type+':'+cn;if(cn&&!entries.has(k))entries.set(k,{type:c.ref.type,name:c.name,core:cn,key:k});}
    const found=[],normalized=norm(body),occupied=[];
    const candidates=[...entries.values()].filter(r=>!/^\d+$/.test(r.core)).sort((a,b)=>b.core.length-a.core.length);
    for(const r of candidates){const needle=r.core;let at=-1,hit=false;
      while((at=normalized.indexOf(needle,at+1))>=0){
        if(r.type==='character'&&normalized.includes('@')&&normalized[at-1]!=='@')continue;
        if(!occupied.some(([a,b])=>at>=a&&at+needle.length<=b)){hit=true;occupied.push([at,at+needle.length]);}
      }
      if(hit)found.push(r);
    }
    const wanted=new Set(found.map(r=>r.key)),matchedKeys=new Set();
    const rules=[];for(const r of data.rules){const k=r.type+':'+coreName(r.name);if(wanted.has(k)){rules.push(r);matchedKeys.add(k);}}
    for(const r of found)if(!matchedKeys.has(r.key))rules.push({type:r.type,name:r.name,outfit:'',scope:parseScope(String(episode)),scopeText:String(episode),source:'提示词名称（表格未列出）'});
    const plan=makePlan({...data,rules},catalog,episode,chosenScene);
    const plannedKeys=new Set(plan.map(p=>p.type+':'+coreName(p.name)));
    for(const r of found)if(!plannedKeys.has(r.key))plan.push({key:ruleKey(r),type:r.type,name:r.name,outfit:'',scope:'范围待核对',sources:['提示词提及，但表格适用范围不符'],choice:'',suggested:[],reason:'提示词有此名称，但表格范围不符，请手动核对'});
    return {plan,scene:chosenScene,warnings:[...(!chosenScene?['未确定场次，多套服装需要手动选场次或匹配。']:[]),'文字匹配会包含“不出现／画外”等提及，请在预览中取消不需要的项。']};
  }
  function nameOptions(catalog,type,name,query='',all=false){
    const same=c=>norm(c.name)===norm(name)||type==='location'&&coreName(c.name)===coreName(name);
    const related=c=>type==='location'&&coreName(name).length>=2&&coreName(c.name).length>=2&&(coreName(c.name).includes(coreName(name))||coreName(name).includes(coreName(c.name)));
    return catalog.filter(c=>c.ref.type===type&&c.usable&&(norm(query)?norm(c.name+' '+c.label).includes(norm(query)):all||same(c)||related(c))).sort((a,b)=>Number(same(b))-Number(same(a)));
  }
  function selectionScope({project,episode,scene='',clip}){
    if(!project||!Number.isInteger(Number(episode)))return '';
    const s=point(cleanScope(scene));
    if(s&&s.ep===Number(episode)&&s.scene!==null)return JSON.stringify([project,Number(episode),'scene',s.ep+'-'+s.scene+s.suffix]);
    return clip!==undefined&&clip!==null&&clip!==''?JSON.stringify([project,Number(episode),'clip',String(clip)]):'';
  }
  const memoryRowKey=r=>r.type+':'+norm(r.name);
  function restoreSelection(plan,catalog,records,scope,selected){
    let restored=0,missing=0;const rows=records[scope]||{};
    for(const p of plan){const saved=rows[memoryRowKey(p)];if(!saved)continue;
      selected.delete(p.key);const hit=catalog.find(c=>c.key===saved.choice&&c.usable&&c.ref.type===p.type);
      if(saved.choice&&!hit){p.choice='';p.reason='记住的素材已删除或不可用，请重新选择';missing++;continue;}
      p.choice=hit?.key||'';p.reason='已恢复本'+(scope.includes('"scene"')?'场次':'分镜')+'的手动选择';
      if(hit&&saved.checked)selected.set(p.key,hit.key);restored++;
    }
    return {restored,missing};
  }
  function refreshDelta(before,after){
    if(!before||before.project!==after.project||before.chapter!==after.chapter)return {context:true,changed:true};
    if(before.clips.length!==after.clips.length||before.catalog.length!==after.catalog.length)return {context:false,changed:true};
    const fields=c=>[c.id,c.version,c.status,c.prompt,c.refCount];
    return {context:false,changed:JSON.stringify(before.clips.map(fields))!==JSON.stringify(after.clips.map(fields))||JSON.stringify(before.catalog)!==JSON.stringify(after.catalog)};
  }
  const clone=v=>JSON.parse(JSON.stringify(v));
  function stable(refs){return JSON.stringify((refs||[]).map(r=>{const v={...r};delete v.display_url;return v;}).map(r=>Object.fromEntries(Object.entries(r).sort(([a],[b])=>a.localeCompare(b)))));}
  async function apply({read,write,assertContext,targets,refs=[],onSaved,mode='add',shouldStop=()=>false}){
    const results=[],unique=[...new Map(refs.map(r=>[refKey(r),r])).values()];
    if(!['add','clear'].includes(mode))throw Error('未知引用操作');
    if((mode==='add'&&!unique.length)||!targets.length)throw new Error('请勾选素材和目标分镜');
    if(new Set(targets.map(t=>t.id)).size!==targets.length)throw new Error('目标分镜重复');
    for(const target of targets){let sent=false;
      try{
        if(shouldStop()){results.push({id:target.id,ok:true,stopped:true});break;}
        assertContext();const clips=await read();assertContext();const current=clips.find(c=>c.id===target.id);
        if(!current||current.version!==target.version)throw new Error('分镜已变化，请刷新预览');
        if(!Number.isInteger(current.version))throw new Error('分镜版本无效');
        if(['queued','generating','processing'].includes(current.generation_status))throw new Error('目标正在生成，暂不能修改引用');
        const removable=new Set(['character','location','item']);
        const removed=mode==='clear'?(current.detected_refs||[]).filter(r=>removable.has(r.type)):[];
        const detected=clone((current.detected_refs||[]).filter(r=>mode!=='clear'||!removable.has(r.type)));
        for(const ref of mode==='clear'?[]:unique){
          if(ref.type==='character'&&detected.some(r=>r.type==='character'&&r.id===ref.id&&refKey(r)!==refKey(ref)))throw new Error('目标已有该人物的另一造型，请先在网站核对');
          if(!detected.some(r=>refKey(r)===refKey(ref)))detected.push(clone(ref));
        }
        const chosen=new Set(unique.map(r=>r.type+':'+r.name));
        const dismissed=mode==='clear'?[...new Set([...(current.dismissed_refs||[]),...removed.map(r=>r.type+':'+r.name)])]:(current.dismissed_refs||[]).filter(k=>!chosen.has(k));
        if(stable(detected)===stable(current.detected_refs)&&JSON.stringify(dismissed)===JSON.stringify(current.dismissed_refs||[])){results.push({id:target.id,ok:true,skipped:true});continue;}
        assertContext();sent=true;await write(target.id,{version:current.version,detected_refs:detected,dismissed_refs:dismissed});
        const after=await read();assertContext();const saved=after.find(c=>c.id===target.id);
        if(!saved||stable(saved.detected_refs)!==stable(detected)||JSON.stringify(saved.dismissed_refs||[])!==JSON.stringify(dismissed))throw new Error('保存回读不一致，请到网站核对');
        onSaved?.(after);results.push({id:target.id,ok:true});
      }catch(e){results.push({id:target.id,ok:false,uncertain:sent&&e.status!==409,error:e.message});break;}
    }
    return results;
  }
  const api={norm,names,detect,parseScope,applies,compile,makePlan,analyzePrompt,nameOptions,selectionScope,memoryRowKey,restoreSelection,refreshDelta,labelScope,refKey,ruleKey,apply};
  if(typeof module!=='undefined')module.exports=api;root.XiaoluRefCore=api;
})(typeof window!=='undefined'?window:globalThis);
