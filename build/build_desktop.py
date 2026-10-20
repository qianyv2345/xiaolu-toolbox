from pathlib import Path
import argparse,shutil,subprocess,zipfile
parser=argparse.ArgumentParser()
parser.add_argument('--recording',action='store_true',help='Build a separate screen recording trial with ScreenRecorderLib')
parser.add_argument('--no-zip',action='store_true',help='Skip ZIP creation during local iteration')
parser.add_argument('--output',type=Path,help='Build into a separate directory without replacing a running EXE')
parser.add_argument('--without-recording',dest='recording',action='store_false',help='Build without recording for regression checks')
parser.set_defaults(recording=True)
options=parser.parse_args()
root=Path(__file__).resolve().parents[1];build=root/'work/independent-build';build.mkdir(parents=True,exist_ok=True)
out=options.output or root/'outputs/小鹿的妙妙工具箱_独立EXE_v6.1.6';out=out.resolve();out.mkdir(parents=True,exist_ok=True)
if options.recording:
 if not options.output:out=root/'outputs/小鹿工具箱_v6.2.16_本地更新版';out.mkdir(parents=True,exist_ok=True)
 from prepare_recording_runtime import prepare
 recording_runtime=prepare()
 for name in ['ScreenRecorderLib.dll','ScreenRecorderLib-LICENSE.txt','recording-runtime.json']:shutil.copy2(recording_runtime/name,out/name)
assets={name:root/'src/connectors/resolve'/name for name in ['bootstrap.lua','bridge.lua','core.lua','json.lua']}
assets['toolbox-logo.png']=root/'assets/toolbox-logo.png'
assets['BatchMediaCopy.ps1']=root/'src/connectors/resolve/BatchMediaCopy.ps1';assets['toolbox-icon.ico']=root/'assets/toolbox-icon.ico'
compiler=r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
cmd=[compiler,'/nologo','/target:winexe','/platform:x64','/optimize+','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll',f'/out:{out/"小鹿的妙妙工具箱.exe"}',f'/win32icon:{assets["toolbox-icon.ico"]}']
cmd+=[f'/resource:{path},Payload.{name}' for name,path in assets.items()]
cmd += [f'/win32manifest:{root/"src/desktop/app.manifest"}']
if options.recording:
 worker_cmd=[compiler,'/nologo','/target:exe','/platform:x64','/optimize+','/define:RECORDING_WORKER','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll',f'/reference:{out/"ScreenRecorderLib.dll"}',f'/out:{out/"小鹿录屏后台.exe"}']
 worker_cmd+=[str(root/'src/connectors/recording'/name) for name in ['RecordingModels.cs','RecordingOptions.cs','RecordingWorker.cs']]
 worker_cmd += [f'/win32manifest:{root/"src/desktop/app.manifest"}']
 subprocess.run(worker_cmd,check=True)
 cmd+=['/define:RECORDING']
cmd+=[str(p) for p in sorted((root/'src/desktop').glob('*.cs'))]

