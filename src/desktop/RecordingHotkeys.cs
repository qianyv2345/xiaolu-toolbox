#if RECORDING
using System;
using System.Drawing;
using System.Windows.Forms;
namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        bool captureEditingHotkeys;
        Keys captureStartKey=Keys.Control|Keys.Shift|Keys.F9,capturePauseKey=Keys.Control|Keys.Shift|Keys.F10;
        internal static string CaptureKeyText(Keys keys){
            if(keys==Keys.None)return "未设置";string text="";if((keys&Keys.Control)!=0)text+="Ctrl+";if((keys&Keys.Alt)!=0)text+="Alt+";if((keys&Keys.Shift)!=0)text+="Shift+";
            Keys key=keys&Keys.KeyCode;string name=key.ToString();if(key>=Keys.D0&&key<=Keys.D9)name=((int)key-(int)Keys.D0).ToString();return text+name;
        }
        internal static bool ValidCaptureKey(Keys keys){
            if(keys==Keys.None)return true;Keys key=keys&Keys.KeyCode;
            if(key==Keys.None||key==Keys.ControlKey||key==Keys.ShiftKey||key==Keys.Menu||key==Keys.LWin||key==Keys.RWin||key==Keys.Escape)return false;
            return (key>=Keys.F1&&key<=Keys.F24)||(keys&(Keys.Control|Keys.Alt))!=0;
        }
        static uint CaptureKeyModifiers(Keys keys){return 0x4000u|((keys&Keys.Control)!=0?2u:0u)|((keys&Keys.Shift)!=0?4u:0u)|((keys&Keys.Alt)!=0?1u:0u);}
        void UpdateCaptureKeyText(){captureKeys.Text=CaptureKeyText(captureStartKey)+" 开始 / 停止"+(captureStartKey!=Keys.None&&!hotkeyStart&&(!testMode||captureWorkbench)?"（占用）":"")+"　"+CaptureKeyText(capturePauseKey)+" 暂停 / 继续"+(capturePauseKey!=Keys.None&&!hotkeyPause&&(!testMode||captureWorkbench)?"（占用）":"");}
        void ConfigureCaptureKeys(){
            captureEditingHotkeys=true;UnregisterCaptureKeys();if(freezeHotkey!=null)freezeHotkey.Clear();
            try{using(var dialog=new CaptureHotkeyDialog(this,CurrentPalette,captureStartKey,capturePauseKey,TryApplyCaptureKeys))dialog.ShowDialog(this);}
            finally{captureEditingHotkeys=false;UnregisterCaptureKeys();if(!IsDisposed&&IsHandleCreated){RegisterCaptureKeys();if(freezeHotkey!=null)freezeHotkey.Set((Keys)Preferences.FreezeShortcut);}}
        }
        string TryApplyCaptureKeys(Keys start,Keys pause){
            if(!ValidCaptureKey(start)||!ValidCaptureKey(pause))return "普通按键需要搭配 Ctrl 或 Alt；也可使用功能键。";
            if(start!=Keys.None&&start==pause)return "两项功能不能使用同一个快捷键。";
            if((start!=Keys.None&&start==(Keys)Preferences.FreezeShortcut)||(pause!=Keys.None&&pause==(Keys)Preferences.FreezeShortcut))return "此快捷键已用于片尾定格，请换一个组合。";
            Keys oldStart=captureStartKey,oldPause=capturePauseKey;UnregisterCaptureKeys();captureStartKey=start;capturePauseKey=pause;RegisterCaptureKeys();
            bool real=!testMode||captureWorkbench;
            if(real&&((start!=Keys.None&&!hotkeyStart)||(pause!=Keys.None&&!hotkeyPause))){UnregisterCaptureKeys();captureStartKey=oldStart;capturePauseKey=oldPause;if(!captureEditingHotkeys)RegisterCaptureKeys();else UpdateCaptureKeyText();return "快捷键被其他程序占用或系统保留，已保留原设置，请换一个组合。";}
            try{SaveCapturePreferences();return "";}catch(Exception error){UnregisterCaptureKeys();captureStartKey=oldStart;capturePauseKey=oldPause;if(!captureEditingHotkeys)RegisterCaptureKeys();else UpdateCaptureKeyText();return "快捷键未保存，已恢复原设置："+error.Message;}
        }
    }
    internal sealed class CaptureHotkeyDialog:ThemedForm {
        Keys start,pause;readonly TextBox startBox,pauseBox;readonly Label message;
        internal CaptureHotkeyDialog(Form owner,Palette palette,Keys initialStart,Keys initialPause,Func<Keys,Keys,string> apply){
            Icon=owner.Icon;start=initialStart;pause=initialPause;Text="录屏快捷键";Font=new Font("Microsoft YaHei UI",10);Size=new Size(740,340);MinimumSize=Size;MaximumSize=Size;StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
            var layout=UI.Stack(this,46,52,52,52,0);layout.Controls.Add(UI.Label("点击输入框后按下组合键；保存后立即生效，重启后保留。",660),0,0);
            startBox=KeyBox(start,k=>start=k);pauseBox=KeyBox(pause,k=>pause=k);startBox.Name="CaptureStartKey";pauseBox.Name="CapturePauseKey";
            layout.Controls.Add(UI.Row(UI.Label("开始 / 停止",120),startBox,UI.Button("不设置",(s,e)=>{start=Keys.None;startBox.Text="未设置";},95)),0,1);
            layout.Controls.Add(UI.Row(UI.Label("暂停 / 继续",120),pauseBox,UI.Button("不设置",(s,e)=>{pause=Keys.None;pauseBox.Text="未设置";},95)),0,2);
            layout.Controls.Add(UI.Row(UI.Button("恢复默认",(s,e)=>{start=Keys.Control|Keys.Shift|Keys.F9;pause=Keys.Control|Keys.Shift|Keys.F10;startBox.Text=MainForm.CaptureKeyText(start);pauseBox.Text=MainForm.CaptureKeyText(pause);},130),UI.Button("保存",(s,e)=>{string error=apply(start,pause);if(error!=""){message.Text=error;return;}DialogResult=DialogResult.OK;Close();},110,true),UI.Button("取消",(s,e)=>{DialogResult=DialogResult.Cancel;Close();},110)),0,3);
            message=new Label{Dock=DockStyle.Fill,AutoEllipsis=true};layout.Controls.Add(message,0,4);palette.Apply(this);ApplyWindowTheme(palette);
        }
        TextBox KeyBox(Keys current,Action<Keys> changed){
            var box=new CaptureKeyBox{Width=300,Margin=new Padding(0,5,8,0),Text=MainForm.CaptureKeyText(current)};
            box.Captured=keys=>{changed(keys);box.Text=MainForm.CaptureKeyText(keys);};box.Cancel=()=>{DialogResult=DialogResult.Cancel;Close();};return box;
        }
    }
    internal sealed class CaptureKeyBox:TextBox {
        internal Action<Keys> Captured;internal Action Cancel;
        internal CaptureKeyBox(){ReadOnly=true;ShortcutsEnabled=false;}
        void CaptureCombination(Keys keys){
            Keys key=keys&Keys.KeyCode;if(key==Keys.Escape){if(Cancel!=null)Cancel();return;}
            if(key==Keys.ControlKey||key==Keys.ShiftKey||key==Keys.Menu||key==Keys.LWin||key==Keys.RWin)return;
            if(Captured!=null)Captured(keys);
        }
        protected override bool ProcessCmdKey(ref Message message,Keys keys){if(keys==Keys.Tab||keys==(Keys.Shift|Keys.Tab))return base.ProcessCmdKey(ref message,keys);CaptureCombination(keys);return true;}
        protected override void OnKeyDown(KeyEventArgs e){CaptureCombination(e.KeyData);e.Handled=true;e.SuppressKeyPress=true;}
    }
}
#endif
