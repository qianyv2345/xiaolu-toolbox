from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[1]
output = root / 'work/jianying-clipboard-tests.exe'
output.parent.mkdir(exist_ok=True)
subprocess.run([
    r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe', '/nologo', '/target:exe',
    '/platform:x64', '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll',
    f'/out:{output}', str(root / 'src/connectors/jianying/NativeDesktop.cs'),
    str(root / 'src/connectors/jianying/ManuscriptInput.cs'), str(root / 'src/connectors/jianying/LocalOcr.cs'),
    str(root / 'src/connectors/jianying/BackgroundCapture.cs'),
    '/reference:System.Web.Extensions.dll', str(root / 'tests/JianyingClipboardSpec.cs'),
], check=True)
subprocess.run([str(output)], check=True, cwd=root, timeout=40)
