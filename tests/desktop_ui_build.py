"""Build WinForms test entry points with the same page and control sources as the desktop app."""
from contextlib import contextmanager
import os
from pathlib import Path
import subprocess
import tempfile

from windows_ui_desktop import run_gui_test

ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT / "work" / "desktop-tests"
COMPILER = Path(os.environ.get("SystemRoot", r"C:\Windows")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
REFERENCES = ("System.Windows.Forms", "System.Drawing", "System.Web.Extensions", "System.Management",
              "System.IO.Compression", "System.IO.Compression.FileSystem")


@contextmanager
def build_spec(main, *, recording=True, manifest=True):
    name = main.rsplit(".", 1)[-1]
    groups = ["desktop", "connectors/jianying"]
    if recording:
        groups.extend(["connectors/recording", "connectors/obs"])
    sources = [str(source) for group in groups for source in sorted((ROOT / "src" / group).glob("*.cs"))]
    WORK.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=name + "-", dir=WORK) as folder:
        exe = Path(folder) / (name + ".exe")
        subprocess.run([
            str(COMPILER), "/nologo", "/utf8output", "/platform:x64", "/optimize+",
            f"/main:{main}", f"/out:{exe}",
            *([f"/win32manifest:{ROOT / 'src/desktop/app.manifest'}"] if manifest else []),
            f"/win32icon:{ROOT / 'assets/toolbox-desktop.ico'}",
            f"/resource:{ROOT / 'assets/toolbox-desktop.ico'},Payload.toolbox-icon.ico",
            f"/resource:{ROOT / 'assets/toolbox-logo.png'},Payload.toolbox-logo.png",
            *(["/define:RECORDING"] if recording else []),
            *[f"/reference:{lib}.dll" for lib in REFERENCES], *sources, str(ROOT / "tests" / (name + ".cs"))
        ], cwd=ROOT, check=True)
        yield exe


def run_offline(args, timeout=135):
    """Run on a private Windows desktop without inheriting a capture diagnostic opt-in."""
    diagnostics = os.environ.pop("XIAOLU_RECORDING_DIAGNOSTICS", None)
    try:
        run_gui_test(args, cwd=ROOT, timeout=timeout)
    finally:
        if diagnostics is not None:
            os.environ["XIAOLU_RECORDING_DIAGNOSTICS"] = diagnostics


def run_page_spec(main, *, also_virtual96=False):
    # Omitting the system-DPI manifest virtualizes a process at 96 DPI.
    for manifest in ((True, False) if also_virtual96 else (True,)):
        with build_spec(main, manifest=manifest) as exe:
            run_offline([exe, exe.parent])
