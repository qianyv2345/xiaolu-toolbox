from pathlib import Path
import argparse,filecmp,hashlib,json,shutil,subprocess,zipfile
parser=argparse.ArgumentParser()
parser.add_argument('--recording',action='store_true',help='Build with the private portable OBS recording backend')
parser.add_argument('--no-zip',action='store_true',help='Skip ZIP creation during local iteration')
parser.add_argument('--output',type=Path,help='Build into a separate directory without replacing a running EXE')
parser.add_argument('--without-recording',dest='recording',action='store_false',help='Build without recording for regression checks')
parser.add_argument('--jianying',action='store_true',help='Include the offline OCR runtime (default)')
parser.add_argument('--without-jianying',dest='jianying',action='store_false',help='Keep Jianying scan preview but omit its OCR runtime')
parser.add_argument('--jianying-runtime',type=Path,help='Use an existing prepared OCR runtime directory')
parser.set_defaults(recording=True,jianying=True)
options=parser.parse_args()
root=Path(__file__).resolve().parents[1];build=root/'work/independent-build';build.mkdir(parents=True,exist_ok=True)
name='小鹿的妙妙工具箱_独立EXE_v6.4.20_整合版' if options.jianying else '小鹿的妙妙工具箱_独立EXE_v6.4.20_OBS试用版'
if not options.recording:name='小鹿的妙妙工具箱_独立EXE_v6.4.20_剪映版' if options.jianying else '小鹿的妙妙工具箱_独立EXE_v6.4.20_精简检查版'
out=(options.output or root/'outputs/current'/name).resolve()
runtime=(options.jianying_runtime or root/'outputs/jianying-runtime').resolve()
if options.jianying:
 required=['python/python.exe','python/python312.dll','ocr_worker.py','runtime-ready.json','models/manifest.json','models/LICENSE-PaddleOCR.txt','models/LICENSE-RapidOCR.txt']
 missing=[name for name in required if not (runtime/name).is_file()]
 if missing:raise SystemExit('剪映 OCR 运行库不完整：'+str(runtime)+'\n缺少：'+', '.join(missing)+'\n请先运行 build/prepare_jianying_runtime.py，或用 --jianying-runtime 指定完整运行库；无 OCR 回归构建可加 --without-jianying。')
 try:
  readiness=json.loads((runtime/'runtime-ready.json').read_text(encoding='utf-8'))
  if readiness.get('ok') is not True:raise ValueError('运行库未通过准备检查')
  manifest=json.loads((runtime/'models/manifest.json').read_text(encoding='utf-8'))
  for entry in manifest['models']+[manifest['dictionary']]:
   path=(runtime/'models'/entry['file']).resolve()
   if not path.is_relative_to((runtime/'models').resolve()):raise ValueError('模型路径超出运行库目录')
   if hashlib.sha256(path.read_bytes()).hexdigest()!=entry['sha256']:raise ValueError('模型或字典校验失败：'+entry['file'])
 except (OSError,ValueError,KeyError,TypeError) as error:raise SystemExit('剪映 OCR 运行库校验失败：'+str(error)) from error
 if out==runtime or out.is_relative_to(runtime):raise SystemExit('输出目录不能位于 OCR 运行库内部，请用 --output 选择独立目录。')
elif (out/'jianying-runtime').exists():raise SystemExit('输出目录保留了旧剪映运行库，请用 --output 选择新目录以构建无 OCR 版本。')
out.mkdir(parents=True,exist_ok=True)
from prepare_explorer_runtime import prepare as prepare_explorer
prepare_explorer(root,out)
if options.jianying:
 bundled_runtime=out/'jianying-runtime'
 def copy_runtime_file(source,destination):
  # Local iterations keep the identical, large runtime untouched.
  if not Path(destination).is_file() or not filecmp.cmp(source,destination,shallow=False):shutil.copy2(source,destination)
  return str(destination)
 if runtime!=bundled_runtime:shutil.copytree(runtime,bundled_runtime,dirs_exist_ok=True,copy_function=copy_runtime_file,ignore=shutil.ignore_patterns('__pycache__','*.pyc','*.pyo','*.baiduyun.uploading.cfg'))
 shutil.copy2(root/'src/connectors/jianying/ocr_worker.py',bundled_runtime/'ocr_worker.py')
if options.recording:
 from prepare_obs_runtime import prepare
 obs_payload=prepare(root)
