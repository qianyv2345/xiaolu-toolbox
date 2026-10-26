(() => {
  'use strict';
  const decoder=new TextDecoder('utf-8');
  async function zipTextFiles(file) {
    const tail=new DataView(await file.slice(Math.max(0,file.size-65557)).arrayBuffer());let end=-1;
    for(let i=tail.byteLength-22;i>=0;i--)if(tail.getUint32(i,true)===0x06054b50&&i+22+tail.getUint16(i+20,true)===tail.byteLength){end=i;break;}
    if(end<0)throw new Error('这不是有效的XLSX文件');
    const size=tail.getUint32(end+12,true),offset=tail.getUint32(end+16,true);if(size===0xffffffff||offset===0xffffffff)throw new Error('暂不支持ZIP64，请另存较小的XLSX或CSV');
    const center=new DataView(await file.slice(offset,offset+size).arrayBuffer()),entries=new Map();
    for(let p=0;p<center.byteLength;){
      if(center.getUint32(p,true)!==0x02014b50)throw new Error('XLSX目录损坏');
      const n=center.getUint16(p+28,true),extra=center.getUint16(p+30,true),comment=center.getUint16(p+32,true),name=decoder.decode(new Uint8Array(center.buffer,p+46,n));
      if(/^xl\/(workbook\.xml|_rels\/workbook\.xml\.rels|sharedStrings\.xml|worksheets\/sheet[^/]*\.xml)$/.test(name))entries.set(name,{method:center.getUint16(p+10,true),size:center.getUint32(p+20,true),raw:center.getUint32(p+24,true),offset:center.getUint32(p+42,true)});
      p+=46+n+extra+comment;
    }
    return async name=>{
      const e=entries.get(name);if(!e)return '';if(e.raw>32*1024*1024)throw new Error('工作表文字超过32MB，请拆分或另存CSV');
      const head=new DataView(await file.slice(e.offset,e.offset+30).arrayBuffer()),begin=e.offset+30+head.getUint16(26,true)+head.getUint16(28,true);
      if(begin+e.size>file.size)throw new Error('Excel文字条目范围无效');
      const compressed=new Uint8Array(await file.slice(begin,begin+e.size).arrayBuffer()),bytes=e.method===0?compressed:e.method===8?pako.inflateRaw(compressed):null;
      if(!bytes)throw new Error('不支持此Excel压缩格式');if(bytes.length!==e.raw)throw new Error('Excel文字条目不完整');return decoder.decode(bytes);
    };
  }
  const xml=text=>{const d=new DOMParser().parseFromString(text,'application/xml');if(d.querySelector('parsererror'))throw new Error('Excel XML损坏');return d;};
  const elements=(node,name)=>[...node.getElementsByTagNameNS('*',name)];
  async function readXLSX(file) {
    const read=await zipTextFiles(file),work=xml(await read('xl/workbook.xml')),rels=xml(await read('xl/_rels/workbook.xml.rels'));
    const targets=new Map(elements(rels,'Relationship').map(r=>[r.getAttribute('Id'),r.getAttribute('Target')])),sharedText=await read('xl/sharedStrings.xml');
    const shared=sharedText?elements(xml(sharedText),'si').map(si=>elements(si,'t').map(t=>t.textContent).join('')):[],sheets=[];
    for(const sheet of elements(work,'sheet')){
      let target=targets.get(sheet.getAttributeNS('http://schemas.openxmlformats.org/officeDocument/2006/relationships','id'));if(!target)continue;
      target=target.startsWith('/')?target.slice(1):'xl/'+target.replace(/^\.\//,'');const text=await read(target);if(!text)continue;
      const sheetXML=xml(text),rowNodes=elements(sheetXML,'row');const rows=rowNodes.map(row=>{
        const cells=[];for(const c of elements(row,'c')){
          const col=(c.getAttribute('r')||'A1').match(/^[A-Z]+/)[0];let idx=0;for(const ch of col)idx=idx*26+ch.charCodeAt(0)-64;idx--;
          const type=c.getAttribute('t'),v=elements(c,'v')[0]?.textContent||'';
          if(/DISPIMG/i.test(elements(c,'f')[0]?.textContent||'')){cells[idx]='';continue;}
          cells[idx]=type==='s'?(shared[Number(v)]||''):type==='inlineStr'?elements(c,'t').map(t=>t.textContent).join(''):v;
        }return Array.from({length:cells.length},(_,i)=>cells[i]||'');
      });
      const coordinates=ref=>{const m=ref.match(/^([A-Z]+)(\d+)$/);if(!m)throw new Error('Excel合并单元格坐标无效');let col=0;for(const ch of m[1])col=col*26+ch.charCodeAt(0)-64;return {col:col-1,row:Number(m[2])};};
      const rowMap=new Map(rowNodes.map((r,i)=>[Number(r.getAttribute('r')),rows[i]]));
      for(const merged of elements(sheetXML,'mergeCell')){const [from,to]=merged.getAttribute('ref').split(':');if(!to)continue;const a=coordinates(from),b=coordinates(to);if((b.row-a.row+1)*(b.col-a.col+1)>100000)throw new Error('合并单元格范围过大，请另存CSV');const value=rowMap.get(a.row)?.[a.col]||'';for(const [row,cells]of rowMap)if(row>=a.row&&row<=b.row)for(let col=a.col;col<=b.col;col++)if(!cells[col])cells[col]=value;}
      sheets.push({name:sheet.getAttribute('name'),rows:rows.filter(row=>row.some(Boolean))});
    }
    if(!sheets.length)throw new Error('Excel没有可读取的文字工作表');return sheets;
  }
  function parseDelimited(text,sep){
    const rows=[];let row=[],cell='',quoted=false;
    for(let i=0;i<text.length;i++){const c=text[i];if(c==='"'){if(quoted&&text[i+1]==='"'){cell+='"';i++;}else quoted=!quoted;}
      else if(!quoted&&c===sep){row.push(cell);cell='';}else if(!quoted&&(c==='\n'||c==='\r')){if(c==='\r'&&text[i+1]==='\n')i++;row.push(cell);if(row.some(Boolean))rows.push(row);row=[];cell='';}else cell+=c;}
    if(quoted)throw new Error('CSV引号不完整');row.push(cell);if(row.some(Boolean))rows.push(row);return rows;
  }
  window.XiaoluRefFile={readXLSX,parseDelimited};
})();
