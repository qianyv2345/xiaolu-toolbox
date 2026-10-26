"""Build the small native Windows 11 menu and a locally signed sparse package.
The private signing key stays non-exportable in CurrentUser/My; only CER is copied.
"""
from pathlib import Path
import hashlib,json,shutil,subprocess,urllib.request,zipfile
ZIG_VERSION='0.14.1'
SDK_VERSION='10.0.26100.3916'
def prepare(root,out):
 cache=root/'work/shell-toolchain';cache.mkdir(parents=True,exist_ok=True)
 zig=cache/f'zig-x86_64-windows-{ZIG_VERSION}/zig.exe'
 if not zig.exists():
  index=json.load(urllib.request.urlopen('https://ziglang.org/download/index.json',timeout=60))[ZIG_VERSION]['x86_64-windows']
  archive=cache/'zig.zip'
  if not archive.exists():urllib.request.urlretrieve(index['tarball'],archive)
  if hashlib.sha256(archive.read_bytes()).hexdigest()!=index['shasum']:raise ValueError('Zig download hash mismatch')
  with zipfile.ZipFile(archive) as z:z.extractall(cache)
 sdk=cache/'sdk/bin/10.0.26100.0/x64';makeappx=sdk/'makeappx.exe';signtool=sdk/'signtool.exe'
 if not makeappx.exists() or not signtool.exists() or not (sdk/'wintrust.dll.ini').exists():
  archive=cache/'sdk-buildtools.nupkg'
  if not archive.exists():urllib.request.urlretrieve(f'https://api.nuget.org/v3-flatcontainer/microsoft.windows.sdk.buildtools/{SDK_VERSION}/microsoft.windows.sdk.buildtools.{SDK_VERSION}.nupkg',archive)
  with zipfile.ZipFile(archive) as z:
   for n in z.namelist():
    if '/x64/' in n and not n.endswith('/'):z.extract(n,cache/'sdk')
 target=out/'shell-extension';target.mkdir(parents=True,exist_ok=True)
 source=root/'src/connectors/explorer'
 subprocess.run([str(zig),'c++','-target','x86_64-windows-gnu','-std=c++17','-O2','-s','-shared','-static',str(source/'ExplorerCommand.cpp'),'-o',str(target/'XiaoluExplorerCommand.dll'),'-lole32','-loleaut32','-luuid','-lshlwapi','-lshell32'],check=True)
 (target/'ExplorerCommand.lib').unlink(missing_ok=True)
 staging=root/'work/explorer-package';staging.mkdir(parents=True,exist_ok=True)
 shutil.copy2(source/'AppxManifest.xml',staging/'AppxManifest.xml')
 shutil.copy2(root/'assets/toolbox-logo.png',target/'Logo.png')
 shutil.copy2(source/'Install-ExplorerMenu.ps1',target/'Install-ExplorerMenu.ps1')
 subprocess.run([str(makeappx),'pack','/o','/nv','/d',str(staging),'/p',str(target/'XiaoluExplorer.msix')],check=True)
 subprocess.run(['powershell.exe','-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',str(root/'build/sign_explorer_package.ps1'),'-Package',str(target/'XiaoluExplorer.msix'),'-PublicCertificate',str(target/'XiaoluExplorer.cer'),'-SignTool',str(signtool),'-BuildState',str(cache/'signing-thumbprint.txt')],check=True)
 return target
if __name__=='__main__':
 import sys
 root=Path(__file__).resolve().parents[1];prepare(root,Path(sys.argv[1]).resolve())