assets={name:root/'src/connectors/resolve'/name for name in ['bootstrap.lua','bridge.lua','core.lua','json.lua','video_overlay.lua']}
assets['toolbox-logo.png']=root/'assets/toolbox-logo.png'
assets['BatchMediaCopy.ps1']=root/'src/connectors/resolve/BatchMediaCopy.ps1';assets['toolbox-icon.ico']=root/'assets/toolbox-desktop.ico'
compiler=r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
cmd=[compiler,'/nologo','/target:winexe','/platform:x64','/optimize+','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll','/reference:System.Management.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll',f'/out:{out/"小鹿的妙妙工具箱.exe"}',f'/win32icon:{assets["toolbox-icon.ico"]}']
cmd+=[f'/resource:{path},Payload.{name}' for name,path in assets.items()]
cmd += [f'/win32manifest:{root/"src/desktop/app.manifest"}']
if options.recording:
 cmd.append(f'/resource:{obs_payload},Payload.obs.zip')
 cmd+=['/define:RECORDING']
cmd+=[str(p) for p in sorted((root/'src/desktop').glob('*.cs'))]
cmd+=[str(p) for p in sorted((root/'src/connectors/jianying').glob('*.cs'))]

if options.recording:
 cmd+=[str(p) for p in sorted((root/'src/connectors/recording').glob('*.cs'))]
 cmd+=[str(p) for p in sorted((root/'src/connectors/obs').glob('*.cs'))]
