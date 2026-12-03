"""Exercise the delivery dialog, Lua bridge and real copy worker with an isolated Resolve fixture."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import uuid

root = Path(__file__).resolve().parents[1]
token = uuid.uuid4().hex[:10]
area = root / "work" / ("delivery-tests-" + token)
area.mkdir(parents=True)
reports = Path(tempfile.mkdtemp(prefix="xiaolu-delivery-reports-"))
unc = Path(r"\\localhost" + "\\" + area.drive[0] + "$", *area.parts[1:])
second = unc if unc.is_dir() else area
src = sorted((root / "src/desktop").glob("*.cs")) + sorted((root / "src/connectors/jianying").glob("*.cs"))
refs = ["System.Windows.Forms", "System.Drawing", "System.Web.Extensions", "System.Management",
        "System.IO.Compression", "System.IO.Compression.FileSystem"]
exe = area / "delivery-tests.exe"
subprocess.run([r"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe", "/nologo", "/platform:x64",
                "/main:OneClickDeliverySpec", f"/out:{exe}", f"/win32manifest:{root/'src/desktop/app.manifest'}",
                *[f"/reference:{name}.dll" for name in refs], *map(str, src), str(root/"tests/OneClickDeliverySpec.cs")], check=True)
env = dict(os.environ, SYNC_TEST_ROOT=str(area), XIAOLU_PAYLOAD=str(root/"src/connectors/resolve"),
           DELIVERY_TEST_PY=sys.executable, PYTHONIOENCODING="utf-8")
print("Fixture:", area, flush=True)
subprocess.run([str(exe), str(area), str(second), str(reports), *sys.argv[1:]], cwd=root, env=env, check=True, timeout=150)
