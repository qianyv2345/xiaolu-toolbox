using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Xiaolu.Desktop {
    internal sealed class FreezeTemplateConfig {
        internal bool Enabled;
        internal string TimelineId="";
        internal string TimelineName="";
        internal string AnchorKey="auto";
        internal int VideoTrack=1;
        internal const string DefaultAudioMode="first_free";
        internal string AudioMode=DefaultAudioMode;
        internal int AudioTrackIndex=3;
        internal int AudioShiftFrames;
        internal string AudioTrackName="END_SFX";
        internal bool AudioAllowCreate=true;
        internal string DurationMode="template";
        internal object AudioRoles;

        internal static string NormalizeAudioMode(string value){
            switch((value??"").Trim().ToLowerInvariant()){
                case "auto": return "auto";
                case "index": return "index";
                case "name": return "name";
                default: return DefaultAudioMode;
            }
        }
        internal static string NormalizeDurationMode(string value){
            return String.Equals((value??"").Trim(),"manual",StringComparison.OrdinalIgnoreCase)?"manual":"template";
        }
        internal static FreezeTemplateConfig FromProject(Settings preferences,string projectId){
            var result=new FreezeTemplateConfig{
                Enabled=preferences.FreezeTemplateEnabledDefault,
                VideoTrack=Math.Max(1,Math.Min(32,preferences.FreezeVideoTrackDefault)),
                AudioMode=NormalizeAudioMode(preferences.FreezeAudioTrackModeDefault),
                AudioTrackIndex=Math.Max(1,Math.Min(64,preferences.FreezeAudioTrackIndexDefault)),
                AudioTrackName=String.IsNullOrWhiteSpace(preferences.FreezeAudioTrackNameDefault)?"END_SFX":preferences.FreezeAudioTrackNameDefault.Trim(),
                AudioAllowCreate=preferences.FreezeAudioAllowCreateDefault,
                DurationMode=NormalizeDurationMode(preferences.FreezeDurationModeDefault)
            };
            if(String.IsNullOrEmpty(projectId))return result;
            var project=Data.Obj(preferences.Project(projectId));
            result.AudioRoles=Data.Get(project,"audioRoles");
            result.AudioShiftFrames=Math.Max(-9999,Math.Min(9999,Data.Number(project,"freezeAudioShiftFrames")));
            object raw;
            if(project.TryGetValue("freezeTemplateEnabled",out raw)&&raw is bool)result.Enabled=(bool)raw;
            if(project.TryGetValue("freezeTemplateTimelineId",out raw))result.TimelineId=Convert.ToString(raw)??"";
            if(project.TryGetValue("freezeTemplateTimelineName",out raw))result.TimelineName=Convert.ToString(raw)??"";
            if(project.TryGetValue("freezeTemplateAnchorKey",out raw)){string anchor=Convert.ToString(raw)??"";result.AnchorKey=String.IsNullOrWhiteSpace(anchor)?"auto":anchor;}
            if(project.TryGetValue("freezeVideoTrack",out raw)){int vt;if(Int32.TryParse(Convert.ToString(raw),out vt)&&vt>=1&&vt<=32)result.VideoTrack=vt;}
            if(project.TryGetValue("freezeAudioTrackMode",out raw))result.AudioMode=NormalizeAudioMode(Convert.ToString(raw));
            if(project.TryGetValue("freezeAudioTrackIndex",out raw)){int ai;if(Int32.TryParse(Convert.ToString(raw),out ai)&&ai>=1&&ai<=64)result.AudioTrackIndex=ai;}
            if(project.TryGetValue("freezeAudioTrackName",out raw)){string an=Convert.ToString(raw)??"";if(!String.IsNullOrWhiteSpace(an)||result.AudioMode=="name")result.AudioTrackName=an.Trim();}
            if(project.TryGetValue("freezeAudioAllowCreate",out raw)&&raw is bool)result.AudioAllowCreate=(bool)raw;
            if(project.TryGetValue("freezeDurationMode",out raw))result.DurationMode=NormalizeDurationMode(Convert.ToString(raw));
            return result;
        }
        internal void WriteToProject(Dictionary<string,object> project){
            project["freezeTemplateEnabled"]=Enabled;
            project["freezeTemplateTimelineId"]=TimelineId??"";
            project["freezeTemplateTimelineName"]=TimelineName??"";
            project["freezeTemplateAnchorKey"]=String.IsNullOrWhiteSpace(AnchorKey)?"auto":AnchorKey;
            project["freezeVideoTrack"]=Math.Max(1,Math.Min(32,VideoTrack));
            project["freezeAudioTrackMode"]=NormalizeAudioMode(AudioMode);
            project["freezeAudioTrackIndex"]=Math.Max(1,Math.Min(64,AudioTrackIndex));
            project["freezeAudioShiftFrames"]=AudioShiftFrames;
            project["freezeAudioTrackName"]=(AudioTrackName??"").Trim();
            project["freezeAudioAllowCreate"]=AudioAllowCreate;
            project["freezeDurationMode"]=NormalizeDurationMode(DurationMode);
        }
        internal void WriteDefaults(Settings preferences){
            preferences.FreezeTemplateEnabledDefault=Enabled;
            preferences.FreezeVideoTrackDefault=Math.Max(1,Math.Min(32,VideoTrack));
            preferences.FreezeAudioTrackModeDefault=NormalizeAudioMode(AudioMode);
            preferences.FreezeAudioTrackIndexDefault=Math.Max(1,Math.Min(64,AudioTrackIndex));
            preferences.FreezeAudioTrackNameDefault=String.IsNullOrWhiteSpace(AudioTrackName)?"END_SFX":AudioTrackName.Trim();
            preferences.FreezeAudioAllowCreateDefault=AudioAllowCreate;
            preferences.FreezeDurationModeDefault=NormalizeDurationMode(DurationMode);
        }
        internal object ToBackendMap(){
            return Data.Map(
                "enabled",Enabled,
                "timelineId",TimelineId??"",
                "anchorKey",String.IsNullOrWhiteSpace(AnchorKey)?"auto":AnchorKey,
                "freezeVideoTrack",Math.Max(1,Math.Min(32,VideoTrack)),
                "audioMode",NormalizeAudioMode(AudioMode),
                "audioTrackIndex",Math.Max(1,Math.Min(64,AudioTrackIndex)),
                "audioTrackName",(AudioTrackName??"").Trim(),
                "audioRoles",AudioRoles,
                "audioShiftFrames",AudioShiftFrames,
                "audioAllowCreate",AudioAllowCreate,
                "durationMode",NormalizeDurationMode(DurationMode)
            );
        }
        internal static string FormatPreview(object plan,string projectName){
            var sb=new StringBuilder();
            string mode=Data.Text(plan,"mode");
            string candidates=String.Join("；",Data.Items(Data.Get(plan,"candidates")).Select(Convert.ToString));
            sb.AppendLine("项目："+(String.IsNullOrEmpty(projectName)?"当前项目":projectName)+"　时间线："+Data.Text(plan,"timeline"));
            sb.AppendLine("取帧位置："+Data.Text(plan,"timecode")+"　播放头下片段："+candidates);
            if(String.IsNullOrEmpty(mode)||mode=="plain"){
                sb.AppendLine("执行模式：仅追加定格画面（未启用片尾模板）");
                sb.AppendLine("片尾插入点："+Data.Text(plan,"endTimecode")+"　追加 "+Data.Text(plan,"duration")+" 秒（"+Data.Text(plan,"durationFrames")+" 帧）");
                sb.Append("请保持只选中一个视频，执行时不会改选上层视频。");
                return sb.ToString();
            }
            sb.AppendLine("执行模式："+Data.Text(plan,"modeLabel"));
            int sourceRate=Data.Number(plan,"templateFps"),targetRate=Data.Number(plan,"fps");
            string rateNote=sourceRate>0&&targetRate>0&&sourceRate!=targetRate
                ?sourceRate+" fps · "+Data.Text(plan,"templateSourceFrames")+" 帧 → "+targetRate+" fps · ":"视频 ";
            sb.AppendLine("所选模板："+Data.Text(plan,"templateName")+"（"+rateNote+Data.Text(plan,"templateDurationFrames")+" 帧 / "+String.Format("{0:0.##}",Convert.ToDouble(Data.Get(plan,"templateDurationSeconds")??0))+" 秒）");
            sb.AppendLine("模板参考点："+Data.Text(plan,"anchorLabel"));
            sb.AppendLine("定格插入位置："+Data.Text(plan,"insertStartTimecode")+" → 目标视频轨 V"+Data.Text(plan,"targetVideoTrack")+"（"+Data.Text(plan,"durationFrames")+" 帧）");
            sb.AppendLine("片尾音效目标轨："+Data.Text(plan,"targetAudioTrackLabel"));
            int offset=Data.Number(plan,"audioOffsetFrames");
            int lead=Math.Max(0,-offset);
            sb.AppendLine("音效偏移："+(offset==0?"0 帧（与画面同步）":(offset<0?"提前 "+lead+" 帧（偏移 "+offset+" 帧）":"延后 "+offset+" 帧"))+"　需新建音轨："+(Data.Bool(plan,"willCreateAudioTrack")?"是":"否"));
            sb.AppendLine("预计新增片段数："+Data.Text(plan,"expectedNewClips")+"　预计最终片尾："+Data.Text(plan,"expectedEndTimecode"));
            sb.Append("轨道锁定/占用预检通过；请保持仅选中一个源视频片段。");
            return sb.ToString();
        }
        internal static string FormatTemplateSummary(object info){
            var sb=new StringBuilder();
            sb.AppendLine("模板时间线："+Data.Text(info,"name")+"（"+Data.Text(info,"fps")+" fps）");
            sb.AppendLine("参考基准点："+Data.Text(info,"anchorLabel"));
            sb.AppendLine("模板视频总时长："+Data.Text(info,"videoDurationFrames")+" 帧（"+String.Format("{0:0.##}",Convert.ToDouble(Data.Get(info,"videoDurationSeconds")??0))+" 秒）　音效提前："+Data.Text(info,"audioLeadFrames")+" 帧");
            sb.AppendLine("素材构成：");
            foreach(var item in Data.Items(Data.Get(info,"items"))){
                string kind=Data.Text(item,"kind")=="video"?"V":"A";
                int offset=Data.Number(item,"offset");
                string offText=offset>=0?"+"+offset:offset.ToString();
                string note=Data.Bool(item,"isAdjustment")?" [调整片段]":(Data.Number(item,"fusionCount")>0?" [含Fusion]":"");
                sb.AppendLine("  · "+kind+Data.Text(item,"track")+" "+Data.Text(item,"name")+note+"　时长 "+Data.Text(item,"duration")+" 帧　相对起点 "+offText+" 帧");
            }
            var issues=Data.Items(Data.Get(info,"issues")).Select(Convert.ToString).Where(x=>!String.IsNullOrEmpty(x)).ToArray();
            if(issues.Length>0){
                sb.AppendLine("检查发现问题：");
                foreach(string issue in issues)sb.AppendLine("  ! "+issue);
            }else{
                sb.Append("模板结构校验通过，可直接用于自动套用。");
            }
            return sb.ToString();
        }
    }
}
