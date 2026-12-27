"""Check real WinForms popup menus on an isolated Windows desktop."""
import argparse
from pathlib import Path

from desktop_ui_build import build_spec, run_offline


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--screenshots", type=Path, help="Optional folder for PrintWindow captures")
    parser.add_argument("--modes", choices=["native", "virtual96", "sim125", "sim150", "lite"], nargs="+",
                        default=["native", "virtual96", "sim125", "sim150", "lite"])
    options = parser.parse_args()
    for mode in options.modes:
        with build_spec("Xiaolu.Desktop.TrayMenuSpec", recording=mode != "lite",
                        manifest=mode in ("native", "lite")) as exe:
            args = [exe, exe.parent, mode]
            if options.screenshots:
                folder = options.screenshots.resolve() / mode
                folder.mkdir(parents=True, exist_ok=True)
                args.append(folder)
            run_offline(args)


if __name__ == "__main__":
    main()
