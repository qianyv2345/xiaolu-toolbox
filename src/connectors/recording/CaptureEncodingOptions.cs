using System;
using System.Collections.Generic;
using Xiaolu.Desktop;
namespace Xiaolu.Recording {
    internal sealed class CaptureEncodingOptions {
        internal string Encoder="auto",RateControl="CBR",Preset="balanced",Codec="h264";
        internal int Quality=23,Keyframe=2;
        internal CaptureEncodingOptions Copy(){return (CaptureEncodingOptions)MemberwiseClone();}
        internal static CaptureEncodingOptions Load(object data){
            var result=new CaptureEncodingOptions();string value=Data.Text(data,"encoder");if(value=="cpu"||value=="gpu")result.Encoder=value;
            if(Data.Text(data,"rateControl")=="QUALITY")result.RateControl="QUALITY";
            if(Data.Text(data,"codec")=="hevc"&&result.Encoder!="cpu")result.Codec="hevc";
            value=Data.Text(data,"encoderPreset");if(value=="speed"||value=="quality")result.Preset=value;
            result.Quality=Math.Max(0,Math.Min(51,Data.Number(data,"quality",23)));result.Keyframe=Math.Max(0,Math.Min(10,Data.Number(data,"keyframe",2)));return result;
        }
        internal void Save(Dictionary<string,object> data){data["encoder"]=Encoder;data["rateControl"]=RateControl;data["encoderPreset"]=Preset;data["quality"]=Quality;data["keyframe"]=Keyframe;data["codec"]=Codec;}
    }
}
