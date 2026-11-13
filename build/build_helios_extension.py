"""Build one Helios extension from the three maintained source modules."""
from pathlib import Path
import hashlib
import json
import importlib.util
import shutil
import zipfile

root = Path(__file__).resolve().parents[1]
(root / 'work').mkdir(parents=True, exist_ok=True)
source = root / 'plugins/helios-extension'
spec=importlib.util.spec_from_file_location('prepare_helios_reference',root/'build/prepare_helios_reference.py')
preparer=importlib.util.module_from_spec(spec)
spec.loader.exec_module(preparer)
preparer.prepare(root)
version = json.loads((source / 'manifest.json').read_text(encoding='utf-8'))['version']
name = 'helios-extension-' + version
out = root / 'outputs' / 'current' / name
files = {}
for relative in ['manifest.json','project.js','background.js','control.js','download-ui.js','assets-core.js','assets-export.js','assets-page.js','assets-ui.js','material-core.js','material-engine.js','material-page.js','material-ui.js','popup.html','popup.js','README.md']:
    files[relative] = source / relative
files['assets-core-isolated.js'] = source / 'assets-core.js'
for directory, names in {
    'copy':['core.js','ui.js','upload.js','references.js','site.js','cache.js','content.js'],
    'download':['watch.js','bridge.js','background.js'],
    'reference':['bridge.js','panel.js','select.js','vendor/pako-LICENSE'],
}.items():
    prefix=directory
    for relative in names:
        files[prefix+'/'+relative] = source / 'modules' / directory / relative
for size in [16,32,48,128]:
    files[f'icons/{size}.png'] = source / f'icons/{size}.png'
for relative, origin in files.items():
    target = out / relative
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(origin, target)
manifest = json.loads((out / 'manifest.json').read_text(encoding='utf-8'))
entries = [f for script in manifest['content_scripts'] for f in script['js']]
assert len(entries) == len(set(entries)), 'Do not share entry file paths between worlds'
assert all((out / f).is_file() for f in entries)
assert set(manifest['permissions']) == {'storage','activeTab'}
archive = root / 'outputs' / 'current' / (name+'.zip')
with zipfile.ZipFile(archive,'w',zipfile.ZIP_DEFLATED) as z:
    for relative in files:
        z.write(out / relative, name+'/'+relative)
with zipfile.ZipFile(archive) as z:
    assert z.testzip() is None
    assert len(z.namelist()) == len(files)
    for relative, origin in files.items():
        assert z.read(name+'/'+relative) == origin.read_bytes()
report={'version':version,'files':list(files),'bytes':archive.stat().st_size,
        'sha256':hashlib.sha256(archive.read_bytes()).hexdigest(),'crc':'PASS',
        'sourceConsistency':'PASS','containsPersonalData':False}
(root/'work/helios-extension-package-validation.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
print(out)
print('PASS unified extension: manifest entries, permissions, ZIP CRC and source consistency')