if options.recording:cmd+=[str(p) for p in sorted((root/'src/connectors/recording').glob('*.cs'))]
subprocess.run(cmd,check=True)
(out/'使用说明.txt').write_text('''小鹿的妙妙工具箱 · 独立版 6.2.16 本地更新版

直接运行 小鹿的妙妙工具箱.exe，界面不依赖达芬奇窗口，可在达芬奇未启动时打开。
使用达芬奇功能时，请运行达芬奇 Studio，打开项目，并将外部脚本设为 Local / 本地。
达芬奇时间线：勾选、拖动勾选、筛选排序、改名与复制、轨道管理、渲染任务、DRT/SRT/素材导出。
文件夹同步：可多选源目录，保持各自层级与名称，同步新增文件；切换项目暂停，返回自动恢复。
同步检查按耗时分批，检查中每 0.25 秒继续，监控等待时每秒查询；表格追加刷新，日志记录检查耗时和批次数。
同步只对本次运行中启动的任务自动恢复，重启工具后需重新开始；启动新旧版本前请先退出旧版，避免重复任务。
连接后台中断后，在原项目和原目标文件夹验证通过时自动恢复；手动停止不会恢复。
普通接口报错保留连接重试；后台检查超时等待为 120 秒，断开及恢复原因写入运行日志。
最小化保留在任务栏；关闭窗口后常驻右下角托盘，双击恢复，右键选择退出。
达芬奇模块包含时间线工具、文件夹同步、连接和运行库设置。
输入框、下拉框统一圆角，窗口标题栏跟随主题（受 Windows 系统支持情况影响）。
所有表格外框、表头上角及下拉框展开列表也统一圆角。
七套主题、目录记忆、配置保存、运行日志自动清理。
剪映为占位入口；本试验包不包含剪映开发改动。
自动化运行前请选择与剪映一致的快捷键方案，关闭遮挡弹窗。运行时占用鼠标键盘，Esc 或“停止”中止。
字幕功能由剪映执行，可能需要登录及相应权益；工具箱界面 OCR 离线运行，不使用 GPT。
现有达芬奇插件保持 v5.7，不受独立版影响。

配置：文档\\小鹿的妙妙工具箱\\设置.json
运行日志：%LOCALAPPDATA%\\XiaoluToolbox\\6.0\\logs
详细日志包含程序版本、请求编号和参数、导入路径、媒体池变化及文件等待原因。
媒体池“观察到变化”与“本软件发起导入”分别记录，可在设置中打开日志目录。
导出报告与同步记录不自动清理。
''',encoding='utf-8-sig')
if options.recording:
 with (out/'使用说明.txt').open('a',encoding='utf-8') as f:f.write("""
轻量录屏 v6.2.16：整个显示器、指定窗口、屏幕区域（独立框选或全屏预览拖选）。
输出分辨率：原始、720p、1080p、1440p、2160p，按短边保持比例，最长边不超过 4096。
视频目标码率：4、8、12、20、30 Mbps；30 / 60 FPS；使用软件 H.264 编码。
系统声音和麦克风各有下拉：不录制、默认设备、具体设备。麦克风默认关闭。
录制中预览来自录屏后台；待机预览是当前桌面，窗口待机预览显示桌面上的对应区域。
默认 Ctrl+Shift+F9 开始/停止，Ctrl+Shift+F10 暂停/继续；可在“快捷键设置”中修改、关闭或恢复默认。冲突时保留原设置。
关闭窗口继续录制；从托盘退出时先停止并完成 MP4 保存。
保留同目录的小鹿录屏后台.exe、ScreenRecorderLib.dll、第三方许可证和运行库清单。
需要 Windows 10/11、.NET Framework 4.8、x64 VC++ 运行库和 Windows Media Foundation。
本试验包不需要启动 OBS。真实麦克风录入、长录制与所有机器的 60 帧稳定性尚未确认。
显示预览可在录制中关闭/开启，关闭不影响录制。
录屏悬浮球：点中心圆形工具箱 Logo 开始并动画展开计时胶囊，点胶囊内方形按钮结束保存收回球。
点球外圈、胶囊外圈或时间展开完整悬浮面板，不改变录制状态；按住即可拖动，移动超过约 4 像素即跟随，无需等待。
右键可切换完整面板、暂停/继续、结束保存、调整 75%/100%/125%/150% 大小、隐藏、查看日志或退出。
大小和球/面板偏好重启保留；隐藏主窗或悬浮控件后继续录制。
默认录制时自动显示，结束并保存后自动隐藏；关闭自动模式时，手动显示的悬浮控件保持开启。
“开始录制时隐藏主窗口”默认关闭；开启后开始录制前隐藏工具箱，结束后恢复，设置重启保留。
手动隐藏后本次录制不反复弹出；悬浮球不显示鼠标悬停提示条。
录像保存后通知已开启且源目录匹配的自动同步任务尽快重查，未保存的录像继续等待；不会替你开启同步。
录像名：2026-10-19 14-30.mp4；窗口录制加窗口名前缀，重名追加 (2)、(3)，不覆盖。
""")
if not options.no_zip:
 with zipfile.ZipFile(str(out)+'.zip','w',zipfile.ZIP_DEFLATED) as z:
  for p in out.rglob('*'):
   if p.is_file():z.write(p,out.name+'/'+p.relative_to(out).as_posix())
print(out)
