"""Real copy worker on isolated tiny files; no Resolve or production media writes."""
from pathlib import Path
import json, subprocess, uuid

root = Path(__file__).resolve().parents[1]
workspace = root / 'work' / ('export-results-' + uuid.uuid4().hex[:8])
workspace.mkdir(parents=True)
source = workspace / 'fixture.txt'
source.write_text('copy fixture', encoding='utf-8')
checks = 0

def run_case(name, issues, exports=None, missing=False, expected='review'):
    global checks
    job = workspace / name
    job.mkdir()
    output = job / 'media'
    target = output / 'timeline'
    target.mkdir(parents=True)
    plan = dict(schema=3, copyMedia=True, output=str(output), timelines=[dict(
        name='测试时间线', outputName='timeline', folder=str(target), sourceFolder='Master',
        timelineId='test', timelineIndex=1, issues=issues, exports=exports or {},
        files=[dict(source=str(job/'missing.mov' if missing else source), clip='调整片段', track='video 1')])])
    manifest = job / '任务.json'
    manifest.write_text(json.dumps(plan, ensure_ascii=False), encoding='utf-8-sig')
    proc = subprocess.run(['powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
        str(root/'src/connectors/resolve/BatchMediaCopy.ps1'), '-Manifest', str(manifest), '-NoNotify'],
        capture_output=True)
    assert (job / 'worker-ended.txt').is_file(), (name, proc.stderr)
    notice = json.loads(next(job.glob('导出结果窗口_*.json')).read_text(encoding='utf-8-sig'))
    result = json.loads(next(job.glob('结果_最终_*.json')).read_text(encoding='utf-8-sig'))[0]
    assert result['status'] == expected, (name, result, proc.stdout, proc.stderr)
    assert notice['review'] == (expected=='review') and notice['failed'] == (expected=='failed')
    assert notice['complete'] == (expected=='complete') and notice['schema']==2
    assert proc.returncode == (1 if expected=='failed' else 0), proc.stderr
    if expected=='review':
        assert '文件处理无失败' in notice['summary'] and '未完整导出' not in notice['summary']
        assert not result['complete'] and result['needsCheck'] > 0
    if expected=='failed':
        assert '失败' in notice['summary'] and not result['complete']
    if not missing:
        assert next(target.iterdir()).read_bytes()==source.read_bytes()
    checks += 7

run_case('complete', [], expected='complete')
run_case('no-source', [dict(clip='调整片段',track='video 2',reason='无独立源文件',severity='review')])
run_case('old-manifest', [dict(clip='纯色',track='video 3',reason='无源文件入口')])
run_case('missing-media', [], missing=True, expected='failed')
run_case('drt-failure', [], exports=dict(drt=dict(status='failed',message='DRT失败')), expected='failed')
run_case('no-subtitles', [], exports=dict(drt=dict(status='ok',message='已导出'),
    srt=dict(status='skipped',path='',message='时间线没有字幕轨，已跳过 SRT 导出')), expected='complete')
run_case('missing-subtitle-track', [], exports=dict(srt=dict(status='failed',message='所选字幕轨不存在')), expected='failed')
run_case('api-failure', [dict(clip='错误',track='video 1',reason='读取失败',severity='error')], expected='failed')
run_case('mixed', [dict(clip='复合',track='video 2',reason='嵌套未展开',severity='review')], missing=True, expected='failed')
# Use only synthetic XML. The archived path is stale and must never be opened.
import zipfile
for missing in [False, True]:
    job=workspace/('missing-reference' if missing else 'nested')
    folder=job/'out'/'59'
    folder.mkdir(parents=True)
    drt=job/'nested_1.drt'
    other=job/'fixture.txt'
    other.write_text('relinked',encoding='utf8')
    with zipfile.ZipFile(drt,'w') as z:
        z.writestr('MediaPool/Master/MpFolder.xml','<Folder><Clip DbId="ref"><UniqueMediaPoolItemId>current</UniqueMediaPoolItemId></Clip></Folder>')
        clip='<Clip><MediaRef>ref</MediaRef><MediaFilePath>D:/old/fixture.txt</MediaFilePath></Clip>'
        z.writestr('SeqContainer/compound.xml','<Sequence>'+clip+clip+'</Sequence>')
    plan=dict(schema=3,delivery=True,copyMedia=True,output=str(folder.parent),
              pool=[] if missing else [dict(id='current',source=str(other))],
              timelines=[dict(name='59',outputName='59',folder=str(folder),issues=[],exports={},
                              nestedDrt=str(drt),temporaryDrt=True,files=[dict(source=str(source),clip='original',track='v')])])
    jobfile=job/'job.json'
    jobfile.write_text(json.dumps(plan),encoding='utf8')
    proc=subprocess.run(['powershell.exe','-NoProfile','-ExecutionPolicy','Bypass','-File',
        str(root/'src/connectors/resolve/BatchMediaCopy.ps1'),'-Manifest',str(jobfile),'-NoNotify'],capture_output=True)
    entry=json.loads((job/'ready_000001.json').read_text(encoding='utf-8-sig'))
    assert (job/'titles_000001.json').exists() and not drt.exists()
    assert (folder/'fixture.txt').read_bytes()==source.read_bytes()
    if missing:
        assert proc.returncode==1 and entry['issueFailures']>0 and entry['status']=='failed',entry
    else:
        assert proc.returncode==0 and entry['copied']==2 and not entry['failed'],entry
        assert (folder/'同名素材_2'/'fixture.txt').read_bytes()==other.read_bytes()
    checks+=3
print(f'PASS {checks} export-result checks; {workspace}')
