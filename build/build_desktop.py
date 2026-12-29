from pathlib import Path
import argparse,filecmp,hashlib,json,shutil,subprocess,sys,tempfile,zipfile
_build_dir=str(Path(__file__).resolve().parent)
if _build_dir not in sys.path:sys.path.insert(0,_build_dir)

# From qianyv2345/xiaolu-toolbox v7.5.9, xiaolu-toolbox-windows-v7.5.9.zip
# SHA-256 93f8c8482f8d2f9a332acdd473783008e315e868ca52c061657ba97522401f69.
# The DLL, signed MSIX, public certificate, script and logo are one release set.
EXPLORER_759 = {
    'Install-ExplorerMenu.ps1': (4602, '04b216ec728df419d168fd29f59ccc3e438670b9d140d88896196a8d6a63fb3f'),
    'Logo.png': (103301, '09fc20a364f7282bf8330a491a53f75276676899eb09dad5c0607b5769278505'),
    'XiaoluExplorer.cer': (745, '13257e5fbf20a20786cb39b6621cf46c0e79c98e68786c672b9b343eebfb8268'),
    'XiaoluExplorer.msix': (3539, '439552851753001667ee7fae42736814f3fdaf9c77d43baa7e46d6d9e88335ef'),
    'XiaoluExplorerCommand.dll': (235520, 'd5284a1a9fef08da2bd81dd522b6e81602a98acfa52f6940a3bb1b6154494d43'),
}


def read_explorer_runtime(source, out):
    """Verify the entire release set before creating or modifying output files."""
    source = source.resolve()
    if source.is_relative_to(out) or out.is_relative_to(source):
        raise ValueError('运行库和输出目录不能重叠，请用 --output 选择独立目录。')
    entries = {p.name: p for p in source.iterdir()}
    missing = EXPLORER_759.keys() - entries.keys()
    unexpected = entries.keys() - EXPLORER_759.keys()
    if missing:
        raise ValueError('缺少文件：' + ', '.join(sorted(missing)))
    if unexpected:
        raise ValueError('包含 v7.5.9 清单以外的文件或目录：' + ', '.join(sorted(unexpected)))
    verified = {}
    for name, (size, digest) in EXPLORER_759.items():
        path = entries[name]
        if path.is_symlink() or not path.is_file():
            raise ValueError('需要普通文件：' + name)
        with path.open('rb') as stream:
            data = stream.read(size + 1)
        if len(data) != size or hashlib.sha256(data).hexdigest() != digest:
            raise ValueError('SHA-256 校验失败：' + name)
        verified[name] = data
    return verified


def copy_explorer_runtime(verified, out):
    target = out / 'shell-extension'
    if target.is_symlink() or target.resolve() != target:
        raise SystemExit('输出目录中的 shell-extension 不能是链接，请选择独立的 --output 目录。')
    if target.exists() and (not target.is_dir() or any(
            p.name not in verified or p.is_symlink() or not p.is_file() for p in target.iterdir())):
        raise SystemExit('输出目录的 shell-extension 包含其他内容，请选择独立的 --output 目录。')
    # Write the exact bytes checked above, even if the input folder changes.
    with tempfile.TemporaryDirectory(dir=out) as staging:
        for name, data in verified.items():
            current = target / name
            # Explorer can hold a loaded DLL open between development builds.
            if current.is_file() and current.stat().st_size == len(data) and current.read_bytes() == data:
                continue
            (Path(staging) / name).write_bytes(data)
        target.mkdir(exist_ok=True)
        for path in Path(staging).iterdir():
            path.replace(target / path.name)


parser=argparse.ArgumentParser()
parser.add_argument('--recording',action='store_true',help='Build with the private portable OBS recording backend')
parser.add_argument('--no-zip',action='store_true',help='Skip ZIP creation during local iteration')
parser.add_argument('--output',type=Path,help='Build into a separate directory without replacing a running EXE')
parser.add_argument('--without-recording',dest='recording',action='store_false',help='Build without recording for regression checks')
parser.add_argument('--jianying',action='store_true',help='Include the offline OCR runtime (default)')
parser.add_argument('--without-jianying',dest='jianying',action='store_false',help='Keep Jianying scan preview but omit its OCR runtime')
parser.add_argument('--jianying-runtime',type=Path,help='Use an existing prepared OCR runtime directory')
parser.add_argument('--explorer-runtime',type=Path,help='Reuse the verified v7.5.9 shell-extension directory without compiling or signing it')
parser.add_argument('--timeline-v6',type=Path,help='Source of the verified default PP-OCRv6 models and dictionary')
parser.set_defaults(recording=True,jianying=True)
options=parser.parse_args()
root=Path(__file__).resolve().parents[1];build=root/'work/independent-build'
package_prefix='小鹿的妙妙工具箱_独立EXE_v7.6.3_'
name=package_prefix+('剧本预览与自动上轨版' if options.jianying else 'OBS试用版')
if not options.recording:name=package_prefix+('剪映版' if options.jianying else '精简检查版')
out=(options.output or root/'outputs/current'/name).resolve()
if options.explorer_runtime is not None:
 try:
  explorer_files=read_explorer_runtime(options.explorer_runtime,out)
 except (OSError, ValueError) as error:
  raise SystemExit('资源管理器扩展校验失败，请指定 v7.5.9 完整包中的 shell-extension 目录：'+str(error)) from error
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
if (out/'Helios功能扩展').exists():raise SystemExit('输出目录包含旧扩展，请用 --output 选择新目录。')
out.mkdir(parents=True,exist_ok=True)
if options.explorer_runtime is None:
 from prepare_explorer_runtime import prepare as prepare_explorer
 prepare_explorer(root,out)
