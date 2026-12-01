from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[1]
output = root / 'work/obs-client-spec.exe'
output.parent.mkdir(parents=True, exist_ok=True)
sources = [*sorted((root / 'src/desktop').glob('*.cs')),
           *sorted((root / 'src/connectors/recording').glob('*.cs')),
           *sorted((root / 'src/connectors/jianying').glob('*.cs')),
           root / 'src/connectors/obs/ObsClient.cs', root / 'tests/ObsClientSpec.cs']
subprocess.run([r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe',
                '/nologo', '/platform:x64', '/main:ObsClientSpec',
                '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll',
                '/reference:System.Web.Extensions.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll', f'/out:{output}', *map(str, sources)], check=True)
subprocess.run([str(output)], check=True, cwd=root, timeout=15)
