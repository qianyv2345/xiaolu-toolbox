"""Exercise private OBS loss/recovery and idle exit without touching Resolve."""
import argparse,json,os,subprocess
from pathlib import Path
from datetime import datetime
root=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser();p.add_argument('--exe',type=Path,required=True);args=p.parse_args()
folder=root/'work'/('lifecycle-test-'+datetime.now().strftime('%Y%m%d-%H%M%S'));folder.mkdir()
env=os.environ.copy();env.setdefault('XIAOLU_OBS_ROOT',str(root/'work/obs-lifecycle-test-runtime'))
subprocess.run([str(args.exe.resolve()),'--recording-lifecycle-self-test',str(folder)],env=env,timeout=150,check=True)
assert (folder/'result.txt').exists(),(folder/'error.txt').read_text('utf-8-sig') if (folder/'error.txt').exists() else str(folder)
report=json.loads((folder/'lifecycle-report.json').read_text('utf-8-sig'))
assert report['saved']==2 and report['idleExitMs']<2000,report
assert len(list(folder.glob('*.mp4')))==2,str(folder)
import av
for path in folder.glob('*.mp4'):
    with av.open(path) as c:
        assert sum(1 for _ in c.decode(video=0))>30,path
pid=report['ownedObsPid']
check=subprocess.run(['powershell.exe','-NoProfile','-Command',f'if(Get-Process -Id {pid} -ErrorAction SilentlyContinue){{exit 1}}'],capture_output=True)
assert check.returncode==0,('private OBS survived exit',pid)
print((folder/'result.txt').read_text('utf-8-sig'));print(json.dumps(report));print(folder)
