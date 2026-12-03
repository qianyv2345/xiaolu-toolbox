"""Build a private, relocatable OCR runtime; never install into the user's Python."""
from pathlib import Path
import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import urllib.request
import zipfile

ROOT = Path(__file__).resolve().parents[1]
PYTHON_VERSION = '3.12.10'
REQUIREMENTS = ['rapidocr==3.10.0', 'onnxruntime==1.31.0']


def bundle_v6_models(source, destination):
    hashes = {'det.onnx': 'd73e0058b7a8086bbd57f3d10b8bcd4ff95363f67e06e2762b5e814fe9c9410e',
              'rec.onnx': '5435fd747c9e0efe15a96d0b378d5bd157e9492ed8fd80edf08f30d02fa24634',
              'v6-keys.txt': '769e7fa79bb297b5f18d8dbd149e364a45bc61f2b3f574e5ea836f0b261c23a6'}
    for name, digest in hashes.items():
        path = source / name
        if not path.is_file() or hashlib.sha256(path.read_bytes()).hexdigest() != digest:
            raise ValueError(f'缺少完整的 PP-OCRv6 模型或校验失败：{path}。可用 --timeline-v6 指定已校验的模型目录。')
    destination.mkdir(parents=True, exist_ok=True)
    if source.resolve() != destination.resolve():
        for name in hashes:
            shutil.copy2(source / name, destination / name)
    entries = [dict(file=name, sha256=digest) for name, digest in hashes.items()]
    (destination / 'manifest.json').write_text(json.dumps(dict(model='PP-OCRv6 small', models=entries[:2],
                                                               dictionary=entries[2])), encoding='utf-8')


def prepare(destination, direct=False, v6=None):
    destination = destination.resolve()
    python = destination / 'python'
    python.mkdir(parents=True, exist_ok=True)
    archive = ROOT / 'work' / f'python-{PYTHON_VERSION}-embed-amd64.zip'
    archive.parent.mkdir(exist_ok=True)
    if not archive.exists():
        url = f'https://www.python.org/ftp/python/{PYTHON_VERSION}/{archive.name}'
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({})) if direct else urllib.request.build_opener()
        with opener.open(url, timeout=90) as response:
            archive.write_bytes(response.read())
    with zipfile.ZipFile(archive) as bundle:
        assert bundle.testzip() is None
        for member in bundle.namelist():
            if not (python / member).resolve().is_relative_to(python):
                raise ValueError('Unsafe Python archive member')
        bundle.extractall(python)
    site = python / 'Lib' / 'site-packages'
    marker = destination / 'runtime-ready.json'
    if not marker.exists():
        environment = os.environ.copy()
        if direct:
            environment = {k: v for k, v in environment.items() if k.lower() not in ('http_proxy', 'https_proxy', 'all_proxy')}
        subprocess.run([sys.executable, '-m', 'pip', 'install', '--only-binary=:all:',
                        '--disable-pip-version-check', '--no-compile', '--timeout', '45',
                        '--retries', '2', '--target', str(site), *REQUIREMENTS], check=True, env=environment)
    (python / 'python312._pth').write_text('python312.zip\n.\nLib/site-packages\nimport site\n', encoding='utf-8')
    models = ROOT / 'outputs/ocr-models/PP-OCRv5-mobile'
    manifest = json.loads((models / 'manifest.json').read_text(encoding='utf-8'))
    for entry in manifest['models'] + [manifest['dictionary']]:
        if hashlib.sha256((models / entry['file']).read_bytes()).hexdigest() != entry['sha256']:
            raise ValueError('Model checksum mismatch: ' + entry['file'])
    shutil.copytree(models, destination / 'models', dirs_exist_ok=True)
    target = destination / 'models/timeline-v6'
    bundle_v6_models(v6 or (target if (target / 'det.onnx').is_file() else ROOT / 'outputs/ocr-models/PP-OCRv6-small'), target)
    shutil.copy2(ROOT / 'src/connectors/jianying/ocr_worker.py', destination / 'ocr_worker.py')
    result = subprocess.run([str(python / 'python.exe'), str(destination / 'ocr_worker.py'), '--check'],
                            check=True, capture_output=True, text=True, encoding='utf-8', errors='replace')
    readiness = json.loads(result.stdout)
    readiness['python_archive_sha256'] = hashlib.sha256(archive.read_bytes()).hexdigest()
    readiness['requirements'] = REQUIREMENTS
    marker.write_text(json.dumps(readiness, ensure_ascii=False, indent=2), encoding='utf-8')
    print(destination, flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--destination', type=Path, default=ROOT / 'outputs/jianying-runtime')
    parser.add_argument('--direct-downloads', action='store_true', help='Bypass proxy only for this preparation process')
    parser.add_argument('--timeline-v6', type=Path, help='Directory containing the verified v6 ONNX models and dictionary')
    args = parser.parse_args()
    prepare(args.destination, args.direct_downloads, args.timeline_v6)