subprocess.run(cmd,check=True)
import runpy
runpy.run_path(str(root/'build/build_helios_extension.py'))
shutil.copytree(root/'outputs/current'/('helios-extension-'+json.loads((root/'plugins/helios-extension/manifest.json').read_text(encoding='utf-8'))['version']),out/'Helios功能扩展',dirs_exist_ok=True)
(out/'提示词编号示例.txt').write_text('提示词编号：61-01\n整段视频默认无文字无字幕；剧本明确要求的剧情内文字除外。\n\n【场景】\n在这里继续写原有提示词正文。\n\n说明：编号单独放第一行；独立补镜可用61-01A、61-01B。\n正文里的时间轴镜头编号不参与文件命名。\n',encoding='utf-8-sig')
(out/'使用说明.txt').write_text('''小鹿的妙妙工具箱 · 独立版 6.4.20

界面统一：按钮、首页卡片和复选框的键盘焦点使用主题色圆角线，保留 Tab、回车和空格操作。文件工具多行输入、渲染确认时间线列表和导出结果详情共用无箭头细圆角滚动条；短内容自动隐藏，支持滚轮和拖动。修正文件工具输入框下沿裁切和最小窗口预览区过矮。

帧率确认与执行提速：源视频和时间线帧率不同，工具箱先显示源／目标帧率并询问。确认后本批次剩余不同帧率视频按正常播放时长换算上轨，不变速、不改源文件或时间线帧率；取消则停止剩余处理，已完成条目保留。预览仍不导入；执行复用预览的目标和映射，不再完整扫描一遍批次、所有轨道或媒体目录。仅对当前目标做空轨、锁定／启用、起止帧等快速防冲突检查，并核对实际放入结果。确认后从待处理条目继续，不重复已完成的条目。

素材上轨：视频和图片可同时勾选，分别匹配和选择轨道；图片默认放在视频上方并铺满。执行时在素材库主目录下新建“所选目录名_8位随机码”，两类素材共用，确认暂停后继续沿用该目录。原磁盘文件不移动。
底部进度区保留三行并支持悬停看全文；导出完成窗口提供完整／未完整数量，以及打开报告、打开文件夹和复制报告路径。

素材上轨／轨道管理修正：轨道状态需在对应时间线激活后读取，避免未激活时间线被误报关闭／禁用。批次中依次切换读取或处理，整批完成／中止后只恢复一次原时间线，不逐条往返。状态检查不自动启用或解锁轨道，真实禁用／锁定会显示具体时间线及轨道。入口统一为“素材上轨”。

图片铺满：达芬奇 → 时间线工具 → 素材上轨，勾选“图片（铺满）”，也可同时勾选视频。支持 PNG、JPG、JPEG、BMP、TIF、TIFF、EXR；可同名／顺序／手动匹配，也可点“同一张图用于全部”。每张从对应时间线起点自动铺到原结尾，保留原音轨和已有剪辑。预览后再执行，完成时核对实际起止帧并恢复图片素材原入出点标记。不支持把图片序列当作单张图片铺满。

通知改用工具箱圆角通知窗，直接显示原始 PNG 头像，跟随七套主题，自动消失，不抢焦点。

音乐／音效：达芬奇 → 音乐／音效目录，选择当前项目素材库目录或自动判断。设置 → 重新启用第一层右键菜单后，右键单个文件可选“添加到达芬奇音乐”或“添加到达芬奇音效”。自动判断仅接受唯一名称匹配的目录，多个候选时需要手动选择。普通“添加到达芬奇”和快捷键仍导入当前目录；三个右键入口都只导入素材库。

超清视频：在时间线列表勾选时间线 → 素材上轨 → 选择目录。同名／集数匹配、按数字顺序匹配或逐行手动指定均可；顺序匹配要求数量一致，时间线名称和文件名分别按数字升序排列。检查并预览后核对对应关系、位置和轨道，再点击“执行素材上轨”。默认使用最上方空视频轨，否则新建；可始终新建或指定轨道，例如 V5。每条从时间线起点放入一个视频，只取视频、不带入源音频，原剪辑和原音轨保留。长于时间线则截至原结尾；视频实际时长不足或目标轨道被占用／锁定／禁用时停止；帧率不同会先询问，确认后按正常播放时长上轨。失败可能已导入素材或创建轨道，请查看结果后重新预览，勿直接重复操作。处理期间不要切换项目或编辑时间线。

顺场表：Helios → 顺场表管理，按项目 ID 导入 XLSX/CSV/TSV。插件素材引用页连接工具箱后点击同步，已有表格、列对应和场次/分镜选择独立备份。首次覆盖原扩展目录更新，确认备份成功后再换目录；不要先卸载旧扩展。更新插件固定目录后，在浏览器重新加载并刷新网页。

Helios 命名：提示词第一行写 提示词编号：59-03，补镜写 提示词编号：59-03A。按该编号保存为 59/59-03-01-随机码.mp4，同编号版本递增；无编号、格式错误或集数不符时跳过并显示原因。配套安装“Helios功能扩展”，停用旧复制/下载扩展并刷新网页。首次扫描只建基线，旧视频需点击补下载。已有文件不改名。

新增：设置 → 素材右键菜单 → 启用添加到达芬奇。Windows 11 右键音频、视频或图片 → 添加到达芬奇（第一层菜单）。设置中可自定义素材导入快捷键，默认 Ctrl+Alt+D；仅从前台资源管理器当前标签页读取单个选中文件，不改动剪贴板。保留 shell-extension 文件夹。第一层菜单使用本地签名组件，启用时为当前用户注册菜单，首次需要管理员确认，将随包公开证书加入本机受信任人员，移除时撤销本工具新增的信任。导入当前项目素材库当前文件夹，同路径已存在则跳过，不上时间线。保留工具箱安装目录，移动后重新启用；设置中可移除。升级前先从托盘退出旧版。

剪映素材库更新：局部放大识别当前素材的文件名，修复第三张卡片漏识别；悬停后再次核对文件名和加号再上轨，不按固定卡片位置猜测。已有字幕继续跳过。

剪映清理更新：删除仅执行一次，持续等待界面刷新并连续两次确认空时间线后处理下一条；最多等待15秒，取消或草稿切换立即暂停。已导出字幕保留。

剪映导出更新：修复勾选图标被OCR合并进标签时的定位；导出标题直接用素材名，例如53，字幕保存为53.srt。随机码用于临时目录，校验成功后移动并清理，失败保留临时结果，不覆盖已有字幕。

剪映时间线校验修复：整窗未读到小字号素材名时，放大时间线局部重新核对，修复字幕生成后误报素材不一致；仍保留当前素材和专用草稿校验。

剪映更新：文稿整段粘贴后复制回读，核对完整内容；减少重复 OCR 与部分固定等待。底部显示当前文件、步骤、已完成数量和耗时，进度条按实际完成文件数计算。剪映匹配本身仍需等待；运行时请勿操作鼠标键盘或剪贴板。

Helios：扩展文件在“Helios功能扩展”文件夹，包含表格引用、分镜复制和视频下载。工具箱 Helios 页面选目录；浏览器加载扩展，点击“连接工具箱”，在工具箱弹窗点“允许连接”即可自动启用接收，无需复制配对码。
视频自动保存到目录下的数字集数文件夹，例如 59 / 59-03-01-随机码.mp4。首次连接不自动补旧视频，可在扩展点“补下载本集已有视频”。
“设置达芬奇同步”添加下载目录；选择媒体池父文件夹并开始自动同步后，完整视频自动导入媒体池，不自动上时间线。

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
剪映提供素材/文稿配对；保留 jianying-runtime 完整目录即可使用本地 OCR 批量字幕自动化。
运行前请选择与剪映一致的快捷键方案。运行时占用前台鼠标键盘，Esc 或“停止”中止。
字幕识别/文稿匹配由剪映执行；工具箱界面 OCR 离线运行，不使用 GPT。
现有达芬奇插件保持 v5.7，不受独立版影响。

文件工具：批量新建电脑文件夹；编号支持 1-3,6-8 或 1.2.3.6.7.8，可设前后缀和补零，也可每行输入一个自定义名称。修改后自动预览，勾选后创建，已有同名目录或文件跳过。

窗口置顶：点击标题栏最小化按钮左侧的图钉，点亮后保持在普通窗口上方，再次点击取消；重启后记住选择。设置保存使用同目录原子替换并重试短暂占用。达芬奇脚本连接对象失效时自动重新获取，不重复执行修改操作。

配置：文档\\小鹿的妙妙工具箱\\设置.json
运行日志：%LOCALAPPDATA%\\XiaoluToolbox\\6.0\\logs
详细日志包含程序版本、请求编号和参数、导入路径、媒体池变化及文件等待原因。
媒体池“观察到变化”与“本软件发起导入”分别记录，可在设置中打开日志目录。
导出报告与同步记录不自动清理。
''',encoding='utf-8-sig')
if options.recording:
 shutil.copy2(root/'build/configure_recording_firewall.ps1',out/'configure_recording_firewall.ps1')
 (out/'关闭录屏防火墙提示.cmd').write_text('@echo off\r\npowershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0configure_recording_firewall.ps1"\r\nif errorlevel 1 (echo Firewall setup failed or was cancelled. & pause & exit /b 1)\r\necho Done. External inbound access is blocked; local recording still works.\r\npause\r\n',encoding='ascii')
 with (out/'使用说明.txt').open('a',encoding='utf-8') as f:f.write("""
v6.2.25：确认窗口支持双击渲染目录重新选择并同步保存；任务进度条改为七主题圆角细条与百分比，移除系统绿色样式。更新导航图标和首页模块卡片，精简首页说明并统一项目状态卡底色。

v6.2.24：添加渲染任务前再次确认时间线、预设和输出目录；支持勾选“添加完成后自动开始渲染”，只启动本批确认成功的新增任务。

v6.2.23：修复录屏页定时刷新时反复启用/禁用下拉框引起的闪动；控件仅在最终状态改变时更新。

v6.2.22：新增指定应用声音，可独立选择 QQ 音乐等应用；与系统声音互斥，麦克风可独立开关。应用需先打开窗口，列表可通过“刷新声音”更新；选择会保存，目标不可用时拒绝开始，不回退系统混音。

v6.2.21：停止方块点击范围扩大；录制胶囊点击时间不再展开，右键可展开面板。
启动工具箱自动预热 OBS，空闲后台掉线自动重新准备，主窗隐藏且悬浮窗显示时同样有效；录屏页可手动“唤醒 OBS”。录制中后台掉线会明确失败，恢复后台后可重新开始，不自动把中断录像当作成片。
空闲退出移除隐藏 OBS 的五秒等待；正在录制时退出仍需先完成保存。
NVENC 速度优先为 P3 单次编码；编码过载时工具箱显示提示、预览降至 5 FPS，成片参数不自动降低。
OBS 录屏 v6.2.25：整个显示器、指定窗口、屏幕区域（独立框选或全屏预览拖选）。
输出分辨率：原始、720p、1080p、1440p、2160p / 4K、4320p / 8K，按短边保持比例，最长边不超过 8192。
视频目标码率：4–200 Mbps；24 / 25 / 30 / 50 / 60 / 120 FPS。
“编码设置”：自动、GPU（NVIDIA NVENC）或 CPU（x264）；CBR 或恒定质量（CQP / CRF）、质量值、编码速度预设、关键帧间隔，H.264 或 GPU HEVC。
自动模式可回退 CPU，明确选择 GPU 时失败会报错。当前仅接入 NVIDIA GPU；CPU 可在其他显卡机器上使用。
8K GPU 输出需要选择 HEVC。最高分辨率、帧率和码率不能视为任意组合的性能承诺；8K 和编码器切换可能重新准备后台。
系统声音和麦克风各有下拉：不录制、默认设备、具体设备。麦克风默认关闭。
录制中预览来自录屏后台；待机预览是当前桌面，窗口待机预览显示桌面上的对应区域。
默认 Ctrl+Shift+F9 开始/停止，Ctrl+Shift+F10 暂停/继续；可在“快捷键设置”中修改、关闭或恢复默认。冲突时保留原设置。
关闭窗口继续录制；从托盘退出时先停止并完成 MP4 保存。
OBS 32.2.2 便携组件已内嵌，首次准备需要解压；预热后复用后台。保存结束释放采集和声音源，保留 OBS 进程等待下次录制。
OBS 使用工具箱专用配置，不读取修改你自己安装的 OBS；从托盘退出或工具箱异常结束时，结束其私有后台。
OBS 使用固定的用户数据目录 obs-recording，升级 EXE 不更换后台路径。工具箱端口探测仅在本机回环接口监听。
OBS 防火墙提示可点取消，本机录制无需外部网络入站。永久取消此提示：运行同目录“关闭录屏防火墙提示.cmd”，确认一次 Windows 管理员提示；仅阻止工具箱私有 OBS 的外部入站访问，不关闭防火墙，不影响个人 OBS。
画面预览目标为 10 FPS，按预览窗实际显示尺寸生成无损 PNG（最高 1920 像素宽，不超过录制尺寸），不改变成片分辨率或录制帧率；隐藏主窗、切换页面、最小化或关闭预览时停止刷新。
使用混合 MP4，停止后等待 OBS 保存完成通知，再复制到指定目录并通知已开启的同步任务。
异常时保留可恢复录像目录并写入日志；不会将未完成录像报告为成片。
需要 Windows 10/11、.NET Framework 4.8、x64 VC++ 运行库和 Windows Media Foundation。
无需手动启动 OBS。真实麦克风和其他机器的稳定性仍需验证，不保证永不卡住。
日常录屏日志记录 OBS 请求耗时、编码器、每五秒资源占用和丢帧统计、停止确认及复制耗时。
显示预览可在录制中关闭/开启，关闭不影响录制。
录屏悬浮球：点中心圆形工具箱 Logo 开始并动画展开计时胶囊，点胶囊内方形按钮结束保存收回球。
点待机球外圈展开完整悬浮面板；录制胶囊的时间和外圈点击不展开，使用右键菜单展开面板；按住即可拖动，移动超过约 4 像素即跟随，无需等待。
右键可切换完整面板、暂停/继续、结束保存、调整 75%/100%/125%/150% 大小、隐藏、查看日志或退出。
大小和球/面板偏好重启保留；隐藏主窗或悬浮控件后继续录制。
默认录制时自动显示，结束并保存后自动隐藏；关闭自动模式时，手动显示的悬浮控件保持开启。
“开始录制时隐藏主窗口”默认关闭；开启后开始录制前隐藏工具箱，结束后恢复，设置重启保留。
手动隐藏后本次录制不反复弹出；悬浮球不显示鼠标悬停提示条。
录像保存后通知已开启且源目录匹配的自动同步任务尽快重查，未保存的录像继续等待；不会替你开启同步。
录像名：2026-10-19 14-30.mp4；窗口录制加窗口名前缀，重名追加 (2)、(3)，不覆盖。
""")
 with zipfile.ZipFile(obs_payload) as archive:
  (out/'OBS-LICENSE.txt').write_bytes(archive.read('data/obs-studio/license/gplv2.txt'))
 (out/'obs-runtime.json').write_text(__import__('json').dumps({'name':'OBS Studio','version':'32.2.2','payload_sha256':__import__('hashlib').sha256(obs_payload.read_bytes()).hexdigest(),'upstream':'https://github.com/obsproject/obs-studio/releases/tag/32.2.2','source':'https://github.com/obsproject/obs-studio/tree/32.2.2','private_config':True,'format':'hybrid_mp4'},indent=2),encoding='utf-8')
 (out/'第三方组件与源码.txt').write_text('OBS Studio 32.2.2，采用 GPL-2.0-or-later，许可证见 OBS-LICENSE.txt。\n组件基于官方便携版，移除浏览器模块及调试符号，未修改 OBS 源码。\n官方原包及上游源码：https://github.com/obsproject/obs-studio/releases/tag/32.2.2\n完整源码及依赖构建说明：https://github.com/obsproject/obs-studio/tree/32.2.2\nOBS 各第三方依赖保留原有许可证；上述许可不替本工具箱仓库选择整体授权。\n',encoding='utf-8-sig')
with (out/'使用说明.txt').open('a',encoding='utf-8') as f:f.write('\n6.3.0 整合优化：剪映批量字幕与 OBS 录屏合入同一工具箱；侧栏选中条平滑滑动、颜色渐变，支持七套主题。修复图标字体重复释放及 OBS 旧连接回调干扰新连接。\n')
if not options.no_zip:
 with zipfile.ZipFile(str(out)+'.zip','w',zipfile.ZIP_DEFLATED) as z:
  for p in out.rglob('*'):
   if p.is_file() and '__pycache__' not in p.parts and p.suffix not in ('.pyc','.pyo') and not p.name.endswith('.baiduyun.uploading.cfg'):z.write(p,out.name+'/'+p.relative_to(out).as_posix())
print(out)
