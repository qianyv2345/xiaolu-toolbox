from pathlib import Path
import subprocess,zipfile
root=Path(__file__).resolve().parents[1];build=root/'work/independent-build';build.mkdir(parents=True,exist_ok=True)
out=root/'outputs/小鹿的妙妙工具箱_独立EXE_v6.1.6';out.mkdir(parents=True,exist_ok=True)
assets={name:root/'src/connectors/resolve'/name for name in ['bootstrap.lua','bridge.lua','core.lua','json.lua']}
assets['BatchMediaCopy.ps1']=root/'src/connectors/resolve/BatchMediaCopy.ps1';assets['toolbox-icon.ico']=root/'assets/toolbox-icon.ico'
compiler=r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
cmd=[compiler,'/nologo','/target:winexe','/platform:x64','/optimize+','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll',f'/out:{out/"小鹿的妙妙工具箱.exe"}',f'/win32icon:{assets["toolbox-icon.ico"]}']
cmd+=[f'/resource:{path},Payload.{name}' for name,path in assets.items()]
cmd += [f'/win32manifest:{root/"src/desktop/app.manifest"}']
cmd+=[str(p) for p in sorted((root/'src/desktop').glob('*.cs'))]
subprocess.run(cmd,check=True)
(out/'使用说明.txt').write_text('''小鹿的妙妙工具箱 · 独立版 6.1.6

直接运行 小鹿的妙妙工具箱.exe，界面不依赖达芬奇窗口，可在达芬奇未启动时打开。
使用达芬奇功能时，请运行达芬奇 Studio，打开项目，并将外部脚本设为 Local / 本地。
达芬奇时间线：勾选、拖动勾选、筛选排序、改名与复制、轨道管理、渲染任务、DRT/SRT/素材导出。
文件夹同步：保持原目录层级与名称，同步新增文件；切换项目暂停，返回自动恢复。
同步只对本次运行中启动的任务自动恢复，重启工具后需重新开始；启动新旧版本前请先退出旧版，避免重复任务。
连接后台中断后，在原项目和原目标文件夹验证通过时自动恢复；手动停止不会恢复。
普通接口报错保留连接重试；后台检查超时等待为 120 秒，断开及恢复原因写入运行日志。
最小化保留在任务栏；关闭窗口后常驻右下角托盘，双击恢复，右键选择退出。
达芬奇模块包含时间线工具、文件夹同步、连接和运行库设置。
输入框、下拉框统一圆角，窗口标题栏跟随主题（受 Windows 系统支持情况影响）。
所有表格外框、表头上角及下拉框展开列表也统一圆角。
七套主题、目录记忆、配置保存、运行日志自动清理。
剪映页仅预留入口，当前尚未接入。
现有达芬奇插件保持 v5.7，不受独立版影响。

配置：文档\\小鹿的妙妙工具箱\\设置.json
运行日志：%LOCALAPPDATA%\\XiaoluToolbox\\6.0\\logs
导出报告与同步记录不自动清理。
''',encoding='utf-8-sig')
with zipfile.ZipFile(str(out)+'.zip','w',zipfile.ZIP_DEFLATED) as z:
 for p in out.iterdir():z.write(p,out.name+'/'+p.name)
print(out)
