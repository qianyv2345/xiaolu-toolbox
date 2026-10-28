from pathlib import Path
import subprocess,shutil,wave,time,sys
root=Path(__file__).resolve().parents[1]
package=Path(sys.argv[1]).resolve() if len(sys.argv)>1 else root/'outputs/小鹿的妙妙工具箱_独立EXE_v6.4.9_第一层菜单与快捷键版'
fixture=root/'work/explorer-command-fixture';fixture.mkdir(parents=True,exist_ok=True)
shutil.copytree(package/'shell-extension',fixture/'shell-extension',dirs_exist_ok=True)
media=fixture/'素材';media.mkdir(exist_ok=True)
with wave.open(str(media/'打雷 02.wav'),'wb') as f:f.setnchannels(1);f.setsampwidth(2);f.setframerate(8000);f.writeframes(b'\0\0'*800)
(media/'不支持.txt').write_text('fixture');received=fixture/'received.txt';received.unlink(missing_ok=True)
for category in ['music','sfx']:(fixture/f'received-{category}.txt').unlink(missing_ok=True)
source=fixture/'Receiver.cs';source.write_text('using System;using System.IO;class Receiver{static void Main(string[] args){string name=args[0]=="--import-music"?"received-music.txt":args[0]=="--import-sfx"?"received-sfx.txt":"received.txt";File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name),args);}}')
subprocess.run([r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe','/nologo','/target:winexe',f'/win32icon:{root/"assets/toolbox-icon.ico"}',f'/out:{fixture/"小鹿的妙妙工具箱.exe"}',str(source)],check=True)
zig=root/'work/shell-toolchain/zig-x86_64-windows-0.14.1/zig.exe';exe=root/'work/explorer-command-spec.exe'
subprocess.run([str(zig),'c++','-target','x86_64-windows-gnu','-municode','-static','-O2',str(root/'tests/ExplorerCommandSpec.cpp'),'-o',str(exe),'-lole32','-luuid','-lshell32','-lshlwapi'],check=True)
subprocess.run([str(exe),str(fixture/'shell-extension/XiaoluExplorerCommand.dll'),str(media/'打雷 02.wav'),str(media/'不支持.txt'),str(media)],check=True)
for i in range(30):
 if received.exists():break
 time.sleep(.1)
assert received.read_text(encoding='utf-8-sig').splitlines()==['--import-media',str(media/'打雷 02.wav')]
for category in ['music','sfx']:
 target=fixture/f'received-{category}.txt'
 for i in range(30):
  if target.exists():break
  time.sleep(.1)
 assert target.read_text(encoding='utf-8-sig').splitlines()==[f'--import-{category}',str(media/'打雷 02.wav')]
print('PASS exact Unicode path delivered to isolated receiver, no registration or Resolve project changes')
