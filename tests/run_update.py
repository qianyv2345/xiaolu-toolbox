from pathlib import Path
import subprocess,sys
root=Path(__file__).resolve().parents[1]
output=root/'work/update-spec.exe';output.parent.mkdir(exist_ok=True)
subprocess.run([r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe','/nologo','/platform:x64','/main:UpdateSpec','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll',f'/out:{output}',*map(str,(root/'src/desktop').glob('*.cs')),*map(str,(root/'src/connectors/recording').glob('*.cs')),*map(str,(root/'src/connectors/jianying').glob('*.cs')),str(root/'tests/UpdateSpec.cs'),str(root/'tests/SubtitleDeliverySpec.cs')],check=True)
subprocess.run([str(output),*sys.argv[1:]],check=True,cwd=root)
