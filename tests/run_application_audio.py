"""Real two-process audio isolation checks; never connects to Resolve."""
import argparse
from datetime import datetime
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import wave

import av
import numpy as np

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument('--exe', type=Path, required=True)
args = parser.parse_args()
folder = root / 'work' / ('application-audio-' + datetime.now().strftime('%Y%m%d-%H%M%S'))
folder.mkdir()
compiler = r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
subprocess.run([compiler, '/nologo', '/target:winexe', '/reference:System.Windows.Forms.dll',
                '/reference:System.Drawing.dll', '/out:' + str(folder / 'AudioTarget.exe'),
                str(root / 'tests/AudioFixture.cs')], check=True)
shutil.copyfile(folder / 'AudioTarget.exe', folder / 'AudioOther.exe')
for hz in (440, 880):
    samples = (np.sin(2 * np.pi * hz * np.arange(48000) / 48000) * 3500).astype('<i2')
    with wave.open(str(folder / f'{hz}.wav'), 'wb') as wav:
        wav.setparams((1, 2, 48000, 0, 'NONE', 'not compressed'))
        wav.writeframes(samples.tobytes())
env = os.environ.copy()
env['XIAOLU_OBS_ROOT'] = str(folder / 'obs-runtime')
process = subprocess.run([str(args.exe.resolve()), '--recording-application-audio-self-test', str(folder)],
                         env=env, timeout=150)
if process.returncode or not (folder / 'result.txt').exists():
    error = folder / 'error.txt'
    raise SystemExit(error.read_text('utf-8-sig') if error.exists() else str(folder))
print((folder / 'result.txt').read_text('utf-8-sig'))
paths = dict(line.split('=', 1) for line in (folder / 'audio-files.txt').read_text('utf-8-sig').splitlines())
report = {}
for kind, path in paths.items():
    with av.open(path) as container:
        count = sum(1 for frame in container.decode(video=0))
        assert count > 10, (kind, count)
    with av.open(path) as container:
        rate = container.streams.audio[0].rate
        samples = np.concatenate([frame.to_ndarray().mean(axis=0) for frame in container.decode(audio=0)])
    # Skip startup; inspect successive complete 1s windows, including after minimization.
    windows = [samples[i:i+rate] for i in range(rate, len(samples)-rate+1, rate)]
    assert windows, kind
    values = []
    for window in windows:
        spectrum = np.abs(np.fft.rfft(window * np.hanning(len(window)))) / len(window)
        values.append([float(spectrum[hz-3:hz+4].max()) for hz in (440, 880)])
    target, other = np.max(values, axis=0)
    if kind == 'application':
        assert min(v[0] for v in values) > 0.0002, (kind, values)
        assert other < target / 100, ('other application leaked', values)
    elif kind == 'system':
        assert target > 0.0002 and other > 0.0002, (kind, values)
    elif kind == 'silent':
        assert max(abs(samples)) < 0.0001, ('silent target captured other audio', values)
    elif kind == 'recovery':
        assert other > 0.0002, (kind, values)
    report[kind] = dict(frames=count, seconds=len(samples)/rate, target440=target,
                        other880=other, windows=values)
(folder / 'spectrum-report.json').write_text(json.dumps(report, indent=2), 'utf-8')
print(json.dumps(report, indent=2))
print('PASS: complete video decode and process audio isolation, system mix and silent target')
print(folder)
