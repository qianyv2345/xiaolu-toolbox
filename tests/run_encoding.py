"""Real encoding checks in a private runtime; never connects to Resolve."""
import argparse, json, os, subprocess
from pathlib import Path
from datetime import datetime
import av
root=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser();p.add_argument('--exe',type=Path,required=True);args=p.parse_args()
folder=root/'work'/('encoding-test-'+datetime.now().strftime('%Y%m%d-%H%M%S'))
folder.mkdir()
env=os.environ.copy();env.setdefault('XIAOLU_OBS_ROOT',str(folder/'obs-runtime'))
proc=subprocess.Popen([str(args.exe.resolve()),'--recording-encoding-self-test',str(folder)],env=env)
try:code=proc.wait(timeout=240)
except subprocess.TimeoutExpired:
    proc.terminate();raise SystemExit('Encoding test timeout: '+str(folder))
if code or not (folder/'result.txt').exists():
    raise SystemExit((folder/'error.txt').read_text('utf-8-sig') if (folder/'error.txt').exists() else str(folder))
report=json.loads((folder/'encoding-files.json').read_text('utf-8-sig'))
for item in report:
    with open(item['path'],'rb') as f,av.open(f) as c:
        video=c.streams.video[0]
        if item['name'] in ('gpu-120-cbr','gpu-120-quality'):
            assert c.streams.audio,(item,'repeat system-audio recording must retain an audio track')
        assert (video.width,video.height)==(item['width'],item['height']),item
        expected=(3840,2160) if item['name'].startswith('gpu-4k') else (7680,4320) if item['name']=='gpu-8k-hevc' else (1920,1080) if item['name']=='gpu-return-1080' else (640,360)
        assert (video.width,video.height)==expected,item
        count=0;boundary=None
        for frame in c.decode(video=0):
            count+=1
            if boundary is None and frame.time is not None and frame.time>.4:
                image=frame.to_image().resize((640,360))
                boundary=[image.getpixel(point) for point in [(5,5),(634,5),(5,354),(634,354)]]
        assert count>0,item
        assert boundary and all(max(abs(v-target) for v,target in zip(pixel,(30,45,65)))<18 for pixel in boundary),(item,'capture region boundaries',boundary)
        measured=float(video.average_rate);assert abs(measured-item['fps'])<.5,(item,measured)
        assert video.codec_context.name==('hevc' if item['name'].endswith('hevc') else 'h264'),item
        item.update(frames=count,measuredFps=measured,duration=c.duration/av.time_base,codec=video.codec_context.name)
(folder/'decode-report.json').write_text(json.dumps(report,indent=2,ensure_ascii=False),'utf-8')
print((folder/'result.txt').read_text('utf-8-sig'));print(json.dumps(report,ensure_ascii=False,indent=2));print(folder)
