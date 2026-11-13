using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xiaolu.Desktop {
    internal static class TrackSwitchRule {
        static HashSet<int> Parse(string text){
            var result=new HashSet<int>();text=Regex.Replace(text??"",@"\s","").Replace('，',',');
            if(text=="")return result;
            foreach(string part in text.Split(',')){
                var match=Regex.Match(part,@"^(\d+)(?:-(\d+))?$");int first,last;
                if(!match.Success||!Int32.TryParse(match.Groups[1].Value,out first)||!Int32.TryParse(match.Groups[2].Success?match.Groups[2].Value:match.Groups[1].Value,out last)||first<1||last<first||last>1000)throw new InvalidOperationException("轨道编号格式无效："+part+"。示例：1-5,8，编号范围1–1000。");
                for(int i=first;i<=last;i++)result.Add(i);
            }
            return result;
        }
        internal static void Validate(string enable,string disable){
            var on=Parse(enable);var off=Parse(disable);
            if(on.Count+off.Count==0)throw new InvalidOperationException("请至少填写一组开启或关闭的轨道编号。");
            var overlap=on.Intersect(off).OrderBy(i=>i).ToArray();
            if(overlap.Length>0)throw new InvalidOperationException("轨道 "+String.Join(",",overlap.Take(8))+(overlap.Length>8?" 等"+overlap.Length+"条":"")+" 同时填写在开启和关闭范围，请移除重叠编号。");
        }
    }
}
