from pathlib import Path
import subprocess
import sys
import uuid

root = Path(__file__).resolve().parents[1]
output = root / 'work/HeliosDownloadsSpec.exe'
output.parent.mkdir(parents=True, exist_ok=True)
subprocess.run([
    r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe',
    '/nologo', '/platform:x64', '/reference:System.Web.Extensions.dll', f'/out:{output}',
    str(root / 'src/desktop/HeliosReferenceStore.cs'), str(root / 'src/desktop/SettingsFile.cs'), str(root / 'src/desktop/HeliosDownloads.cs'),
    str(root / 'tests/HeliosDownloadsSpec.cs'),
], check=True)
subprocess.run([str(output), str(root / ('work/helios-downloads-spec-' + uuid.uuid4().hex[:10])), *sys.argv[1:]], check=True, cwd=root)
