"""Build/run real recording checks in an isolated folder (never connects to Resolve).

Optional media decoding: install PyAV in the test Python, then pass --decode.
"""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
from datetime import datetime

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument('--exe', type=Path, help='Use an existing recording trial')
parser.add_argument('--decode', action='store_true', help='Decode every generated MP4 with PyAV')
parser.add_argument('--report-variable-fps', action='store_true', help='Report software encoder frame-rate variation while retaining all other decode checks')
parser.add_argument('--long-seconds', type=int, default=0, help='Extend the final 60 FPS/system-audio recording (0 or 10..3600 seconds)')
args = parser.parse_args()
if args.long_seconds and not 10 <= args.long_seconds <= 3600:
    parser.error('--long-seconds must be 0 or 10..3600')
output = root / 'work' / ('recording-test-' + datetime.now().strftime('%Y%m%d-%H%M%S-%f'))
output.mkdir(parents=True)
if args.exe:
    exe = args.exe.resolve()
else:
    package = output / 'app'
    subprocess.run([sys.executable, str(root / 'build/build_desktop.py'), '--recording',
                    '--no-zip', '--output', str(package)], check=True)
    exe = package / '小鹿的妙妙工具箱.exe'
env=os.environ.copy()
env['XIAOLU_RECORDING_LONG_SECONDS']=str(args.long_seconds)
env.setdefault('XIAOLU_OBS_ROOT',str(output/'obs-runtime'))
process = subprocess.Popen([str(exe), '--recording-self-test', str(output)],env=env)
try:
    code = process.wait(timeout=130+args.long_seconds)
except subprocess.TimeoutExpired:
    process.terminate()
    raise SystemExit('录屏测试超时，检查本地输出：' + str(output))
if code or not (output / 'result.txt').exists():
    error = output / 'error.txt'
    raise SystemExit(error.read_text(encoding='utf-8-sig') if error.exists() else '测试未完成：' + str(output))
print((output / 'result.txt').read_text(encoding='utf-8-sig'))
if args.decode:
    import av
    files = dict(line.split('=', 1) for line in (output / 'recording-files.txt').read_text(encoding='utf-8-sig').splitlines())
    report = []; warnings = []
    for kind in ['window', 'region', 'screen', 'audio', 'static', 'exit']:
        with av.open(files[kind]) as container:
            video = container.streams.video[0]
            if kind == 'window':
                count = 0
                before_minimize = after_restore = False
                for frame in container.decode(video=0):
                    count += 1
                    red, green, blue = map(int, frame.to_ndarray(format='rgb24')[frame.height * 3 // 4, frame.width // 2])
                    if blue > green + 10 and green > red + 5:
                        before_minimize = True
                    if before_minimize and green > red + 30 and green > blue + 30:
                        after_restore = True
                assert after_restore, 'same MP4 contains the target before minimization and after restoration'
            else:
                count = sum(1 for _ in container.decode(video=0))
            duration = container.duration / av.time_base
            if kind == 'exit' and args.long_seconds:
                assert duration >= args.long_seconds-1, 'long recording duration'
                assert abs(float(video.average_rate)-60)<0.5, 'long recording FPS'
            assert count > 0 and duration > 0, kind
            if kind in ['audio', 'static']:
                assert (video.width, video.height) == (640, 360), kind
            if kind == 'region':
                assert (video.width, video.height) == (1920, 1080), kind
            if kind == 'window':
                assert min(video.width, video.height) == 720, kind
            if kind == 'static':
                if abs(float(video.average_rate) - 60) >= 0.5:
                    if not args.report_variable_fps:raise AssertionError(kind + ': software frame rate below 60')
                    assert 24 <= float(video.average_rate) <= 61, kind
                    warnings.append('60 FPS pause/resume sample measured %.2f FPS' % float(video.average_rate))
            if kind == 'region':
                # Software encoding may drop frames under load. Check usable output
                # and retain the measured rate rather than claim a locked 60 FPS.
                assert 10 <= float(video.average_rate) <= 31, kind
            if kind == 'window':
                assert abs(duration - float(files['active_seconds'])) < 0.5, 'pause duration'
            if kind == 'audio':
                assert len(container.streams.audio) == 1
            report.append(dict(kind=kind, width=video.width, height=video.height,
                               duration=duration, frames=count, fps=float(video.average_rate), audio=len(container.streams.audio)))
    with av.open(files['audio']) as container:
        # Confirm audible samples, rather than merely the presence of an AAC track.
        peak = max(abs(float(value)) for frame in container.decode(audio=0)
                   for plane in frame.to_ndarray() for value in plane)
        assert peak > 0.01, 'system audio is silent'
    (output / 'decode-report.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
    print('PASS: complete video decoding, dimensions, pause duration and non-silent audio')
    for warning in warnings:print('WARN:', warning)
print(output)
