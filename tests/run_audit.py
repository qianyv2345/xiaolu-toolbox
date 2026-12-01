from pathlib import Path
import subprocess
root=Path(__file__).resolve().parents[1]
output=root/'work/audit-spec.exe'
subprocess.run([r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe','/nologo','/platform:x64','/main:AuditSpec','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll',f'/out:{output}',*map(str,(root/'src/desktop').glob('*.cs')),*map(str,(root/'src/connectors/recording').glob('*.cs')),*map(str,(root/'src/connectors/jianying').glob('*.cs')),str(root/'tests/AuditSpec.cs')],check=True)
subprocess.run([str(output)],check=True,cwd=root)
