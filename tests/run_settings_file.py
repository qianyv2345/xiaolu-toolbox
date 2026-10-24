from pathlib import Path
import subprocess
root = Path(__file__).resolve().parents[1]
output = root / 'work/settings-file-spec.exe'
output.parent.mkdir(parents=True, exist_ok=True)
subprocess.run([r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe',
                '/nologo', '/platform:x64', f'/out:{output}',
                str(root / 'src/desktop/SettingsFile.cs'),
                str(root / 'tests/SettingsFileSpec.cs')], check=True)
subprocess.run([str(output), str(root / 'work/settings-file-spec')], check=True)
