from pathlib import Path
import subprocess
import sys
root = Path(__file__).resolve().parents[1]
output = root / 'work/freeze-shortcut-tests.exe'
output.parent.mkdir(parents=True, exist_ok=True)
subprocess.run([
    r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe', '/nologo', '/target:exe',
    '/platform:x64', '/main:FreezeShortcutSpec', '/reference:System.Windows.Forms.dll',
    '/reference:System.Drawing.dll', '/reference:System.Web.Extensions.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll', f'/out:{output}',
    *map(str, sorted((root / 'src/desktop').glob('*.cs'))),
    *map(str, sorted((root / 'src/connectors/jianying').glob('*.cs'))),
    str(root / 'tests/FreezeShortcutSpec.cs'),
], check=True)
subprocess.run([str(output), *sys.argv[1:]], check=True, cwd=root)
