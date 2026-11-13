"""Exercise real hidden process handles using an isolated helper; no Resolve writes."""
import os, shutil, subprocess, sys, tempfile
from pathlib import Path

root = Path(__file__).resolve().parents[1]
folder = Path(tempfile.mkdtemp(prefix='xiaolu-export-worker-state-'))
shutil.copy2(root / 'src/connectors/resolve/core.lua', folder / 'core.lua')
(folder / 'BatchMediaCopy.ps1').write_text('''param([string]$Manifest)
$plan = Get-Content -LiteralPath $Manifest -Raw -Encoding UTF8 | ConvertFrom-Json
$job = Split-Path -LiteralPath $Manifest
Start-Sleep -Milliseconds 1500
if ($plan.timelines[0].name -eq 'normal') { [IO.File]::WriteAllText((Join-Path $job 'finished.txt'),'done') }
if ($plan.timelines[0].name -eq 'report-failed') { [IO.File]::WriteAllText((Join-Path $job 'worker-ended.txt'),'report failure'); Start-Sleep -Milliseconds 2000 }
''', encoding='utf-8-sig')
for name in ('normal', 'crashed', 'report-failed'):
    (folder / name).mkdir()
env = dict(os.environ, SYNC_TEST_ROOT=str(folder))
subprocess.run([sys.executable, str(root/'tests/run_lua.py'), 'tests/export_worker_state_spec.lua'], cwd=root, env=env, check=True)
