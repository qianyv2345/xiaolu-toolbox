"""Use a pinned, verified private portable OBS payload; never copy personal config."""
from pathlib import Path
import hashlib, json, os, shutil, zipfile

VERSION = '32.2.2'
SHA256 = 'bedc9e649e7d2af6f078cb453e7b08982b4a2b6906d14127a2b17c32cb63dc72'

def prepare(root: Path):
    folder = root / 'work/obs-payload'
    folder.mkdir(parents=True, exist_ok=True)
    payload = folder / 'obs-payload-slim.zip'
    if not payload.exists():
        configured = os.environ.get('XIAOLU_OBS_PAYLOAD')
        if not configured:
            raise SystemExit('请设置 XIAOLU_OBS_PAYLOAD 指向 OBS 32.2.2 精简便携包，或放入 work/obs-payload/obs-payload-slim.zip')
        shutil.copyfile(configured, payload)
    if hashlib.sha256(payload.read_bytes()).hexdigest() != SHA256:
        raise SystemExit('OBS 便携组件 SHA-256 校验失败')
    with zipfile.ZipFile(payload) as archive:
        names = {n.lower().replace('\\', '/') for n in archive.namelist()}
        for required in ['bin/64bit/obs64.exe', 'obs-plugins/64bit/obs-websocket.dll', 'obs-plugins/64bit/obs-ffmpeg.dll']:
            if required not in names:
                raise SystemExit('OBS 组件缺失: ' + required)
        if any(n.startswith('config/') for n in names):
            raise SystemExit('OBS 组件不得包含个人配置')
    return payload
