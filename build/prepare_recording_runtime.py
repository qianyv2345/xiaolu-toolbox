"""Fetch the pinned official NuGet package; ship only the x64 DLL and its license."""
from pathlib import Path
import hashlib
import json
import urllib.request
import zipfile

VERSION = '7.0.1'
SHA256 = '5032db2821316391fe0322739d658bd8ce4ef059b02542e97b09fa1e47c04e84'
ROOT = Path(__file__).resolve().parents[1]
URL = f'https://api.nuget.org/v3-flatcontainer/screenrecorderlib/{VERSION}/screenrecorderlib.{VERSION}.nupkg'

def prepare():
    cache = ROOT / 'work/recording-research'
    cache.mkdir(parents=True, exist_ok=True)
    package = cache / f'screenrecorderlib.{VERSION}.nupkg'
    if not package.exists():
        with urllib.request.urlopen(URL, timeout=120) as response:
            package.write_bytes(response.read())
    if hashlib.sha256(package.read_bytes()).hexdigest() != SHA256:
        raise SystemExit('录屏依赖校验失败，请移走缓存包后重试：' + str(package))
    output = ROOT / 'outputs/recording-runtime'
    output.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(package) as archive:
        for source, name in [('build/x64/ScreenRecorderLib.dll', 'ScreenRecorderLib.dll'),
                             ('LICENSE', 'ScreenRecorderLib-LICENSE.txt')]:
            (output / name).write_bytes(archive.read(source))
    manifest = {'name': 'ScreenRecorderLib', 'version': VERSION, 'package_sha256': SHA256,
                'url': URL, 'platform': 'x64', 'license': 'MIT',
                'dll_sha256': hashlib.sha256((output / 'ScreenRecorderLib.dll').read_bytes()).hexdigest()}
    (output / 'recording-runtime.json').write_text(json.dumps(manifest, indent=2), encoding='utf-8')
    return output

if __name__ == '__main__':
    print(prepare())
