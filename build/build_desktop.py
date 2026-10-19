from pathlib import Path
import argparse,shutil,subprocess,zipfile
parser=argparse.ArgumentParser()
parser.add_argument('--jianying',action='store_true',help='Build a separate trial with bundled offline OCR runtime')
parser.add_argument('--no-zip',action='store_true',help='Skip ZIP creation during local iteration')
parser.add_argument('--output',type=Path,help='Build into a separate directory without replacing a running EXE')
options=parser.parse_args()
root=Path(__file__).resolve().parents[1];build=root/'work/independent-build';build.mkdir(parents=True,exist_ok=True)
out=options.output or root/('outputs/小鹿的妙妙工具箱_剪映自动化试验版' if options.jianying else 'outputs/小鹿的妙妙工具箱_独立EXE_v6.1.6');out=out.resolve();out.mkdir(parents=True,exist_ok=True)
if options.jianying:
 runtime=root/'outputs/jianying-runtime'
 if not (runtime/'runtime-ready.json').exists():raise SystemExit('先运行 build/prepare_jianying_runtime.py 准备本地 OCR 运行库')
 shutil.copy2(root/'src/connectors/jianying/ocr_worker.py',runtime/'ocr_worker.py')
 shutil.copytree(runtime,out/'jianying-runtime',dirs_exist_ok=True)
assets={name:root/'src/connectors/resolve'/name for name in ['bootstrap.lua','bridge.lua','core.lua','json.lua']}
assets['BatchMediaCopy.ps1']=root/'src/connectors/resolve/BatchMediaCopy.ps1';assets['toolbox-icon.ico']=root/'assets/toolbox-icon.ico'
compiler=r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
cmd=[compiler,'/nologo','/target:winexe','/platform:x64','/optimize+','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll',f'/out:{out/"小鹿的妙妙工具箱.exe"}',f'/win32icon:{assets["toolbox-icon.ico"]}']
cmd+=[f'/resource:{path},Payload.{name}' for name,path in assets.items()]
cmd += [f'/win32manifest:{root/"src/desktop/app.manifest"}']
cmd+=[str(p) for p in sorted((root/'src/desktop').glob('*.cs'))]
cmd+=[str(p) for p in sorted((root/'src/connectors/jianying').glob('*.cs'))]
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
剪映试验分支提供素材/文稿配对；包含 jianying-runtime 的试验包支持本地 OCR 自动化。
自动化运行前请选择与剪映一致的快捷键方案，关闭遮挡弹窗。运行时占用鼠标键盘，Esc 或“停止”中止。
字幕功能由剪映执行，可能需要登录及相应权益；工具箱界面 OCR 离线运行，不使用 GPT。
现有达芬奇插件保持 v5.7，不受独立版影响。

配置：文档\\小鹿的妙妙工具箱\\设置.json
运行日志：%LOCALAPPDATA%\\XiaoluToolbox\\6.0\\logs
导出报告与同步记录不自动清理。
''',encoding='utf-8-sig')
if not options.no_zip:
 with zipfile.ZipFile(str(out)+'.zip','w',zipfile.ZIP_DEFLATED) as z:
  for p in out.rglob('*'):
   if p.is_file():z.write(p,out.name+'/'+p.relative_to(out).as_posix())
print(out)
