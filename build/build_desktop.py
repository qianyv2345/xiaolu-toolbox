from pathlib import Path
import posixpath, subprocess, sys, zipfile
root=Path(__file__).resolve().parents[1]
build=root/'work/independent-build';build.mkdir(parents=True,exist_ok=True)
VERSION='6.2.1'
out=root/('outputs/小鹿的妙妙工具箱_独立EXE_v'+VERSION)
if '--out' in sys.argv:out=Path(sys.argv[sys.argv.index('--out')+1]).resolve()
out.mkdir(parents=True,exist_ok=True)

# 内置 OBS：官方便携包精简后约 58MB（去掉调试符号与浏览器源），解压约 160MB。
obs_source=root/'work/obs-payload/OBS-Studio-32.2.2-Windows-x64.zip'
obs_slim=root/'work/obs-payload/obs-payload-slim.zip'
skip_names={'libcef.dll','icudtl.dat','resources.pak','libegl.dll','libglesv2.dll','vk_swiftshader.dll','vk_swiftshader_icd.json'}
def keep(name):
    low=name.lower()
    if low.endswith('.pdb'):return False
    if 'obs-browser' in low:return False
    return posixpath.basename(low) not in skip_names
def obs_payload():
    if not obs_source.exists():
        raise SystemExit('缺少 OBS 便携包：'+str(obs_source)+'\n请下载 OBS-Studio-32.2.2-Windows-x64.zip 放到 work/obs-payload/')
    if obs_slim.exists() and obs_slim.stat().st_mtime>=obs_source.stat().st_mtime:return obs_slim
    print('正在生成精简 OBS 组件…')
    with zipfile.ZipFile(obs_source) as source, zipfile.ZipFile(obs_slim,'w',zipfile.ZIP_DEFLATED,compresslevel=6) as target:
        for item in source.infolist():
            if item.is_dir() or not keep(item.filename):continue
            target.writestr(item.filename,source.read(item.filename))
    return obs_slim

assets={name:root/'src/connectors/resolve'/name for name in ['bootstrap.lua','bridge.lua','core.lua','json.lua']}
assets['BatchMediaCopy.ps1']=root/'src/connectors/resolve/BatchMediaCopy.ps1';assets['toolbox-icon.ico']=root/'assets/toolbox-icon.ico'
compiler=r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
cmd=[compiler,'/nologo','/target:winexe','/platform:x64','/optimize+','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll',f'/out:{out/"小鹿的妙妙工具箱.exe"}',f'/win32icon:{assets["toolbox-icon.ico"]}']
cmd+=[f'/resource:{path},Payload.{name}' for name,path in assets.items()]
if '--without-obs' not in sys.argv:cmd.append(f'/resource:{obs_payload()},Payload.obs.zip')
cmd += [f'/win32manifest:{root/"src/desktop/app.manifest"}']
sources=sorted((root/'src/desktop').glob('*.cs'))+sorted((root/'src/connectors/obs').glob('*.cs'))
cmd+=[str(p) for p in sources]
subprocess.run(cmd,check=True)
(out/'使用说明.txt').write_text('''小鹿的妙妙工具箱 · 独立版 6.2.1

直接运行 小鹿的妙妙工具箱.exe，界面不依赖达芬奇窗口，可在达芬奇未启动时打开。
使用达芬奇功能时，请运行达芬奇 Studio，打开项目，并将外部脚本设为 Local / 本地。
达芬奇时间线：勾选、拖动勾选、筛选排序、改名与复制、轨道管理、渲染任务、DRT/SRT/素材导出。
文件夹同步：保持原目录层级与名称，同步新增文件；切换项目暂停，返回自动恢复。
同步只对本次运行中启动的任务自动恢复，重启工具后需重新开始；启动新旧版本前请先退出旧版，避免重复任务。
连接后台中断后，在原项目和原目标文件夹验证通过时自动恢复；手动停止不会恢复。
普通接口报错保留连接重试；后台检查超时等待为 120 秒，断开及恢复原因写入运行日志。
录屏：内置便携版 OBS，首次开始录制时解压到本机（约 160MB，只发生一次）。
采集方式支持整个显示器、指定窗口、屏幕区域（可框选），画布与输出分辨率自动跟随。
声音可分别选择系统声音与麦克风，选“不录制”即静音该路。
录制使用独立便携配置，不读取也不修改你自己安装的 OBS 设置；停止后显示文件路径。
内置 OBS 已精简浏览器源与调试符号，需要浏览器源时请使用官方完整版。
最小化保留在任务栏；关闭窗口后常驻右下角托盘，双击恢复，右键选择退出。
输入框、下拉框统一圆角，窗口标题栏跟随主题（受 Windows 系统支持情况而定）。
七套主题、目录记忆、配置保存、运行日志自动清理。
剪映页仅预留入口，当前尚未接入。
现有达芬奇插件保持 v5.7，不受独立版影响。

配置：文档\\小鹿的妙妙工具箱\\设置.json
OBS 组件：%LOCALAPPDATA%\\XiaoluToolbox\\obs\\32.2.2
运行日志：%LOCALAPPDATA%\\XiaoluToolbox\\6.0\\logs
导出报告与同步记录不自动清理。
''',encoding='utf-8-sig')
with zipfile.ZipFile(str(out)+'.zip','w',zipfile.ZIP_DEFLATED) as z:
 for p in out.iterdir():z.write(p,out.name+'/'+p.name)
print(out)
