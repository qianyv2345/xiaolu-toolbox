from pathlib import Path
import subprocess
import sys

root = Path(__file__).resolve().parents[1]
output = root / 'work/script-parser-tests.exe'
output.parent.mkdir(parents=True, exist_ok=True)
subprocess.run([
    r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe', '/nologo', '/target:exe',
    '/platform:x64', '/main:ScriptParserSpec',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Web.Extensions.dll',
    '/reference:System.IO.Compression.dll',
    '/reference:System.IO.Compression.FileSystem.dll',
    '/reference:System.Xml.dll',
    f'/out:{output}',
    *map(str, sorted((root / 'src/desktop').glob('*.cs'))),
    *map(str, sorted((root / 'src/connectors/jianying').glob('*.cs'))),
    str(root / 'tests/ScriptParserSpec.cs'),
], check=True)
subprocess.run([str(output), str(root / 'work/script-parser-tests'), *sys.argv[1:]], check=True, cwd=root)
