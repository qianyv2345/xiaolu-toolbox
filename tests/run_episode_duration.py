"""Exercise the read-only Lua adapter, native preview, and generated XLSX files."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
from xml.etree import ElementTree as ET
import zipfile
from windows_ui_desktop import run_gui_test

root = Path(__file__).resolve().parents[1]
(root / "work").mkdir(exist_ok=True)
area = Path(tempfile.mkdtemp(prefix="episode-duration-", dir=root / "work"))
print("Fixture:", area, flush=True)
for spec, prefix, filename in [("episode_duration_spec", "DURATION_FIXTURE ", "fixture.json"),
                               ("episode_scene_cuts_spec", "SCENE_FIXTURE ", "scenes.json")]:
    lua = subprocess.run([sys.executable, "tests/run_lua.py", f"tests/{spec}.lua"],
                         cwd=root, env=dict(os.environ, PYTHONIOENCODING="utf-8",
                                            XIAOLU_PAYLOAD=str(root / "src/connectors/resolve")), capture_output=True)
    if lua.returncode:
        raise SystemExit((lua.stdout + lua.stderr).decode("utf-8", errors="replace"))
    payload = next(line.removeprefix(prefix) for line in lua.stdout.decode("utf-8").splitlines() if line.startswith(prefix))
    (area / filename).write_text(json.dumps(json.loads(payload), ensure_ascii=False), encoding="utf-8")
exe = area / "duration-tests.exe"
sources = [p for folder in ("src/desktop", "src/connectors/jianying", "src/connectors/recording", "src/connectors/obs")
           for p in sorted((root / folder).glob("*.cs"))]
references = ["System.Windows.Forms", "System.Drawing", "System.Web.Extensions", "System.Management",
              "System.IO.Compression", "System.IO.Compression.FileSystem"]
subprocess.run([r"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe", "/nologo", "/platform:x64",
                "/main:EpisodeDurationSpec", "/define:RECORDING", f"/out:{exe}", f"/win32manifest:{root / 'src/desktop/app.manifest'}",
                f"/win32icon:{root / 'assets/toolbox-desktop.ico'}",
                f"/resource:{root / 'assets/toolbox-logo.png'},Payload.toolbox-logo.png",
                *[f"/reference:{name}.dll" for name in references], *map(str, sources), str(root / "tests/EpisodeDurationSpec.cs")],
               cwd=root, check=True)
args = [str(exe), str(area), *sys.argv[1:]]
if "--capture-on-screen" in args:
    subprocess.run(args, cwd=root, check=True, timeout=120)
else:
    run_gui_test(args, cwd=root)

ns = {"s": "http://schemas.openxmlformats.org/spreadsheetml/2006/main"}
def worksheet(path, n):
    with zipfile.ZipFile(path) as archive:
        assert archive.testzip() is None
        return ET.fromstring(archive.read(f"xl/worksheets/sheet{n}.xml"))

def cells(sheet):
    return {c.attrib["r"]: "".join(c.itertext()) for c in sheet.findall(".//s:c", ns)}

summary = worksheet(area / "summary.xlsx", 1)
values = cells(summary)
assert summary.find(".//s:pane", ns).attrib["topLeftCell"] == "A3"
assert "EP_02.mp4" in values["M4"] and (values["B4"], values["C4"], values["D4"]) == ("1", "1", "2")
assert values["G4"] == "0s00f–1s00f" and "空帧" in values["L4"] and "重叠" in values["L4"]
assert values["A5"] == "=片段&测试" and summary.find(".//s:f", ns) is None
long_summary = cells(worksheet(area / "many.xlsx", 1))
assert "区间明细" in long_summary["G3"] and "区间明细" in long_summary["L3"]
detail = worksheet(area / "many.xlsx", 2)
assert len(detail.findall(".//s:sheetData/s:row", ns)) == 1 + 3500 + 3499
for output in area.glob("ui-*.xlsx"):
    current = cells(worksheet(output, 1))
    assert current["A3"] == "9" and current["B3"] == "3" and "H3" not in current
scene_book = area / "scene-ui.xlsx"
scene_summary = cells(worksheet(scene_book, 1))
assert "分类轨 V1" in scene_summary["A1"] and [scene_summary[k] for k in ["A3", "B3", "C3", "D3"]] == ["2","2","2","4"]
scene_values = cells(worksheet(scene_book, 3))
assert [scene_values[f"D{i}"] for i in range(2, 5)] == ["真人", "真人", "AI"]
assert [scene_values[f"L{i}"] for i in range(2, 5)] == ["24", "24", "48"]
assert scene_values["G3"] == "01:00:01:00" and scene_values["J4"] == "48" and scene_values["K4"] == "96"
print("PASS XLSX package, numeric cells, literal names, blank ranges, long interval fallback, and fresh UI exports")
