from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[1]
output = root / 'work' / 'resolve-readiness-tests.exe'
output.parent.mkdir(parents=True, exist_ok=True)
compiler = r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
subprocess.run([
    compiler, '/nologo', '/target:exe', '/platform:x64', '/main:ResolveReadinessSpec',
    '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll',
    '/reference:System.Web.Extensions.dll', '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll',
    f'/out:{output}',
    *map(str, sorted((root / 'src/desktop').glob('*.cs'))),
    *map(str, sorted((root / 'src/connectors/recording').glob('*.cs'))),
    *map(str, sorted((root / 'src/connectors/jianying').glob('*.cs'))),
    str(root / 'tests/ResolveReadinessSpec.cs'),
], check=True)
subprocess.run([str(output)], check=True, cwd=root)
