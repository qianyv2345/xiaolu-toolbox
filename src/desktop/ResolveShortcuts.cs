using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using System.Xml;

namespace Xiaolu.Desktop {
    internal sealed class ResolveShortcuts {
        internal string Name,DirectoryPath,Fingerprint;
        byte[] savedConfig,savedPreset;
        internal readonly Dictionary<string,uint[]> Bindings=new Dictionary<string,uint[]>(StringComparer.Ordinal);
        internal readonly HashSet<uint> FirstStrokes=new HashSet<uint>();
        internal static readonly string[] Actions={"viewActiveWindowSelectionTimeline","editSelectItemAtPlayhead","editCopy","editPaste","clipFreezeFrame","clipChangeClipDuration"};
        internal static readonly string[] Labels={"聚焦时间线","选中片段（仅副本阶段）","复制","粘贴","冻结帧","修改片段时长"};
        internal static readonly string[] TemplateActions={"editSelectAll","editMoveClipsDown","editMoveClipsUp"};
        internal static readonly string[] TemplateLabels={"全选（套用片尾模板）","下移片段（跨轨落位）","上移片段（跨轨落位）"};
        internal static string DefaultDirectory {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Blackmagic Design","DaVinci Resolve","Preferences");}}
        static XmlDocument Xml(byte[] bytes){var doc=new XmlDocument{XmlResolver=null};using(var stream=new MemoryStream(bytes))using(var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null}))doc.Load(reader);return doc;}
        internal static ResolveShortcuts Read(string directory){
            byte[] config=File.ReadAllBytes(Path.Combine(directory,"config.user.xml")),preset=File.ReadAllBytes(Path.Combine(directory,"keyboard.preset.xml"));
            return Read(directory,config,preset);
        }
        static ResolveShortcuts Read(string directory,byte[] config,byte[] preset){
            if(config.Length>4*1024*1024||preset.Length>8*1024*1024)throw new InvalidDataException("快捷键配置过大，无法读取。");
            var settings=Xml(config);var active=settings.SelectSingleNode("//CustomKeyboardPreset");var mapping=settings.SelectSingleNode("//KeyboardMappings");
            if(active==null||String.IsNullOrWhiteSpace(active.InnerText)||mapping==null||mapping.InnerText.Trim()!="-1")throw new InvalidDataException("未识别到启用的自定义快捷键方案。请在达芬奇快捷键设置中保存当前方案后重新读取。");
            var blob=Xml(preset).SelectSingleNode("//PresetListBA");if(blob==null)throw new InvalidDataException("快捷键文件缺少方案数据。");
            string hex=blob.InnerText.Trim();if(hex.Length%2!=0)throw new InvalidDataException("快捷键文件不完整。");var bytes=new byte[hex.Length/2];for(int i=0;i<bytes.Length;i++)bytes[i]=Convert.ToByte(hex.Substring(i*2,2),16);
            var input=new QtReader(bytes);if(input.UInt()!=1)throw new InvalidDataException("暂不支持此快捷键配置版本。");int count=input.Count(100);ResolveShortcuts result=null;
            for(int i=0;i<count;i++){
                string name=input.String();var data=new QtReader(input.Block());if(data.UInt()!=1)throw new InvalidDataException("快捷键方案版本不支持。");int entries=data.Count(10000);var parsed=new ResolveShortcuts{Name=name,DirectoryPath=directory};
                for(int j=0;j<entries;j++){
                    string action=data.String();int alternatives=data.Count(32);var values=new List<uint>();
                    for(int k=0;k<alternatives;k++){int length=data.Count(4);uint[] sequence=new uint[length];for(int n=0;n<length;n++)sequence[n]=data.UInt();if(length>0&&sequence[0]!=0)parsed.FirstStrokes.Add(sequence[0]);if(length==1&&sequence[0]!=0)values.Add(sequence[0]);}
                    if(parsed.Bindings.ContainsKey(action))throw new InvalidDataException("快捷键操作重复。");parsed.Bindings[action]=values.Distinct().ToArray();
                }
                if(!data.End)throw new InvalidDataException("快捷键方案存在未识别数据。");
                if(name==active.InnerText.Trim()){if(result!=null)throw new InvalidDataException("当前快捷键方案重名。");result=parsed;}
            }
            if(!input.End||result==null)throw new InvalidDataException("找不到当前启用的快捷键方案："+active.InnerText);
            string signature=result.Name+"\n"+String.Join("\n",result.Bindings.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+String.Join(",",p.Value.Select(v=>v.ToString(System.Globalization.CultureInfo.InvariantCulture)))));
            using(var sha=SHA256.Create())result.Fingerprint=Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(signature)));
            result.savedConfig=config;result.savedPreset=preset;
            return result;
        }
        internal uint Need(string action){uint[] keys;if(!Bindings.TryGetValue(action,out keys)||keys.Length==0)throw new InvalidOperationException("当前方案未绑定："+action);foreach(uint key in keys){try{ToKeys(key);return key;}catch(InvalidOperationException){}}throw new InvalidOperationException("该操作没有受支持的单步快捷键："+action);}
        internal bool HasBinding(string action){uint[] keys;if(!Bindings.TryGetValue(action,out keys)||keys.Length==0)return false;foreach(uint key in keys){try{ToKeys(key);return true;}catch(InvalidOperationException){}}return false;}
        internal void CheckUnchanged(){
            // Compare actual bytes, not timestamps: equal-size rewrites with a
            // restored file date must still invalidate the saved bindings.
            byte[] config=File.ReadAllBytes(Path.Combine(DirectoryPath,"config.user.xml")),preset=File.ReadAllBytes(Path.Combine(DirectoryPath,"keyboard.preset.xml"));
            if(savedConfig!=null&&savedPreset!=null&&config.SequenceEqual(savedConfig)&&preset.SequenceEqual(savedPreset))return;
            if(Read(DirectoryPath,config,preset).Fingerprint!=Fingerprint)throw new InvalidOperationException("达芬奇快捷键方案已变化，请重新读取并预览。");
            savedConfig=config;savedPreset=preset;
        }
        internal static Keys ToKeys(uint qt){
            uint code=qt&0x01ffffff;if((qt&0xe0000000)!=0)throw new InvalidOperationException("不支持此快捷键修饰键。");Keys key;
            if(code>=0x30&&code<=0x39||code>=0x41&&code<=0x5a)key=(Keys)code;
            else if(code>=0x01000030&&code<=0x01000047)key=Keys.F1+(int)(code-0x01000030);
            else {switch(code){case 0x01000000:key=Keys.Escape;break;case 0x01000001:key=Keys.Tab;break;case 0x01000003:key=Keys.Back;break;case 0x01000004:case 0x01000005:key=Keys.Enter;break;case 0x01000007:key=Keys.Delete;break;case 0x01000010:key=Keys.Home;break;case 0x01000011:key=Keys.End;break;case 0x01000012:key=Keys.Left;break;case 0x01000013:key=Keys.Up;break;case 0x01000014:key=Keys.Right;break;case 0x01000015:key=Keys.Down;break;case 0x20:key=Keys.Space;break;case 0x3b:key=Keys.OemSemicolon;break;case 0x27:key=Keys.OemQuotes;break;case 0x2c:key=Keys.Oemcomma;break;case 0x2e:key=Keys.OemPeriod;break;case 0x2f:key=Keys.OemQuestion;break;case 0x5b:key=Keys.OemOpenBrackets;break;case 0x5d:key=Keys.OemCloseBrackets;break;case 0x5c:key=Keys.OemBackslash;break;default:throw new InvalidOperationException("暂不支持此按键编码。");}}
            if((qt&0x10000000)!=0){if(code<0x30||code>0x39)throw new InvalidOperationException("暂不支持此小键盘键。");key=Keys.NumPad0+(int)(code-0x30);}
            if((qt&0x02000000)!=0)key|=Keys.Shift;if((qt&0x04000000)!=0)key|=Keys.Control;if((qt&0x08000000)!=0)key|=Keys.Alt;return key;
        }
        internal string Describe(string action){uint[] values;return Bindings.TryGetValue(action,out values)&&values.Length>0?String.Join(" / ",values.Select(v=>{try{return new KeysConverter().ConvertToString(ToKeys(v));}catch{return "不支持的按键";}})):"未绑定";}
        sealed class QtReader {
            readonly byte[] bytes;int position;internal QtReader(byte[] value){bytes=value;}internal bool End{get{return position==bytes.Length;}}
            internal uint UInt(){if(bytes.Length-position<4)throw new InvalidDataException("快捷键数据截断。");uint value=(uint)bytes[position]<<24|(uint)bytes[position+1]<<16|(uint)bytes[position+2]<<8|bytes[position+3];position+=4;return value;}
            internal int Count(int limit){uint n=UInt();if(n>limit)throw new InvalidDataException("快捷键数据数量异常。");return (int)n;}
            internal byte[] Block(){int length=Count(4*1024*1024);if(length>bytes.Length-position)throw new InvalidDataException("快捷键数据截断。");var value=new byte[length];Buffer.BlockCopy(bytes,position,value,0,length);position+=length;return value;}
            internal string String(){var value=Block();if(value.Length%2!=0)throw new InvalidDataException("快捷键文本损坏。");return Encoding.BigEndianUnicode.GetString(value);}
        }
    }
}
