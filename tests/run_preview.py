"""Compare preview transport costs during an isolated actual recording."""
import argparse, json, os, subprocess
from pathlib import Path
from datetime import datetime
p=argparse.ArgumentParser();p.add_argument('--exe',type=Path,required=True);args=p.parse_args()
root=Path(__file__).resolve().parents[1]
folder=root/'work'/('preview-test-'+datetime.now().strftime('%Y%m%d-%H%M%S'))
folder.mkdir()
env=os.environ.copy();env.setdefault('XIAOLU_OBS_ROOT',str(root/'work/obs-preview-test-runtime'))
subprocess.run([str(args.exe.resolve()),'--recording-preview-self-test',str(folder)],env=env,timeout=90,check=True)
assert (folder/'result.txt').exists(),(folder/'error.txt').read_text('utf-8-sig') if (folder/'error.txt').exists() else str(folder)
print((folder/'result.txt').read_text('utf-8-sig'))
print((folder/'preview-report.json').read_text('utf-8-sig'))
print(folder)
