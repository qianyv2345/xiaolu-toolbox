using System;
using System.Drawing;
namespace Xiaolu.Recording {
    internal enum CaptureState { Idle, Starting, Recording, Paused, Stopping, Failed }
    internal sealed class CaptureTarget {
        internal string Title="", Display=""; internal IntPtr Window;internal uint ProcessId; internal Rectangle Crop;
        public override string ToString(){return Title;}
    }
    internal sealed class CaptureRequest {
        internal CaptureTarget Target; internal string Folder=""; internal int Fps=30;
        internal int Resolution,Bitrate=8000000;internal bool Preview=true;internal string OutputDevice="",InputDevice="";
        internal bool SystemAudio, Microphone, Cursor=true;
    }
    internal static class CaptureGeometry {
        internal static Size OutputSize(int width,int height,int preset){
            if(width<16||height<16)throw new InvalidOperationException("画面尺寸至少为 16×16 像素。");
            int[] edges={0,720,1080,1440,2160};int edge=edges[Math.Max(0,Math.Min(4,preset))];
            double scale=edge==0?1.0:(double)edge/Math.Min(width,height);scale=Math.Min(scale,4096.0/Math.Max(width,height));
            return new Size(Math.Max(16,((int)Math.Round(width*scale))&~1),Math.Max(16,((int)Math.Round(height*scale))&~1));
        }
    }
}
