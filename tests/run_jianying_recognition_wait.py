from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[1]
output = root / 'work/jianying-recognition-wait-tests.exe'
output.parent.mkdir(exist_ok=True)
subprocess.run([
    r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe', '/nologo', '/target:exe',
    '/platform:x64', '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll', '/reference:System.Web.Extensions.dll',
    f'/out:{output}', *map(str, sorted((root / 'src/connectors/jianying').glob('*.cs'))),
    str(root / 'tests/JianyingRecognitionWaitSpec.cs'),
], check=True)
subprocess.run([str(output)], check=True, cwd=root, timeout=30)
