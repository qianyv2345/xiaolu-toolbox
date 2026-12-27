"""Check the desktop builder's Explorer option without building, signing or installing the extension."""
from pathlib import Path
import argparse
import runpy
import shutil
import subprocess
import sys
import tempfile
from types import SimpleNamespace
from unittest.mock import patch

root = Path(__file__).resolve().parents[1]
builder = root / 'build/build_desktop.py'
parser = argparse.ArgumentParser()
parser.add_argument('runtime', type=Path, help='v7.5.9 shell-extension directory from the official Windows package')
source = parser.parse_args().runtime.resolve()
work = root / 'work/desktop-tests'
work.mkdir(parents=True, exist_ok=True)


class ReachedCompiler(Exception):
    pass


class ReachedExplorerBuild(Exception):
    pass


def invoke(out, runtime=None):
    # Stop before any toolchain can run, including the default SDK/signing path.
    args = [str(builder), '--without-jianying', '--without-recording', '--no-zip', '--output', str(out)]
    if runtime is not None:
        args += ['--explorer-runtime', str(runtime)]

    def explorer_build(repo, directory):
        assert repo == root and directory == out
        raise ReachedExplorerBuild()

    def compile_helper(command, **kwargs):
        assert str(command[0]).endswith('csc.exe') and str(command[-1]).endswith('SubtitleInsertMenu.cs')
        raise ReachedCompiler()

    with patch.object(sys, 'argv', args), patch.object(subprocess, 'run', compile_helper), \
            patch.dict(sys.modules, {'prepare_explorer_runtime': SimpleNamespace(prepare=explorer_build)}):
        try:
            runpy.run_path(str(builder), run_name='__main__')
        except ReachedExplorerBuild:
            return 'default build'
        except ReachedCompiler:
            return 'verified reuse'
        except SystemExit as error:
            assert error.code != 0
            return str(error)
        raise AssertionError('builder did not select an Explorer preparation path')


def snapshot(directory):
    return {p.relative_to(directory): p.read_bytes() for p in directory.rglob('*') if p.is_file()}


with tempfile.TemporaryDirectory(prefix='build-args-', dir=work) as temp:
    area = Path(temp)
    assert invoke(area / 'default') == 'default build'
    runtime = area / '官方运行库'
    shutil.copytree(source, runtime)
    output = area / '原有输出'
    target = output / 'shell-extension'
    target.mkdir(parents=True)
    (output / '小鹿的妙妙工具箱.exe').write_bytes(b'previous build')
    (target / 'Logo.png').write_bytes(b'previous logo')
    previous = snapshot(output)
    official = snapshot(runtime)
    assert len(official) == 5
    for name, data in official.items():
        path = runtime / name
        path.unlink()
        assert '缺少文件' in invoke(output, runtime) and snapshot(output) == previous
        path.write_bytes(bytes([data[0] ^ 1]) + data[1:])
        assert 'SHA-256' in invoke(output, runtime) and snapshot(output) == previous
        path.write_bytes(data)
    extra = runtime / 'extra.txt'
    extra.write_text('must not be bundled', encoding='utf-8')
    assert '清单以外' in invoke(output, runtime) and snapshot(output) == previous
    extra.unlink()
    assert '重叠' in invoke(runtime / 'output', runtime) and not (runtime / 'output').exists()
    assert '重叠' in invoke(area, runtime) and snapshot(runtime) == official
    assert '校验失败' in invoke(area / 'missing', area / 'invalid') and not (area / 'missing').exists()
    assert invoke(output, runtime) == 'verified reuse' and snapshot(target) == official
    times = {p: p.stat().st_mtime_ns for p in target.iterdir()}
    assert invoke(output, runtime) == 'verified reuse'
    assert all(p.stat().st_mtime_ns == timestamp for p, timestamp in times.items())
    (target / 'unrelated.txt').write_bytes(b'keep')
    old_output = snapshot(output)
    assert '其他内容' in invoke(output, runtime) and snapshot(output) == old_output
    assert snapshot(runtime) == official
    print('PASS Explorer runtime: default branch, 5 missing + 5 tampered, unlisted files, overlap, missing path, '
          'verified incremental reuse and existing output protection')
