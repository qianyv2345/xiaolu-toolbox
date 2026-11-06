from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[1]
output = root / 'work/jianying-background-capture-tests.exe'
output.parent.mkdir(exist_ok=True)
sources = root / 'src/connectors/jianying'
subprocess.run([
    r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe', '/nologo', '/target:exe',
    '/platform:x64', '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll',
    '/reference:System.Web.Extensions.dll', f'/out:{output}',
    str(sources / 'BackgroundCapture.cs'), str(sources / 'NativeDesktop.cs'), str(sources / 'LocalOcr.cs'),
    str(root / 'tests/JianyingBackgroundCaptureSpec.cs'),
], check=True)
# Opens only two short-lived, non-activating fixture windows; never sends input to the desktop.
subprocess.run([str(output)], check=True, cwd=root, timeout=30)
