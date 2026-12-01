from pathlib import Path
import subprocess
root=Path(__file__).resolve().parents[1]
output=root/'work/import-hotkey-spec.exe'
subprocess.run([r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe','/nologo','/platform:x64','/main:ImportHotkeySpec','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll',f'/out:{output}',*map(str,sorted((root/'src/desktop').glob('*.cs'))),*map(str,sorted((root/'src/connectors/jianying').glob('*.cs'))),str(root/'tests/ImportHotkeySpec.cs')],check=True)
subprocess.run([str(output)],check=True,cwd=root)
