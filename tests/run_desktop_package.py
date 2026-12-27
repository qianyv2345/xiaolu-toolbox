"""Run the portable EXE's offline smoke tests on private Windows desktops."""
import argparse
from pathlib import Path
import subprocess
import tempfile

from desktop_ui_build import WORK, run_offline

# No live project, OBS session, system hotkeys, OCR control or shell installation.
# XingJiang uses the local loopback interface and a temporary project fixture.
CASES = (
    "workflow-self-test", "input-self-test", "media-self-test", "audio-stems-self-test",
    "xingjiang-self-test", "folder-batch-smoke-test", "navigation-smoke-test", "ui-smoke-test"
)


def verify(exe, folder, cases):
    failed = []
    for name in cases:
        target = folder / name
        target.mkdir()
        args = [exe, "--" + name, target]
        if name in ("audio-stems-self-test", "ui-smoke-test"):
            args.append("--skip-screen-capture")
        try:
            run_offline(args, timeout=180)
            message = (target / "result.txt").read_text(encoding="utf-8-sig").strip()
            if not message.startswith("PASS") or (target / "error.txt").exists():
                raise ValueError("missing PASS result or an error file exists")
            print(name, message, flush=True)
        except (OSError, ValueError, subprocess.SubprocessError) as exc:
            error = target / "error.txt"
            print(name, error.read_text(encoding="utf-8-sig") if error.exists() else exc, flush=True)
            failed.append(name)
    if failed:
        raise SystemExit("Failed tests: " + ", ".join(failed))
    print(f"PASS {len(cases)} packaged desktop smoke tests")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("executable", type=Path)
    parser.add_argument("--cases", nargs="+", choices=CASES, default=CASES)
    parser.add_argument("--results", type=Path, help="Keep the test reports under a new directory")
    opts = parser.parse_args()
    exe = opts.executable.resolve(strict=True)
    if opts.results:
        opts.results.mkdir(parents=True, exist_ok=False)
        verify(exe, opts.results.resolve(), opts.cases)
    else:
        WORK.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(prefix="package-", dir=WORK) as area:
            verify(exe, Path(area), opts.cases)
