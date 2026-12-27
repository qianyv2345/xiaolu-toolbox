"""Isolated WinForms integration tests. No real editor, capture session or external projects."""
import argparse
from pathlib import Path

from desktop_ui_build import build_spec, run_offline

parser = argparse.ArgumentParser()
parser.add_argument("--screenshots", type=Path, help="Save PrintWindow captures of test windows in this folder")
parser.add_argument("--modes", nargs="+", choices=["native", "virtual96", "sim125", "sim150", "lite"],
                    default=["native", "virtual96", "sim125", "sim150", "lite"])
options = parser.parse_args()
for lite in (False, True):
    modes = [mode for mode in options.modes if (mode == "lite") == lite]
    if not modes:
        continue
    with build_spec("Xiaolu.Desktop.DesktopWorkspaceSpec", recording=not lite) as exe:
        for mode in modes:
            path = exe.parent / mode
            path.mkdir()
            args = [exe, path, mode]
            if options.screenshots:
                capture = options.screenshots.resolve() / mode
                capture.mkdir(parents=True, exist_ok=True)
                args.append(capture)
            run_offline(args)
