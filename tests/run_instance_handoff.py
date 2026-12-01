from pathlib import Path
import subprocess,time,uuid
root=Path(__file__).resolve().parents[1]
area=root/'work'/('handoff-'+uuid.uuid4().hex[:10]);area.mkdir(parents=True)
sources=[str(p) for folder in ['src/desktop','src/connectors/jianying'] for p in sorted((root/folder).glob('*.cs')) if p.name!='Program.cs']
compiler=r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
programs={}
for mode in ['old','new']:
    exe=area/(mode+'.exe');programs[mode]=exe
    cmd=[compiler,'/nologo','/target:exe','/platform:x64','/main:InstanceHandoffSpec','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll',f'/out:{exe}']
    if mode=='old':cmd+=['/define:OLD']
    subprocess.run(cmd+sources+[str(root/'tests/InstanceHandoffSpec.cs')],check=True)
subprocess.run([str(programs['new']),'self',str(area/'ui')],check=True)
def wait_file(path,timeout=15):
    deadline=time.monotonic()+timeout
    while not path.exists():
        if time.monotonic()>deadline:raise AssertionError('Timed out: '+str(path))
        time.sleep(.05)
def request(version,folder,pipe,replace=False):
    return subprocess.check_output([str(programs[version]),'request',str(folder),pipe,'replace' if replace else 'probe'],text=True).strip()
checks=0
for version,busy in [('old',False),('old',True),('new',False)]:
    key=uuid.uuid4().hex;folder=area/key;folder.mkdir();pipe='XiaoluHandoffTest_'+key;mutex='Local\\XiaoluHandoffTest_'+key
    host=subprocess.Popen([str(programs[version]),'host',str(folder),pipe,mutex]+(['busy'] if busy else []))
    clients=[]
    try:
        wait_file(folder/'ready')
        assert request(version,folder,pipe,True)=='Wake';checks+=1
        assert host.poll() is None;checks+=1
        if version=='new':
            assert request('old',folder,pipe,True)=='Wake';checks+=1
            assert host.poll() is None;checks+=1
            continue
        assert request('new',folder,pipe)=='Ready';checks+=1
        if busy:
            assert request('new',folder,pipe,True)=='Busy';checks+=1
            assert host.poll() is None;checks+=1
            cancelled=folder/'cancelled';cancelled.mkdir()
            subprocess.run([str(programs['new']),'cancel-upgrade',str(cancelled),pipe,mutex],check=True,timeout=12)
            assert host.poll() is None and (cancelled/'secondary').exists();checks+=1
        target=folder/'incoming';target.mkdir()
        client=subprocess.Popen([str(programs['new']),'upgrade',str(target),pipe,mutex]);clients.append((client,target))
        if busy:
            time.sleep(1);assert host.poll() is None and not (target/'ready').exists();checks+=1
            (folder/'release').write_text('ready')
        wait_file(target/'ready');host.wait(timeout=10)
        assert host.returncode==0 and (folder/'normal-exit').exists();checks+=1
        assert client.poll() is None;checks+=1
        # A third launch at the same version wakes this primary; no replacement.
        third=folder/'same';third.mkdir()
        subprocess.run([str(programs['new']),'upgrade',str(third),pipe,mutex],check=True,timeout=12)
        assert (third/'secondary').exists() and client.poll() is None;checks+=1
    finally:
        (folder/'finish').write_text('finish')
        for client,target in clients:(target/'finish').write_text('finish')
        for process in [host]+[c for c,_ in clients]:process.wait(timeout=12)
key=uuid.uuid4().hex;folder=area/key;folder.mkdir();pipe='XiaoluHandoffTest_'+key;mutex='Local\\XiaoluHandoffTest_'+key
host=subprocess.Popen([str(programs['old']),'host',str(folder),pipe,mutex]);clients=[]
try:
    wait_file(folder/'ready')
    for index in range(2):
        target=folder/str(index);target.mkdir();clients.append((subprocess.Popen([str(programs['new']),'upgrade',str(target),pipe,mutex]),target))
    deadline=time.monotonic()+15
    while time.monotonic()<deadline:
        if sum((p/'ready').exists() for _,p in clients)==1 and sum((p/'secondary').exists() for _,p in clients)==1:break
        time.sleep(.05)
    assert sum((p/'ready').exists() for _,p in clients)==1 and sum((p/'secondary').exists() for _,p in clients)==1;checks+=1
    host.wait(timeout=8);assert (folder/'normal-exit').exists();checks+=1
finally:
    (folder/'finish').write_text('finish')
    for client,target in clients:(target/'finish').write_text('finish')
    for process in [host]+[c for c,_ in clients]:process.wait(timeout=12)
print(f'PASS {checks} isolated two-version process checks: graceful replacement, busy wait, cancellation, concurrent startup, wake and no downgrade')
print(area)
