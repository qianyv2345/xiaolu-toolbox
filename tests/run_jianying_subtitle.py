from pathlib import Path
import subprocess
import sys

root = Path(__file__).resolve().parents[1]
output = root / 'work' / 'jianying-subtitle-tests.exe'
output.parent.mkdir(parents=True, exist_ok=True)
subprocess.run([
    r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe',
    '/nologo', '/target:exe', '/platform:x64', f'/out:{output}',
    str(root / 'src/connectors/jianying/SubtitleBatch.cs'),
    str(root / 'tests/JianyingSubtitleSpec.cs'),
], check=True)
subprocess.run([str(output), *sys.argv[1:]], check=True, cwd=root)
