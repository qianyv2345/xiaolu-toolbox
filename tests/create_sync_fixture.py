from pathlib import Path
import wave,os,time,uuid
root=Path.cwd()/'work'/('sync-fixture-'+uuid.uuid4().hex[:10]);source=root/'SyncInput'
for folder in [source/'音乐'/'子层',source/'Empty',root/'queued_folder'/'Nested',root/'OtherInput',root/'alias'/'SyncInput']: folder.mkdir(parents=True,exist_ok=True)
for path in [source/'music.wav',source/'remove-me.wav',source/'音乐'/'子层'/'声音.wav',source/'next.wav.pending',root/'queued_folder'/'Nested'/'later.wav',root/'OtherInput'/'second.wav']:
 with wave.open(str(path),'wb') as w: w.setnchannels(1);w.setsampwidth(2);w.setframerate(8000);w.writeframes(b'\0\0'*800)
 os.utime(path,(time.time()-30,time.time()-30))
(source/'ignore.txt').write_text('not media')
(Path.cwd()/'work/sync-fixture-path.txt').write_text(str(root),encoding='utf-8')
print(root)