else:
 copy_explorer_runtime(explorer_files,out)
if options.jianying:
 bundled_runtime=out/'jianying-runtime'
 def copy_runtime_file(source,destination):
  # Local iterations keep the identical, large runtime untouched.
  if not Path(destination).is_file() or not filecmp.cmp(source,destination,shallow=False):shutil.copy2(source,destination)
  return str(destination)
 if runtime!=bundled_runtime:shutil.copytree(runtime,bundled_runtime,dirs_exist_ok=True,copy_function=copy_runtime_file,ignore=shutil.ignore_patterns('__pycache__','*.pyc','*.pyo','*.baiduyun.uploading.cfg'))
 shutil.copy2(root/'src/connectors/jianying/ocr_worker.py',bundled_runtime/'ocr_worker.py')
 from prepare_jianying_runtime import bundle_v6_models
 existing=runtime/'models/timeline-v6'
 source=options.timeline_v6 or (existing if (existing/'det.onnx').is_file() else root/'outputs/ocr-models/PP-OCRv6-small')
 bundle_v6_models(source,bundled_runtime/'models/timeline-v6')
if options.recording:
 from prepare_obs_runtime import prepare
 obs_payload=prepare(root)
assets={name:root/'src/connectors/resolve'/name for name in ['bootstrap.lua','bridge.lua','core.lua','json.lua','video_overlay.lua','freeze_frame.lua','freeze_template.lua','audio_stems.lua','timeline_qc.lua','subtitle_jobs.lua']}
for name in ('cut_handles.lua','bin_sort.lua','episode_duration.lua','episode_scene_cuts.lua'):assets[name]=root/'src/connectors/resolve'/name
assets['xingjiang-landscape.xml']=root/'src/connectors/resolve/presets/星酱横屏.xml'
assets['xingjiang-portrait.xml']=root/'src/connectors/resolve/presets/星酱竖屏.xml'
assets['toolbox-logo.png']=root/'assets/toolbox-logo.png'
assets['BatchMediaCopy.ps1']=root/'src/connectors/resolve/BatchMediaCopy.ps1';assets['toolbox-icon.ico']=root/'assets/toolbox-desktop.ico'
compiler=r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
build.mkdir(parents=True,exist_ok=True)
menu_helper=build/'SubtitleInsertMenu.exe'
wpf=Path(compiler).parent/'WPF'
subprocess.run([compiler,'/nologo','/target:exe','/platform:x64','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll',
    *[f'/reference:{wpf/(lib+".dll")}' for lib in ('WindowsBase','UIAutomationClient','UIAutomationTypes')],
    f'/out:{menu_helper}',str(root/'src/connectors/resolve/SubtitleInsertMenu.cs')],check=True)
assets['SubtitleInsertMenu.exe']=menu_helper
cmd=[compiler,'/nologo','/target:winexe','/platform:x64','/optimize+','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll','/reference:System.Management.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll','/reference:System.Xml.dll',f'/out:{out/"小鹿的妙妙工具箱.exe"}',f'/win32icon:{assets["toolbox-icon.ico"]}']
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
shutil.copy2(root/'docs/PACKAGE_QUICK_START.txt',out/'使用说明.txt')
if options.recording:
 helpers=out/'辅助工具';helpers.mkdir(exist_ok=True)
 shutil.copy2(root/'build/configure_recording_firewall.ps1',helpers/'configure_recording_firewall.ps1')
 (helpers/'关闭录屏防火墙提示.cmd').write_text('@echo off\r\npowershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0configure_recording_firewall.ps1"\r\nif errorlevel 1 (echo Firewall setup failed or was cancelled. & pause & exit /b 1)\r\necho Done. External inbound access is blocked; local recording still works.\r\npause\r\n',encoding='ascii')
 with zipfile.ZipFile(obs_payload) as archive:
  (out/'OBS-LICENSE.txt').write_bytes(archive.read('data/obs-studio/license/gplv2.txt'))
 (out/'obs-runtime.json').write_text(__import__('json').dumps({'name':'OBS Studio','version':'32.2.2','payload_sha256':__import__('hashlib').sha256(obs_payload.read_bytes()).hexdigest(),'upstream':'https://github.com/obsproject/obs-studio/releases/tag/32.2.2','source':'https://github.com/obsproject/obs-studio/tree/32.2.2','private_config':True,'format':'hybrid_mp4'},indent=2),encoding='utf-8')
 (out/'第三方组件与源码.txt').write_text('OBS Studio 32.2.2，采用 GPL-2.0-or-later，许可证见 OBS-LICENSE.txt。\n组件基于官方便携版，移除浏览器模块及调试符号，未修改 OBS 源码。\n官方原包及上游源码：https://github.com/obsproject/obs-studio/releases/tag/32.2.2\n完整源码及依赖构建说明：https://github.com/obsproject/obs-studio/tree/32.2.2\nOBS 各第三方依赖保留原有许可证；上述许可不替本工具箱仓库选择整体授权。\n',encoding='utf-8-sig')
(out/'手动连接达芬奇.cmd').write_bytes('@echo off\r\nchcp 65001 >nul\r\nstart "" "%~dp0小鹿的妙妙工具箱.exe" --manual-resolve\r\n'.encode('utf-8'))
if not options.no_zip:
 with zipfile.ZipFile(str(out)+'.zip','w',zipfile.ZIP_DEFLATED) as z:
  for p in out.rglob('*'):
   if p.is_file() and '__pycache__' not in p.parts and p.suffix not in ('.pyc','.pyo') and not p.name.endswith('.baiduyun.uploading.cfg'):z.write(p,out.name+'/'+p.relative_to(out).as_posix())
print(out)
