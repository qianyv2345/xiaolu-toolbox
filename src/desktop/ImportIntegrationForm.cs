using System;
using System.Drawing;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        ImportHotkey importHotkey;Label importKeyLabel;bool editingImportKey;
        void InitializeImportHotkey(){
            if(!ImportHotkey.Valid((Keys)Preferences.ImportShortcut))Preferences.ImportShortcut=(int)(Keys.Control|Keys.Alt|Keys.D);
            if(!testMode){importHotkey=new ImportHotkey(ImportSelectedFile);importHotkey.Set((Keys)Preferences.ImportShortcut);}
            UpdateImportKeyLabel();FormClosed+=(s,e)=>{if(importHotkey!=null)importHotkey.Dispose();};
        }
        void UpdateImportKeyLabel(){if(importKeyLabel!=null)importKeyLabel.Text=ImportHotkey.Describe((Keys)Preferences.ImportShortcut)+(importHotkey!=null&&Preferences.ImportShortcut!=0&&!importHotkey.Registered?"（占用，未启用）":"");}
        void ImportSelectedFile(){
            if(editingImportKey||exiting)return;
            try{string path=ImportHotkey.Selection();QueueImport(path);SetStatus("已接收素材："+Path.GetFileName(path));}
            catch(Exception error){SetStatus(error.Message);Notify("添加到达芬奇",error.Message);}
        }
        internal string ApplyImportShortcut(Keys keys){
            if(!ImportHotkey.Valid(keys))return "普通按键需要搭配 Ctrl 或 Alt；也可使用功能键。";
            if(keys!=Keys.None&&keys==(Keys)Preferences.FreezeShortcut)return "此快捷键已用于片尾定格，请换一个组合。";
#if RECORDING
            if(keys!=Keys.None&&(keys==captureStartKey||keys==capturePauseKey))return "此快捷键已用于录屏，请换一个组合。";
#endif
            int previous=Preferences.ImportShortcut;
            if(importHotkey!=null&&!importHotkey.Set(keys)){importHotkey.Set((Keys)previous);UpdateImportKeyLabel();return "快捷键被占用或系统保留，已保留原设置。";}
            Preferences.ImportShortcut=(int)keys;
            try{Preferences.Save();UpdateImportKeyLabel();return "";}
            catch(Exception error){Preferences.ImportShortcut=previous;if(importHotkey!=null)importHotkey.Set((Keys)previous);UpdateImportKeyLabel();return "保存失败，已恢复原设置："+error.Message;}
        }
        void ConfigureImportShortcut(){
            editingImportKey=true;if(importHotkey!=null)importHotkey.Clear();if(freezeHotkey!=null)freezeHotkey.Clear();
#if RECORDING
            captureEditingHotkeys=true;UnregisterCaptureKeys();
#endif
            try{using(var dialog=new ImportShortcutDialog(this,CurrentPalette,(Keys)Preferences.ImportShortcut,ApplyImportShortcut))dialog.ShowDialog(this);}
            finally{editingImportKey=false;if(importHotkey!=null)importHotkey.Set((Keys)Preferences.ImportShortcut);if(freezeHotkey!=null)freezeHotkey.Set((Keys)Preferences.FreezeShortcut);UpdateImportKeyLabel();
#if RECORDING
                captureEditingHotkeys=false;RegisterCaptureKeys();
#endif
            }
        }
        bool changingExplorerMenu;
        async Task ChangeModernExplorerMenu(bool enable){
            if(changingExplorerMenu)return;changingExplorerMenu=true;
            try{
                SetStatus(enable?"正在启用第一层右键菜单；首次启用请确认 Windows 管理员提示…":"正在移除右键菜单…");
                string script=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"shell-extension","Install-ExplorerMenu.ps1");
                if(!File.Exists(script))throw new IOException("缺少随包 shell-extension 组件。");
                var start=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),@"WindowsPowerShell\v1.0\powershell.exe"),"-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \""+script+"\" "+(enable?"-Install":"-Remove")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
                using(var process=Process.Start(start)){
                    Task<string> output=process.StandardOutput.ReadToEndAsync(),error=process.StandardError.ReadToEndAsync();await Task.Run(()=>process.WaitForExit());string text=await output,errors=await error;
                    if(process.ExitCode!=0)throw new InvalidOperationException(String.IsNullOrWhiteSpace(errors)?text:errors);
                    ExplorerImport.Unregister();
                    SetStatus(enable?"已启用第一层“添加到达芬奇”；请关闭旧菜单后重新右键。若未刷新，请注销后重登。":"已移除“添加到达芬奇”右键菜单。");
                }
            }catch(Exception error){SetStatus("右键菜单设置失败："+error.Message);MessageBox.Show(this,error.Message,"右键菜单",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
            finally{changingExplorerMenu=false;}
        }
    }
    internal sealed class ImportShortcutDialog:ThemedForm {
        internal ImportShortcutDialog(Form owner,Palette palette,Keys key,Func<Keys,string> apply){
            Icon=owner.Icon;Text="添加到达芬奇 · 快捷键";Font=owner.Font;Size=new Size(700,310);MinimumSize=Size;MaximumSize=Size;StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
            var layout=UI.Stack(this,48,58,55,0);layout.Controls.Add(UI.Label("选中资源管理器里的一个素材后按快捷键，直接添加到素材库。",630),0,0);
            var box=new ImportKeyBox{Width=340,Text=ImportHotkey.Describe(key),Margin=new Padding(0,6,8,0)};box.Captured=value=>{key=value;box.Text=ImportHotkey.Describe(key);};
            layout.Controls.Add(UI.Row(UI.Label("导入素材",100),box,UI.Button("不设置",(s,e)=>{key=Keys.None;box.Text="未设置";},100)),0,1);
            var message=new Label{Dock=DockStyle.Fill,AutoEllipsis=true};
            layout.Controls.Add(UI.Row(UI.Button("恢复默认",(s,e)=>{key=Keys.Control|Keys.Alt|Keys.D;box.Text=ImportHotkey.Describe(key);},130),UI.Button("保存",(s,e)=>{string error=apply(key);if(error!=""){message.Text=error;return;}DialogResult=DialogResult.OK;Close();},100,true),UI.Button("取消",(s,e)=>Close(),100)),0,2);layout.Controls.Add(message,0,3);palette.Apply(this);ApplyWindowTheme(palette);
        }
    }
}
