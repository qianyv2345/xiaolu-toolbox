"""Replay a saved screenshot without opening or changing a Jianying draft."""
from pathlib import Path
import json
import subprocess
import sys

root = Path(__file__).resolve().parents[1]
source, runtime, media = Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve(), sys.argv[3]
mode = sys.argv[4] if len(sys.argv) > 4 else 'timeline'
assert mode in ('timeline', 'library')
folder = root / 'work/jianying-timeline-regression'
folder.mkdir(parents=True, exist_ok=True)
crop, reply_path = folder / 'detail.png', folder / 'reply.json'
test = root / 'work/jianying-automation-tests.exe'
subprocess.run([str(test), f'--{mode}-crop', str(source), str(crop)], check=True)
with subprocess.Popen([str(runtime / 'python/python.exe'), '-u', str(runtime / 'ocr_worker.py')],
                      stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                      text=True, encoding='utf-8') as worker:
    try:
        assert json.loads(worker.stdout.readline())['ready']
        worker.stdin.write(json.dumps({'image': str(crop)}) + '\n')
        worker.stdin.flush()
        reply = json.loads(worker.stdout.readline())
        assert reply['ok']
        reply_path.write_text(json.dumps(reply, ensure_ascii=False), encoding='utf-8')
        print('OCR seconds:', round(reply['seconds'], 3))
    finally:
        worker.terminate()
subprocess.run([str(test), f'--{mode}-result', str(source), str(reply_path), media], check=True)
